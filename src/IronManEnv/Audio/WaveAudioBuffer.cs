using System.Buffers.Binary;

namespace IronManEnv.Audio;

/// <summary>
/// Pure, allocation-only audio helpers: float/16-bit PCM conversion, little-endian byte packing and
/// canonical RIFF/WAVE construction. Everything stays in memory; no method here can write to disk.
/// </summary>
public static class WaveAudioBuffer
{
    /// <summary>Size of the canonical PCM WAV header produced by this class (44 bytes).</summary>
    public const int WavHeaderSize = 44;

    /// <summary>Sample rate expected by Whisper (16 kHz).</summary>
    public const int WhisperSampleRate = 16000;

    /// <summary>Converts a normalized float sample (-1..1) to signed 16-bit PCM with clipping.</summary>
    public static short FloatToPcm16(float sample)
    {
        if (float.IsNaN(sample)) return 0;
        if (sample >= 1f) return short.MaxValue;
        if (sample <= -1f) return short.MinValue;
        // Asymmetric scaling keeps full-scale negative and positive values symmetric after rounding.
        return sample < 0f
            ? (short)Math.Round(sample * 32768.0, MidpointRounding.AwayFromZero)
            : (short)Math.Round(sample * 32767.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Converts one signed 16-bit PCM sample to a normalized float in -1..1.</summary>
    public static float Pcm16ToFloat(short sample) => sample / 32768f;

    /// <summary>Converts normalized float samples to signed 16-bit PCM (clipped).</summary>
    public static short[] ToPcm16(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return Array.Empty<short>();
        var result = new short[samples.Length];
        for (var i = 0; i < samples.Length; i++) result[i] = FloatToPcm16(samples[i]);
        return result;
    }

    /// <summary>Converts signed 16-bit PCM samples to normalized floats in -1..1.</summary>
    public static float[] ToFloat(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return Array.Empty<float>();
        var result = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) result[i] = Pcm16ToFloat(samples[i]);
        return result;
    }

    /// <summary>Packs signed 16-bit PCM samples as little-endian bytes.</summary>
    public static byte[] ToBytes(ReadOnlySpan<short> samples)
    {
        var bytes = new byte[checked(samples.Length * 2)];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[i]);
        return bytes;
    }

    /// <summary>Unpacks little-endian 16-bit PCM bytes. A trailing odd byte is ignored.</summary>
    public static short[] FromBytes(ReadOnlySpan<byte> littleEndianPcm16)
    {
        var count = littleEndianPcm16.Length / 2;
        if (count == 0) return Array.Empty<short>();
        var samples = new short[count];
        for (var i = 0; i < count; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(littleEndianPcm16.Slice(i * 2, 2));
        return samples;
    }

    /// <summary>
    /// Builds a canonical 16-bit PCM WAV file image in memory (16 kHz mono by default, ready for Whisper).
    /// </summary>
    public static byte[] CreateWav(ReadOnlySpan<short> samples, int sampleRate = WhisperSampleRate, int channels = 1)
    {
        if (sampleRate is < 8000 or > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be between 8000 and 192000 Hz.");
        if (channels is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(channels), "Channel count must be between 1 and 8.");
        if (samples.Length > (int.MaxValue - WavHeaderSize) / 2) throw new ArgumentOutOfRangeException(nameof(samples), "Audio is too long to encode as a single WAV.");

        var dataByteCount = samples.Length * 2;
        var wav = new byte[WavHeaderSize + dataByteCount];
        var span = wav.AsSpan();

        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4), 36 + dataByteCount);
        "WAVE"u8.CopyTo(span.Slice(8));
        "fmt "u8.CopyTo(span.Slice(12));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16), 16); // PCM fmt chunk size
        BinaryPrimitives.WriteInt16LittleEndian(span.Slice(20), 1);  // audio format: PCM
        BinaryPrimitives.WriteInt16LittleEndian(span.Slice(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28), sampleRate * channels * 2); // byte rate
        BinaryPrimitives.WriteInt16LittleEndian(span.Slice(32), (short)(channels * 2));     // block align
        BinaryPrimitives.WriteInt16LittleEndian(span.Slice(34), 16);                         // bits per sample
        "data"u8.CopyTo(span.Slice(36));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40), dataByteCount);

        var data = span.Slice(WavHeaderSize);
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.Slice(i * 2, 2), samples[i]);
        return wav;
    }

    /// <summary>Builds an in-memory 16 kHz mono 16-bit WAV image for a captured utterance.</summary>
    public static byte[] CreateWhisperWav(ReadOnlySpan<short> samples) => CreateWav(samples, WhisperSampleRate, 1);

    /// <summary>Writes a canonical 16-bit PCM WAV image to a caller-supplied stream (normally a MemoryStream).</summary>
    public static void WriteWav(Stream destination, ReadOnlySpan<short> samples, int sampleRate = WhisperSampleRate, int channels = 1)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var wav = CreateWav(samples, sampleRate, channels);
        destination.Write(wav, 0, wav.Length);
    }
}
