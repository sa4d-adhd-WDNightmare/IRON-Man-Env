using IronManEnv.Audio;
using Xunit;

namespace IronManEnv.Tests.Audio;

/// <summary>
/// Model-free tests for the lazy Whisper recognizer. No model is downloaded, no native transcription is performed
/// (that would need a real ggml model and is covered only by the manual check notes), and no microphone is involved.
/// </summary>
public class WhisperSpeechRecognizerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private string CreateFile(long length)
    {
        Directory.CreateDirectory(_temp.Path);
        var path = _temp.File("model-" + Guid.NewGuid().ToString("N") + ".bin");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.SetLength(length);
        }
        return path;
    }

    private static byte[] ValidWav() => WaveAudioBuffer.CreateWhisperWav(new short[1600]);

    // ---------------------------------------------------------------- construction / readiness

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsNullOrBlankModelPath(string? path)
    {
        Assert.Throws<ArgumentException>(() => new WhisperSpeechRecognizer(path!));
    }

    [Fact]
    public void Constructor_StoresAnAbsolutePath_AndTouchesNothing()
    {
        var relative = Path.Combine("some", "missing", "ggml-base.bin");
        var expected = Path.GetFullPath(relative);

        var recognizer = new WhisperSpeechRecognizer(relative);

        Assert.Equal(expected, recognizer.ModelPath);
        Assert.False(File.Exists(expected));
        Assert.False(recognizer.IsReady);
    }

    [Fact]
    public void IsReady_IsFalse_WhenTheModelFileIsMissing_AndNothingIsCreated()
    {
        var path = _temp.File("missing.bin");
        var recognizer = new WhisperSpeechRecognizer(path);

        Assert.False(recognizer.IsReady);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(_temp.Path));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1024L)]
    [InlineData(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes - 1)]
    public void IsReady_IsFalse_ForFilesSmallerThanThePlausibleSize(long length)
    {
        var recognizer = new WhisperSpeechRecognizer(CreateFile(length));

        Assert.False(recognizer.IsReady);
    }

    [Fact]
    public void IsReady_IsTrue_AtThePlausibleSize_AndRechecksTheFileOnEveryRead()
    {
        var path = CreateFile(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes - 1);
        var recognizer = new WhisperSpeechRecognizer(path);
        Assert.False(recognizer.IsReady);

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes);
        }
        Assert.True(recognizer.IsReady);

        File.Delete(path);
        Assert.False(recognizer.IsReady);
    }

    [Fact]
    public void MinimumPlausibleSize_IsTheSameForTheModelManager()
    {
        Assert.Equal(WhisperModelManager.MinimumPlausibleSizeBytes, WhisperSpeechRecognizer.MinimumPlausibleSizeBytes);
        Assert.True(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes >= 8L * 1024 * 1024);
    }

    // ---------------------------------------------------------------- argument handling without a model

    [Fact]
    public async Task Transcribe_RejectsArguments_BeforeTouchingWhisper()
    {
        var recognizer = new WhisperSpeechRecognizer(_temp.File("missing.bin"));

        await Assert.ThrowsAsync<ArgumentNullException>(() => recognizer.TranscribeWavAsync(null!, "auto"));
        await Assert.ThrowsAsync<ArgumentException>(() => recognizer.TranscribeWavAsync(Array.Empty<byte>(), "auto"));
    }

    [Fact]
    public async Task Transcribe_WithMissingModel_ThrowsInvalidOperationException_NotANativeLibraryError()
    {
        var recognizer = new WhisperSpeechRecognizer(_temp.File("missing.bin"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            recognizer.TranscribeWavAsync(ValidWav(), "auto"));

        Assert.Contains("missing", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(recognizer.IsReady);
    }

    [Fact]
    public async Task Transcribe_WithSmallStubModel_ThrowsInvalidOperationException()
    {
        var recognizer = new WhisperSpeechRecognizer(CreateFile(4096));

        await Assert.ThrowsAsync<InvalidOperationException>(() => recognizer.TranscribeWavAsync(ValidWav(), "auto"));
    }

    [Fact]
    public async Task Transcribe_WithAnAlreadyCancelledToken_ThrowsOperationCanceled_BeforeLoadingTheModel()
    {
        // A plausibly sized (all-zero) file makes IsReady true, but a cancelled token must stop the call before
        // WhisperFactory.FromPath is ever reached: this throws OperationCanceledException, not a native/model error.
        var recognizer = new WhisperSpeechRecognizer(CreateFile(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes));
        Assert.True(recognizer.IsReady);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            recognizer.TranscribeWavAsync(ValidWav(), "auto", cts.Token));

        await recognizer.DisposeAsync();
    }

    // ---------------------------------------------------------------- disposal

    [Fact]
    public async Task DisposeAsync_IsIdempotent_AndAfterwardsTheRecognizerIsNotReadyAndRejectsWork()
    {
        var recognizer = new WhisperSpeechRecognizer(CreateFile(WhisperSpeechRecognizer.MinimumPlausibleSizeBytes));
        Assert.True(recognizer.IsReady);

        await recognizer.DisposeAsync();
        await recognizer.DisposeAsync();

        Assert.False(recognizer.IsReady);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => recognizer.TranscribeWavAsync(ValidWav(), "auto"));
    }

    [Fact]
    public async Task DisposeAsync_WithoutEverTranscribing_IsSafe()
    {
        var recognizer = new WhisperSpeechRecognizer(_temp.File("missing.bin"));

        await recognizer.DisposeAsync();

        Assert.False(recognizer.IsReady);
    }
}
