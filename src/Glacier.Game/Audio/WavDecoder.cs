namespace Glacier.Game.Audio;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Pure C# zero-dependency RIFF/WAVE decoder (and encoder) producing <see cref="AudioClip"/> instances
/// from 8/16/24/32-bit PCM and 32-bit IEEE float WAV streams. Native AOT compatible.
/// </summary>
public static class WavDecoder
{
    private const uint RiffSignature = 0x46464952; // "RIFF"
    private const uint WaveSignature = 0x45564157; // "WAVE"
    private const uint FmtSignature  = 0x20746D66; // "fmt "
    private const uint DataSignature = 0x61746164; // "data"

    private const ushort FormatPcm = 1;
    private const ushort FormatIeeeFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    /// <summary>
    /// Decodes a WAV file from disk into an <see cref="AudioClip"/>.
    /// </summary>
    public static AudioClip DecodeFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        byte[] bytes = File.ReadAllBytes(filePath);
        return Decode(bytes);
    }

    /// <summary>
    /// Decodes raw RIFF/WAVE bytes into an <see cref="AudioClip"/>.
    /// </summary>
    public static AudioClip Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
            throw new InvalidDataException("WAV buffer too small for RIFF header.");

        uint riff = BinaryPrimitives.ReadUInt32LittleEndian(data);
        uint wave = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
        if (riff != RiffSignature || wave != WaveSignature)
            throw new InvalidDataException("Invalid RIFF/WAVE signature.");

        bool hasFmt = false;
        ushort audioFormat = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;

        int dataOffset = -1;
        int dataLength = 0;

        int offset = 12;
        while (offset + 8 <= data.Length)
        {
            uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4));
            offset += 8;

            long available = data.Length - offset;
            if (chunkSize > available)
                chunkSize = (uint)Math.Max(0, available);

            if (chunkId == FmtSignature)
            {
                if (chunkSize < 16)
                    throw new InvalidDataException("Invalid WAV fmt chunk size.");

                ReadOnlySpan<byte> fmt = data.Slice(offset, (int)chunkSize);
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt.Slice(4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(14));

                if (audioFormat == FormatExtensible && chunkSize >= 40)
                {
                    // SubFormat first 2 bytes match WAVE_FORMAT_PCM (1) or WAVE_FORMAT_IEEE_FLOAT (3)
                    audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(24));
                }

                hasFmt = true;
            }
            else if (chunkId == DataSignature)
            {
                dataOffset = offset;
                dataLength = (int)chunkSize;
                if (hasFmt) break;
            }

            // Chunks are padded to 2-byte word boundaries
            long paddedSize = (long)chunkSize + (chunkSize & 1u);
            if (offset + paddedSize > data.Length)
                break;
            offset += (int)paddedSize;
        }

        if (!hasFmt || dataOffset < 0)
            throw new InvalidDataException("WAV missing required 'fmt ' or 'data' chunk.");

        if (channels == 0 || sampleRate <= 0)
            throw new InvalidDataException($"Invalid WAV format: {channels} channels @ {sampleRate} Hz.");

        ReadOnlySpan<byte> pcm = data.Slice(dataOffset, dataLength);
        float[] samples = DecodeSamples(pcm, audioFormat, bitsPerSample);
        return new AudioClip(samples, sampleRate, channels);
    }

    private static float[] DecodeSamples(ReadOnlySpan<byte> pcm, ushort audioFormat, ushort bitsPerSample)
    {
        if (audioFormat == FormatIeeeFloat)
        {
            if (bitsPerSample != 32)
                throw new NotSupportedException($"Unsupported IEEE float WAV bit depth: {bitsPerSample}.");

            int count = pcm.Length / 4;
            float[] result = new float[count];
            if (BitConverter.IsLittleEndian)
            {
                MemoryMarshal.Cast<byte, float>(pcm.Slice(0, count * 4)).CopyTo(result);
            }
            else
            {
                for (int i = 0; i < count; i++)
                    result[i] = BinaryPrimitives.ReadSingleLittleEndian(pcm.Slice(i * 4));
            }
            return result;
        }

        if (audioFormat != FormatPcm)
            throw new NotSupportedException($"Unsupported WAV audio format tag: 0x{audioFormat:X4}.");

        switch (bitsPerSample)
        {
            case 8:
            {
                float[] result = new float[pcm.Length];
                for (int i = 0; i < pcm.Length; i++)
                    result[i] = (pcm[i] - 128) * (1.0f / 128.0f);
                return result;
            }
            case 16:
            {
                int count = pcm.Length / 2;
                float[] result = new float[count];
                const float inv = 1.0f / 32768.0f;
                for (int i = 0; i < count; i++)
                    result[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i * 2)) * inv;
                return result;
            }
            case 24:
            {
                int count = pcm.Length / 3;
                float[] result = new float[count];
                const float inv = 1.0f / 8388608.0f;
                for (int i = 0; i < count; i++)
                {
                    int b0 = pcm[i * 3];
                    int b1 = pcm[i * 3 + 1];
                    int b2 = (sbyte)pcm[i * 3 + 2];
                    int v = b0 | (b1 << 8) | (b2 << 16);
                    result[i] = v * inv;
                }
                return result;
            }
            case 32:
            {
                int count = pcm.Length / 4;
                float[] result = new float[count];
                const float inv = 1.0f / 2147483648.0f;
                for (int i = 0; i < count; i++)
                    result[i] = BinaryPrimitives.ReadInt32LittleEndian(pcm.Slice(i * 4)) * inv;
                return result;
            }
            default:
                throw new NotSupportedException($"Unsupported PCM WAV bit depth: {bitsPerSample}.");
        }
    }

    /// <summary>
    /// Encodes an <see cref="AudioClip"/> as a 32-bit IEEE float RIFF/WAVE byte array.
    /// </summary>
    public static byte[] EncodeFloat32(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.SampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(clip), "SampleRate must be positive.");
        if (clip.Channels is <= 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(clip), "Channels must be in [1, 65535].");
        int dataBytes = checked(clip.SampleCount * 4);
        int totalBytes = checked(44 + dataBytes);
        uint riffSize = checked((uint)(36 + dataBytes));
        int byteRate = checked(clip.SampleRate * clip.Channels * 4);
        ushort blockAlign = checked((ushort)(clip.Channels * 4));
        byte[] wav = new byte[totalBytes];

        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(0), RiffSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), riffSize);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(8), WaveSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(12), FmtSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(16), 16); // fmt chunk size
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20), FormatIeeeFloat);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22), (ushort)clip.Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24), (uint)clip.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(28), (uint)byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32), blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(36), DataSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), (uint)dataBytes);

        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(clip.Samples).CopyTo(wav.AsSpan(44));
        }
        else
        {
            var samples = clip.Samples;
            for (int i = 0; i < samples.Length; i++)
                BinaryPrimitives.WriteSingleLittleEndian(wav.AsSpan(44 + i * 4), samples[i]);
        }

        return wav;
    }

    /// <summary>
    /// Encodes an <see cref="AudioClip"/> as a 16-bit signed PCM RIFF/WAVE byte array.
    /// </summary>
    public static byte[] EncodePcm16(AudioClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.SampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(clip), "SampleRate must be positive.");
        if (clip.Channels is <= 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(clip), "Channels must be in [1, 65535].");
        int dataBytes = checked(clip.SampleCount * 2);
        int totalBytes = checked(44 + dataBytes);
        uint riffSize = checked((uint)(36 + dataBytes));
        int byteRate = checked(clip.SampleRate * clip.Channels * 2);
        ushort blockAlign = checked((ushort)(clip.Channels * 2));
        byte[] wav = new byte[totalBytes];

        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(0), RiffSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), riffSize);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(8), WaveSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(12), FmtSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20), FormatPcm);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22), (ushort)clip.Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24), (uint)clip.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(28), (uint)byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32), blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(36), DataSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), (uint)dataBytes);

        var samples = clip.Samples;
        for (int i = 0; i < samples.Length; i++)
        {
            float raw = samples[i];
            float clamped = float.IsFinite(raw) ? Math.Clamp(raw, -1f, 1f) : 0f;
            short s16 = (short)Math.Clamp((int)MathF.Round(clamped * 32767f), -32768, 32767);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), s16);
        }

        return wav;
    }
}
