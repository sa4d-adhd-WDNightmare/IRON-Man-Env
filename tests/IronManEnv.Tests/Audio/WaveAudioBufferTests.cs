using System.Buffers.Binary;
using System.Text;
using IronManEnv.Audio;
using NAudio.Wave;
using Xunit;

namespace IronManEnv.Tests.Audio;

public class WaveAudioBufferTests
{
    // ---------------------------------------------------------------- float <-> PCM16

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 32767)]
    [InlineData(-1f, -32768)]
    [InlineData(2f, 32767)]
    [InlineData(-2f, -32768)]
    [InlineData(float.PositiveInfinity, 32767)]
    [InlineData(float.NegativeInfinity, -32768)]
    [InlineData(float.NaN, 0)]
    [InlineData(0.5f, 16384)]
    [InlineData(-0.5f, -16384)]
    public void FloatToPcm16_ClipsAndRounds(float input, short expected)
    {
        Assert.Equal(expected, WaveAudioBuffer.FloatToPcm16(input));
    }

    [Fact]
    public void Pcm16ToFloat_AndBack_RoundTripsWithinQuantizationError()
    {
        foreach (var sample in new short[] { 0, 1, -1, 12345, -12345, short.MaxValue, short.MinValue })
        {
            var f = WaveAudioBuffer.Pcm16ToFloat(sample);
            Assert.InRange(f, -1f, 1f);
            var back = WaveAudioBuffer.FloatToPcm16(f);
            Assert.True(Math.Abs(back - sample) <= 1, $"{sample} -> {f} -> {back}");
        }
        Assert.Equal(0.5f, WaveAudioBuffer.Pcm16ToFloat(16384));
        Assert.Equal(-1f, WaveAudioBuffer.Pcm16ToFloat(short.MinValue));
    }

    [Fact]
    public void ArrayConversions_HandleEmptyAndFullScaleInputs()
    {
        Assert.Empty(WaveAudioBuffer.ToPcm16(ReadOnlySpan<float>.Empty));
        Assert.Empty(WaveAudioBuffer.ToFloat(ReadOnlySpan<short>.Empty));
        Assert.Empty(WaveAudioBuffer.ToBytes(ReadOnlySpan<short>.Empty));
        Assert.Empty(WaveAudioBuffer.FromBytes(ReadOnlySpan<byte>.Empty));

        var floats = new[] { 0f, 0.25f, -0.25f, 1.5f, -1.5f, float.NaN };
        var pcm = WaveAudioBuffer.ToPcm16(floats);
        Assert.Equal(new short[] { 0, 8192, -8192, 32767, -32768, 0 }, pcm);

        var back = WaveAudioBuffer.ToFloat(pcm);
        Assert.Equal(6, back.Length);
        Assert.Equal(0f, back[0]);
        Assert.Equal(32767 / 32768f, back[3]);
        Assert.Equal(-1f, back[4]); // short.MinValue maps exactly to -1
        Assert.True(float.IsNaN(floats[5]) && back[5] == 0f);
    }

    // ---------------------------------------------------------------- byte packing

    [Fact]
    public void ToBytes_IsLittleEndian_AndFromBytesRestoresTheSamples()
    {
        short[] samples = { 0x1234, -2, 0x00FF, short.MinValue, short.MaxValue };
        var bytes = WaveAudioBuffer.ToBytes(samples);

        Assert.Equal(samples.Length * 2, bytes.Length);
        Assert.Equal(0x34, bytes[0]);
        Assert.Equal(0x12, bytes[1]);
        Assert.Equal(0xFE, bytes[2]);
        Assert.Equal(0xFF, bytes[3]);
        Assert.Equal(samples, WaveAudioBuffer.FromBytes(bytes));
    }

    [Fact]
    public void FromBytes_IgnoresATrailingOddByte()
    {
        var bytes = WaveAudioBuffer.ToBytes(new short[] { 1, 2, 3 });
        var withOddByte = bytes.Concat(new byte[] { 0x7F }).ToArray();

        Assert.Equal(new short[] { 1, 2, 3 }, WaveAudioBuffer.FromBytes(withOddByte));
    }

    // ---------------------------------------------------------------- WAV image

    [Fact]
    public void CreateWav_WritesACanonical44ByteHeader_AndThePcmPayload()
    {
        short[] samples = { 100, -100, 32767, -32768, 0 };
        var wav = WaveAudioBuffer.CreateWav(samples);

        Assert.Equal(44 + samples.Length * 2, wav.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal(16, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(16)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)));   // PCM
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));   // mono
        Assert.Equal(16000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(32000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28))); // byte rate
        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(32)));    // block align
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));   // bits per sample
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        Assert.Equal(samples.Length * 2, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
        Assert.Equal(samples, WaveAudioBuffer.FromBytes(wav.AsSpan(44)));
    }

    [Fact]
    public void CreateWav_WithNoSamples_IsStillAValidEmptyWav()
    {
        var wav = WaveAudioBuffer.CreateWav(ReadOnlySpan<short>.Empty);

        Assert.Equal(44, wav.Length);
        Assert.Equal(36, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));

        using var reader = new WaveFileReader(new MemoryStream(wav));
        Assert.Equal(16000, reader.WaveFormat.SampleRate);
        Assert.Equal(1, reader.WaveFormat.Channels);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        Assert.Equal(0, reader.Length);
    }

    [Fact]
    public void CreateWav_RoundTripsThroughNAudiosWaveFileReader()
    {
        var samples = Pcm.VoicedTone(120, -20.0);
        var wav = WaveAudioBuffer.CreateWhisperWav(samples);

        using var reader = new WaveFileReader(new MemoryStream(wav, writable: false));
        Assert.Equal(16000, reader.WaveFormat.SampleRate);
        Assert.Equal(1, reader.WaveFormat.Channels);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        Assert.Equal(samples.Length * 2, reader.Length);
        Assert.Equal(samples.Length, reader.SampleCount);

        var decoded = new List<short>();
        var buffer = new byte[4096];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            decoded.AddRange(WaveAudioBuffer.FromBytes(buffer.AsSpan(0, read)));

        Assert.Equal(samples, decoded.ToArray());
    }

    [Fact]
    public void CreateWav_SupportsMoreThanOneChannelInTheHeader()
    {
        var wav = WaveAudioBuffer.CreateWav(new short[] { 1, 2, 3, 4 }, 44100, channels: 2);

        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        Assert.Equal(44100, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(44100 * 2 * 2, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28)));
        Assert.Equal(4, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(32)));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)));
    }

    [Fact]
    public void WriteWav_WritesTheSameBytesIntoACallerStream()
    {
        var samples = new short[] { 5, 4, 3, 2, 1 };
        using var stream = new MemoryStream();

        WaveAudioBuffer.WriteWav(stream, samples);

        Assert.Equal(WaveAudioBuffer.CreateWav(samples), stream.ToArray());
    }

    [Fact]
    public void CreateWav_RejectsInvalidFormatArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveAudioBuffer.CreateWav(new short[] { 1 }, 7999));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveAudioBuffer.CreateWav(new short[] { 1 }, 192001));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveAudioBuffer.CreateWav(new short[] { 1 }, 16000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveAudioBuffer.CreateWav(new short[] { 1 }, 16000, 9));
        Assert.Throws<ArgumentNullException>(() => WaveAudioBuffer.WriteWav(null!, new short[] { 1 }));
    }
}
