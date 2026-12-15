namespace Glacier.Game.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using Glacier.Game.Animation;
using Glacier.Game.Assets;
using Glacier.Game.Audio;
using Glacier.Game.Core;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;
using Glacier.Game.Tilemap;
using Xunit;

public sealed class V2SubsystemUpgradeTests
{
    [Fact]
    public void WavDecoder_RoundTrips_Pcm16_And_Float32_Cleanly()
    {
        AudioClip tone = AudioClip.CreateSineWave(440f, 0.05f, volume: 0.75f, sampleRate: 48000, channels: 2);

        byte[] wavFloat = WavDecoder.EncodeFloat32(tone);
        AudioClip decodedFloat = WavDecoder.Decode(wavFloat);
        Assert.Equal(tone.SampleRate, decodedFloat.SampleRate);
        Assert.Equal(tone.Channels, decodedFloat.Channels);
        Assert.Equal(tone.SampleCount, decodedFloat.SampleCount);
        for (int i = 0; i < tone.SampleCount; i += 47)
            Assert.Equal(tone.Samples[i], decodedFloat.Samples[i], 5);

        byte[] wavPcm16 = WavDecoder.EncodePcm16(tone);
        AudioClip decodedPcm16 = WavDecoder.Decode(wavPcm16);
        Assert.Equal(tone.SampleCount, decodedPcm16.SampleCount);
        for (int i = 0; i < tone.SampleCount; i += 47)
            Assert.InRange(MathF.Abs(tone.Samples[i] - decodedPcm16.Samples[i]), 0f, 1e-4f);

        Assert.Throws<InvalidDataException>(() => WavDecoder.Decode(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void AudioMixer_And_SpatialAudioSystem_ComputePanAttenuationDoppler()
    {
        using var mixer = new AudioMixer(sampleRate: 48000, channels: 2, maxVoices: 16);
        float[] constOne = new float[4800 * 2];
        Array.Fill(constOne, 0.5f);
        int clipId = mixer.RegisterClip(new AudioClip(constOne, 48000, 2));

        // Direct hard-right pan voice
        ulong handle = mixer.Play(clipId, volume: 1.0f, pan: 1.0f, pitch: 1.0f, loop: false);
        Assert.NotEqual(0UL, handle);

        float[] outBuf = new float[512 * 2];
        mixer.MixFrames(outBuf);

        // Left channel must be ~0, Right channel must be ~0.5
        Assert.Equal(0f, outBuf[0], 4);
        Assert.Equal(0.5f, outBuf[1], 4);

        // SpatialAudioSystem 2D listener + right-side moving emitter
        using var world = new World();
        var spatial = new SpatialAudioSystem(mixer);
        world.CreateEntity(new AudioListener2D(MasterGain: 1.0f), new Position2D(0f, 0f), new Velocity2D(0f, 0f));
        Entity em = world.CreateEntity(
            new SpatialAudioEmitter(clipId, Volume: 1.0f, MinDistance: 1f, MaxDistance: 100f, Rolloff: 1f, PlayOnSpawn: true, Loop: false),
            new Position2D(20f, 0f),
            new Velocity2D(50f, 0f));

        spatial.Update(world, 1f / 60f);
        Assert.False(world.GetComponent<SpatialAudioEmitter>(em).PlayOnSpawn);

        SpatialAudioSystem.ComputeSpatialParams(
            deltaPos: new Vector3(10f, 0f, 0f),
            listenerRight: Vector3.UnitX,
            sourceVelocity: new Vector3(-34.3f, 0f, 0f), // moving toward listener
            listenerVelocity: Vector3.Zero,
            minDistance: 2f,
            maxDistance: 50f,
            rolloff: 1f,
            masterGain: 1f,
            dopplerFactor: 1f,
            speedOfSound: 343f,
            out float gain, out float pan, out float doppler);

        Assert.InRange(gain, 0.15f, 0.25f);
        Assert.Equal(1.0f, pan, 4);
        Assert.True(doppler > 1.05f, $"Approaching source should shift pitch up, got {doppler}");
    }

    [Fact]
    public void SpriteAnimatorSystem_And_Skeleton3D_EvaluatePosesWithoutAlloc()
    {
        var atlas = new SpriteSheetAtlas(textureId: 3, columns: 4, rows: 1);
        var library = new SpriteAnimationLibrary();
        int walkId = library.Register(new SpriteAnimationClip("walk", atlas, new[] { 0, 1, 2, 3 }, frameDurationSeconds: 0.25f, loop: true));

        using var world = new World();
        var sys = new SpriteAnimatorSystem(library);
        Entity hero = world.CreateEntity(
            new Position2D(0f, 0f),
            new SpriteComponent(3, 32f, 32f),
            new SpriteAnimator(walkId, speed: 1.0f, playing: true));

        sys.Update(world, 0.30f); // Should land on frame index 1 (U: 0.25 .. 0.50)
        ref readonly var sprite = ref world.GetComponent<SpriteComponent>(hero);
        Assert.Equal(0.25f, sprite.U0, 4);
        Assert.Equal(0.50f, sprite.U1, 4);
        Assert.Equal(1, world.GetComponent<SpriteAnimator>(hero).CurrentAtlasFrame);

        // Skeleton3D 2-bone hierarchical pose evaluation
        var skeleton = new Skeleton3D(
            new[] { -1, 0 },
            new[]
            {
                new Transform3D(Vector3.Zero),
                new Transform3D(new Vector3(0f, 2f, 0f))
            });

        var clip = new SkeletalAnimationClip(
            "raise",
            1.0f,
            new[]
            {
                new BoneTransformTrack(
                    boneIndex: 0,
                    translation: new AnimationCurveVector3(new[]
                    {
                        new Keyframe<Vector3>(0f, Vector3.Zero),
                        new Keyframe<Vector3>(1f, new Vector3(10f, 0f, 0f))
                    }))
            });

        Span<Transform3D> locals = stackalloc Transform3D[2];
        Span<Matrix4x4> worlds = stackalloc Matrix4x4[2];
        Span<Matrix4x4> skins = stackalloc Matrix4x4[2];

        // Warm up & verify 0 managed heap alloc during pose evaluation
        skeleton.EvaluatePose(clip, 0.5f, locals, worlds, skins);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        skeleton.EvaluatePose(clip, 0.5f, locals, worlds, skins);
        long b1 = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, b1 - b0);
        Assert.Equal(5f, worlds[1].Translation.X, 3);
        Assert.Equal(2f, worlds[1].Translation.Y, 3);
    }

    [Fact]
    public void TilemapChunk_GreedyMergesColliders_And_EmitsSpriteInstances()
    {
        using var chunk = new TilemapChunk(width: 4, height: 4, tileWidth: 16f, tileHeight: 16f);

        // 2x2 solid block at (0..1, 0..1) + 1x2 bar at (3, 1..2) => should merge cleanly into 2 boxes instead of 6!
        chunk.SetTile(0, 0, 1, solid: true);
        chunk.SetTile(1, 0, 1, solid: true);
        chunk.SetTile(0, 1, 1, solid: true);
        chunk.SetTile(1, 1, 1, solid: true);
        chunk.SetTile(3, 1, 2, solid: true);
        chunk.SetTile(3, 2, 2, solid: true);

        using var world = new World();
        int mergedCount = chunk.BuildMergedColliders(world);
        Assert.Equal(2, mergedCount);
        Assert.Equal(2, world.EntityCount);

        Span<SpriteInstanceData> instances = stackalloc SpriteInstanceData[16];
        int emitted = chunk.EmitRenderInstances(tilesetTextureId: 5, atlasColumns: 4, atlasRows: 4, instances);
        Assert.Equal(6, emitted);
        Assert.Equal(5u, instances[0].TextureIndex);
    }

    [Fact]
    public void AssetServer_LoadsAndHotReloadsModifiedFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "GlacierAssetTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string wavPath = Path.Combine(tempDir, "test_tone.wav");

        try
        {
            AudioClip clipV1 = AudioClip.CreateSineWave(220f, 0.02f, sampleRate: 48000, channels: 1);
            File.WriteAllBytes(wavPath, WavDecoder.EncodeFloat32(clipV1));

            using var assets = new AssetServer { HotReloadDebounce = TimeSpan.FromMilliseconds(10) };
            assets.EnableHotReload(true);

            AssetHandle<AudioClip> handle = assets.LoadAudio(wavPath);
            Assert.True(handle.IsValid);
            Assert.Equal(1u, assets.GetVersion(handle));
            int countV1 = assets.Get(handle)!.SampleCount;

            Thread.Sleep(40);
            AudioClip clipV2 = AudioClip.CreateSineWave(880f, 0.05f, sampleRate: 48000, channels: 1);
            File.WriteAllBytes(wavPath, WavDecoder.EncodeFloat32(clipV2));

            int reloaded = 0;
            for (int attempt = 0; attempt < 40 && reloaded == 0; attempt++)
            {
                Thread.Sleep(25);
                reloaded += assets.PollHotReloads();
            }

            Assert.True(reloaded >= 1, "Expected AssetServer.PollHotReloads() to detect modified WAV file.");
            Assert.True(assets.GetVersion(handle) >= 2u);
            Assert.NotEqual(countV1, assets.Get(handle)!.SampleCount);

            // Stale generational handle must return null after Unload
            Assert.True(assets.Unload(handle));
            Assert.Null(assets.Get(handle));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void GameEngine_UnifiedAddSystem_ExecutesScheduledSystemsOncePerStep()
    {
        using var engine = new GameEngine(new WindowConfig { Width = 64, Height = 64, Headless = true });
        int calls = 0;
        var counterSys = new LambdaSystem(() => calls++);
        engine.AddSystem(counterSys);

        engine.Step(1f / 60f);
        Assert.Equal(1, calls);
        Assert.Equal(1L, engine.Time.FrameCount);
        Assert.Equal(1u, engine.Time.Tick);
    }

    private sealed class LambdaSystem : IScheduledSystem
    {
        private readonly Action _act;
        public LambdaSystem(Action act) => _act = act;
        public void Describe(ref SystemAccessBuilder access) => access.InStage(SystemStage.Update);
        public void Update(World world, float deltaTime) => _act();
    }
}
