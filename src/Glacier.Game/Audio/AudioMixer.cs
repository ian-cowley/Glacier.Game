namespace Glacier.Game.Audio;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;
using Glacier.Desktop.Audio;

/// <summary>
/// Unmanaged real-time SIMD audio voice mixer with lock-free/zero-alloc command ring,
/// stereo panning, pitch resampling, looping, and <see cref="IAudioStream"/> streaming.
/// </summary>
public unsafe sealed class AudioMixer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct VoiceState
    {
        public uint Generation;
        public int ClipId;
        public double SampleFrameCursor;
        public float Volume;
        public float Pan;
        public float Pitch;
        public byte Active;
        public byte Loop;
        public ushort Reserved;
    }

    private enum CommandKind : byte
    {
        Play = 1,
        Stop = 2,
        UpdateVoice = 3,
        StopAll = 4
    }

    private struct MixerCommand
    {
        public CommandKind Kind;
        public int VoiceSlot;
        public uint Generation;
        public int ClipId;
        public float Volume;
        public float Pan;
        public float Pitch;
        public bool Loop;
    }

    private readonly VoiceState* _voices;
    private readonly int _maxVoices;
    private readonly AudioClip?[] _clips;
    private int _clipCount;

    private readonly MixerCommand[] _commandRing;
    private readonly int[] _voiceReserved;
    private readonly int[] _voiceGen;
    private int _cmdHead;
    private int _cmdTail;
    private readonly object _producerLock = new();

    private readonly float[] _scratchBuffer;
    private float _masterVolume = 1.0f;
    private bool _disposed;

    public int SampleRate { get; }
    public int Channels { get; }
    public int MaxVoices => _maxVoices;

    public float MasterVolume
    {
        get => Volatile.Read(ref _masterVolume);
        set => Volatile.Write(ref _masterVolume, Math.Clamp(value, 0f, 2f));
    }

    public int ActiveVoiceCount
    {
        get
        {
            if (_disposed) return 0;
            int count = 0;
            for (int i = 0; i < _maxVoices; i++)
            {
                if (Volatile.Read(ref _voiceReserved[i]) != 0) count++;
            }
            return count;
        }
    }

    public AudioMixer(int sampleRate = 48000, int channels = 2, int maxVoices = 64, int maxClips = 1024)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(channels), "AudioMixer supports 1 (mono) or 2 (stereo) output channels.");
        if (maxVoices <= 0) throw new ArgumentOutOfRangeException(nameof(maxVoices));
        if (maxClips <= 0) throw new ArgumentOutOfRangeException(nameof(maxClips));

        SampleRate = sampleRate;
        Channels = channels;
        _maxVoices = maxVoices;
        _clips = new AudioClip?[maxClips];
        _voices = (VoiceState*)NativeMemory.AllocZeroed((nuint)maxVoices, (nuint)sizeof(VoiceState));
        _voiceReserved = new int[maxVoices];
        _voiceGen = new int[maxVoices];
        for (int i = 0; i < maxVoices; i++)
        {
            _voices[i].Generation = 1;
            _voiceGen[i] = 1;
            _voices[i].Pitch = 1.0f;
        }

        _commandRing = new MixerCommand[Math.Max(256, maxVoices * 8)];
        _scratchBuffer = new float[4096 * channels];
    }

    /// <summary>
    /// Registers an <see cref="AudioClip"/> with the mixer and returns its integer ClipId.
    /// </summary>
    public int RegisterClip(AudioClip clip)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(clip);

        int slot = Interlocked.Increment(ref _clipCount) - 1;
        if ((uint)slot >= (uint)_clips.Length)
            throw new InvalidOperationException($"AudioMixer clip capacity ({_clips.Length}) exceeded.");

        Volatile.Write(ref _clips[slot], clip);
        return slot;
    }

    public AudioClip? GetClip(int clipId) =>
        (uint)clipId < (uint)_clips.Length ? Volatile.Read(ref _clips[clipId]) : null;

    /// <summary>
    /// Enqueues playback of a clip and returns an opaque voice handle (`0` if pool is saturated).
    /// Zero-allocation on steady state.
    /// </summary>
    public ulong Play(int clipId, float volume = 1.0f, float pan = 0.0f, float pitch = 1.0f, bool loop = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (GetClip(clipId) == null) return 0;

        float clampedVol = Math.Clamp(volume, 0f, 4f);
        float clampedPan = Math.Clamp(pan, -1f, 1f);
        float clampedPitch = Math.Clamp(pitch, 0.25f, 4f);

        lock (_producerLock)
        {
            int chosen = -1;
            for (int i = 0; i < _maxVoices; i++)
            {
                if (Interlocked.CompareExchange(ref _voiceReserved[i], 1, 0) == 0)
                {
                    chosen = i;
                    break;
                }
            }
            if (chosen < 0) return 0;

            uint gen = unchecked((uint)_voiceGen[chosen] + 1u);
            if (gen == 0) gen = 1;
            Volatile.Write(ref _voiceGen[chosen], unchecked((int)gen));

            if (!TryEnqueueProducerLocked(new MixerCommand
            {
                Kind = CommandKind.Play,
                VoiceSlot = chosen,
                Generation = gen,
                ClipId = clipId,
                Volume = clampedVol,
                Pan = clampedPan,
                Pitch = clampedPitch,
                Loop = loop
            }))
            {
                Volatile.Write(ref _voiceReserved[chosen], 0);
                return 0;
            }

            return ((ulong)gen << 32) | (uint)chosen;
        }
    }

    public bool IsVoiceActive(ulong voiceHandle)
    {
        if (_disposed || voiceHandle == 0) return false;
        int slot = (int)(uint)voiceHandle;
        uint gen = (uint)(voiceHandle >> 32);
        if ((uint)slot >= (uint)_maxVoices) return false;
        return Volatile.Read(ref _voiceReserved[slot]) != 0 && unchecked((uint)Volatile.Read(ref _voiceGen[slot])) == gen;
    }

    public void UpdateVoice(ulong voiceHandle, float volume, float pan, float pitch = 1.0f)
    {
        if (_disposed || voiceHandle == 0) return;
        int slot = (int)(uint)voiceHandle;
        uint gen = (uint)(voiceHandle >> 32);
        if ((uint)slot >= (uint)_maxVoices) return;

        lock (_producerLock)
        {
            TryEnqueueProducerLocked(new MixerCommand
            {
                Kind = CommandKind.UpdateVoice,
                VoiceSlot = slot,
                Generation = gen,
                Volume = Math.Clamp(volume, 0f, 4f),
                Pan = Math.Clamp(pan, -1f, 1f),
                Pitch = Math.Clamp(pitch, 0.25f, 4f)
            });
        }
    }

    public void StopVoice(ulong voiceHandle)
    {
        if (_disposed || voiceHandle == 0) return;
        int slot = (int)(uint)voiceHandle;
        uint gen = (uint)(voiceHandle >> 32);
        if ((uint)slot >= (uint)_maxVoices) return;

        lock (_producerLock)
        {
            TryEnqueueProducerLocked(new MixerCommand
            {
                Kind = CommandKind.Stop,
                VoiceSlot = slot,
                Generation = gen
            });
        }
    }

    public void StopAll()
    {
        if (_disposed) return;
        lock (_producerLock)
        {
            TryEnqueueProducerLocked(new MixerCommand { Kind = CommandKind.StopAll });
        }
    }

    private bool TryEnqueueProducerLocked(in MixerCommand cmd)
    {
        int tail = _cmdTail;
        int nextTail = (tail + 1) % _commandRing.Length;
        int head = Volatile.Read(ref _cmdHead);
        if (nextTail == head)
        {
            // Ring saturated: drop newest command without mutating consumer head.
            return false;
        }
        _commandRing[tail] = cmd;
        Volatile.Write(ref _cmdTail, nextTail);
        return true;
    }

    private void DrainCommands()
    {
        int head = _cmdHead;
        int tail = Volatile.Read(ref _cmdTail);
        while (head != tail)
        {
            MixerCommand cmd = _commandRing[head];
            head = (head + 1) % _commandRing.Length;

            switch (cmd.Kind)
            {
                case CommandKind.Play:
                    if ((uint)cmd.VoiceSlot < (uint)_maxVoices)
                    {
                        _voices[cmd.VoiceSlot].Generation = cmd.Generation;
                        _voices[cmd.VoiceSlot].ClipId = cmd.ClipId;
                        _voices[cmd.VoiceSlot].SampleFrameCursor = 0.0;
                        _voices[cmd.VoiceSlot].Volume = cmd.Volume;
                        _voices[cmd.VoiceSlot].Pan = cmd.Pan;
                        _voices[cmd.VoiceSlot].Pitch = cmd.Pitch;
                        _voices[cmd.VoiceSlot].Loop = cmd.Loop ? (byte)1 : (byte)0;
                        _voices[cmd.VoiceSlot].Active = 1;
                    }
                    break;
                case CommandKind.UpdateVoice:
                    if ((uint)cmd.VoiceSlot < (uint)_maxVoices &&
                        _voices[cmd.VoiceSlot].Generation == cmd.Generation &&
                        _voices[cmd.VoiceSlot].Active != 0)
                    {
                        _voices[cmd.VoiceSlot].Volume = cmd.Volume;
                        _voices[cmd.VoiceSlot].Pan = cmd.Pan;
                        _voices[cmd.VoiceSlot].Pitch = cmd.Pitch;
                    }
                    break;
                case CommandKind.Stop:
                    if ((uint)cmd.VoiceSlot < (uint)_maxVoices && _voices[cmd.VoiceSlot].Generation == cmd.Generation)
                    {
                        _voices[cmd.VoiceSlot].Active = 0;
                        if (unchecked((uint)Volatile.Read(ref _voiceGen[cmd.VoiceSlot])) == cmd.Generation)
                            Volatile.Write(ref _voiceReserved[cmd.VoiceSlot], 0);
                    }
                    break;
                case CommandKind.StopAll:
                    for (int i = 0; i < _maxVoices; i++)
                    {
                        uint activeGen = _voices[i].Generation;
                        _voices[i].Active = 0;
                        if (unchecked((uint)Volatile.Read(ref _voiceGen[i])) == activeGen)
                            Volatile.Write(ref _voiceReserved[i], 0);
                    }
                    break;
            }
        }
        Volatile.Write(ref _cmdHead, head);
    }

    /// <summary>
    /// Mixes all active voices into <paramref name="interleavedOutput"/>, clamping final samples to [-1, 1].
    /// </summary>
    public void MixFrames(Span<float> interleavedOutput)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        DrainCommands();
        interleavedOutput.Clear();

        int framesRequested = interleavedOutput.Length / Channels;
        if (framesRequested <= 0) return;

        for (int v = 0; v < _maxVoices; v++)
        {
            ref VoiceState voice = ref _voices[v];
            if (voice.Active == 0) continue;

            AudioClip? clip = GetClip(voice.ClipId);
            if (clip == null || clip.SampleCount == 0 || clip.Channels <= 0 || clip.SampleRate <= 0)
            {
                voice.Active = 0;
                if (unchecked((uint)Volatile.Read(ref _voiceGen[v])) == voice.Generation)
                    Volatile.Write(ref _voiceReserved[v], 0);
                continue;
            }

            MixVoice(ref voice, clip, interleavedOutput, framesRequested);
            if (voice.Active == 0 && unchecked((uint)Volatile.Read(ref _voiceGen[v])) == voice.Generation)
            {
                Volatile.Write(ref _voiceReserved[v], 0);
            }
        }

        ApplyMasterVolumeAndClampSimd(interleavedOutput, MasterVolume);
    }

    /// <summary>
    /// Pushes mixed audio frames directly to an <see cref="IAudioStream"/> ring buffer up to its available capacity.
    /// </summary>
    public int PumpToStream(IAudioStream stream)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(stream);

        int availSamples = stream.AvailableWrite;
        if (availSamples <= 0) return 0;

        int maxSamples = Math.Min(availSamples, _scratchBuffer.Length);
        maxSamples = (maxSamples / Channels) * Channels;
        if (maxSamples <= 0) return 0;

        Span<float> target = _scratchBuffer.AsSpan(0, maxSamples);
        MixFrames(target);
        stream.Write(target);
        return maxSamples / Channels;
    }

    private void MixVoice(ref VoiceState voice, AudioClip clip, Span<float> dst, int framesRequested)
    {
        ReadOnlySpan<float> src = clip.Samples;
        int srcChannels = clip.Channels;
        int srcFrames = src.Length / srcChannels;
        if (srcFrames <= 0)
        {
            voice.Active = 0;
            return;
        }

        double rateRatio = ((double)clip.SampleRate / SampleRate) * voice.Pitch;
        bool loop = voice.Loop != 0;

        if (Channels == 2)
        {
            float leftGain = voice.Volume * Math.Clamp(1.0f - voice.Pan, 0f, 1f);
            float rightGain = voice.Volume * Math.Clamp(1.0f + voice.Pan, 0f, 1f);

            // Fast SIMD unit-rate stereo->stereo path
            if (srcChannels == 2 && Math.Abs(rateRatio - 1.0) < 1e-6)
            {
                int frameCursor = (int)voice.SampleFrameCursor;
                int remaining = framesRequested;
                int dstFrameOffset = 0;

                while (remaining > 0)
                {
                    int availSrcFrames = srcFrames - frameCursor;
                    if (availSrcFrames <= 0)
                    {
                        if (!loop)
                        {
                            voice.Active = 0;
                            voice.SampleFrameCursor = frameCursor;
                            return;
                        }
                        frameCursor = 0;
                        availSrcFrames = srcFrames;
                    }

                    int chunkFrames = Math.Min(remaining, availSrcFrames);
                    MixStereoGainAddSimd(
                        src.Slice(frameCursor * 2, chunkFrames * 2),
                        dst.Slice(dstFrameOffset * 2, chunkFrames * 2),
                        leftGain,
                        rightGain);

                    frameCursor += chunkFrames;
                    dstFrameOffset += chunkFrames;
                    remaining -= chunkFrames;
                }

                voice.SampleFrameCursor = frameCursor;
                if (!loop && frameCursor >= srcFrames) voice.Active = 0;
                return;
            }

            // General resampled mono/stereo -> stereo
            double pos = voice.SampleFrameCursor;
            for (int f = 0; f < framesRequested; f++)
            {
                if (pos >= srcFrames)
                {
                    if (!loop)
                    {
                        voice.Active = 0;
                        voice.SampleFrameCursor = pos;
                        return;
                    }
                    pos %= srcFrames;
                }

                int i0 = (int)pos;
                int i1 = i0 + 1;
                if (i1 >= srcFrames) i1 = loop ? 0 : i0;
                float frac = (float)(pos - i0);

                float sL, sR;
                if (srcChannels == 1)
                {
                    float s = src[i0] + (src[i1] - src[i0]) * frac;
                    sL = s;
                    sR = s;
                }
                else
                {
                    int idx0 = i0 * srcChannels;
                    int idx1 = i1 * srcChannels;
                    sL = src[idx0] + (src[idx1] - src[idx0]) * frac;
                    sR = src[idx0 + 1] + (src[idx1 + 1] - src[idx0 + 1]) * frac;
                }

                dst[f * 2] += sL * leftGain;
                dst[f * 2 + 1] += sR * rightGain;
                pos += rateRatio;
            }
            voice.SampleFrameCursor = pos;
            if (!loop && pos >= srcFrames) voice.Active = 0;
        }
        else // Mono output
        {
            float gain = voice.Volume;
            double pos = voice.SampleFrameCursor;
            for (int f = 0; f < framesRequested; f++)
            {
                if (pos >= srcFrames)
                {
                    if (!loop)
                    {
                        voice.Active = 0;
                        voice.SampleFrameCursor = pos;
                        return;
                    }
                    pos %= srcFrames;
                }

                int i0 = (int)pos;
                int i1 = i0 + 1;
                if (i1 >= srcFrames) i1 = loop ? 0 : i0;
                float frac = (float)(pos - i0);

                float sample;
                if (srcChannels == 1)
                {
                    sample = src[i0] + (src[i1] - src[i0]) * frac;
                }
                else
                {
                    int idx0 = i0 * srcChannels;
                    int idx1 = i1 * srcChannels;
                    float l = src[idx0] + (src[idx1] - src[idx0]) * frac;
                    float r = src[idx0 + 1] + (src[idx1 + 1] - src[idx0 + 1]) * frac;
                    sample = 0.5f * (l + r);
                }

                dst[f] += sample * gain;
                pos += rateRatio;
            }
            voice.SampleFrameCursor = pos;
            if (!loop && pos >= srcFrames) voice.Active = 0;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MixStereoGainAddSimd(ReadOnlySpan<float> src, Span<float> dst, float leftGain, float rightGain)
    {
        int n = src.Length;
        int i = 0;

        fixed (float* pSrc = src)
        fixed (float* pDst = dst)
        {
            if (Vector512.IsHardwareAccelerated && n >= Vector512<float>.Count)
            {
                Vector512<float> gains = Vector512.Create(
                    leftGain, rightGain, leftGain, rightGain, leftGain, rightGain, leftGain, rightGain,
                    leftGain, rightGain, leftGain, rightGain, leftGain, rightGain, leftGain, rightGain);

                for (; i <= n - Vector512<float>.Count; i += Vector512<float>.Count)
                {
                    Vector512<float> s = Vector512.Load(pSrc + i);
                    Vector512<float> d = Vector512.Load(pDst + i);
                    Vector512.Store(d + s * gains, pDst + i);
                }
            }
            else if (Vector256.IsHardwareAccelerated && n >= Vector256<float>.Count)
            {
                Vector256<float> gains = Vector256.Create(
                    leftGain, rightGain, leftGain, rightGain, leftGain, rightGain, leftGain, rightGain);

                for (; i <= n - Vector256<float>.Count; i += Vector256<float>.Count)
                {
                    Vector256<float> s = Vector256.Load(pSrc + i);
                    Vector256<float> d = Vector256.Load(pDst + i);
                    Vector256.Store(d + s * gains, pDst + i);
                }
            }

            for (; i < n; i += 2)
            {
                pDst[i] += pSrc[i] * leftGain;
                pDst[i + 1] += pSrc[i + 1] * rightGain;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyMasterVolumeAndClampSimd(Span<float> samples, float masterVolume)
    {
        int n = samples.Length;
        int i = 0;

        fixed (float* ptr = samples)
        {
            if (Vector512.IsHardwareAccelerated && n >= Vector512<float>.Count)
            {
                Vector512<float> vMaster = Vector512.Create(masterVolume);
                Vector512<float> vMin = Vector512.Create(-1.0f);
                Vector512<float> vMax = Vector512.Create(1.0f);

                for (; i <= n - Vector512<float>.Count; i += Vector512<float>.Count)
                {
                    Vector512<float> s = Vector512.Load(ptr + i) * vMaster;
                    Vector512.Store(Vector512.Min(Vector512.Max(s, vMin), vMax), ptr + i);
                }
            }
            else if (Vector256.IsHardwareAccelerated && n >= Vector256<float>.Count)
            {
                Vector256<float> vMaster = Vector256.Create(masterVolume);
                Vector256<float> vMin = Vector256.Create(-1.0f);
                Vector256<float> vMax = Vector256.Create(1.0f);

                for (; i <= n - Vector256<float>.Count; i += Vector256<float>.Count)
                {
                    Vector256<float> s = Vector256.Load(ptr + i) * vMaster;
                    Vector256.Store(Vector256.Min(Vector256.Max(s, vMin), vMax), ptr + i);
                }
            }

            for (; i < n; i++)
                ptr[i] = Math.Clamp(ptr[i] * masterVolume, -1.0f, 1.0f);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NativeMemory.Free(_voices);
    }
}
