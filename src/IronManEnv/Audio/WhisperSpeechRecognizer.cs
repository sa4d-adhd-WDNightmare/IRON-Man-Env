using System.Text;
using IronManEnv.Core;
using Whisper.net;

namespace IronManEnv.Audio;

/// <summary>
/// Local, offline speech recognizer backed by Whisper.net. The native Whisper factory is created lazily on the first
/// transcription; constructing the object only stores the model path. Audio is passed as an in-memory WAV image and
/// is never written to disk or uploaded anywhere. One transcription runs at a time.
/// </summary>
public sealed class WhisperSpeechRecognizer : ISpeechRecognizer
{
    /// <summary>A model file must exist and be at least this large before <see cref="IsReady"/> is true.</summary>
    public const long MinimumPlausibleSizeBytes = WhisperModelFiles.MinimumPlausibleSizeBytes;

    private readonly string _modelPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WhisperFactory? _factory;
    private int _disposed;

    /// <summary>Stores the local model path. No file is opened and no native Whisper library is loaded here.</summary>
    public WhisperSpeechRecognizer(string modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath))
            throw new ArgumentException("A local Whisper model path is required.", nameof(modelPath));
        try
        {
            _modelPath = Path.GetFullPath(modelPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException("The Whisper model path is not valid.", nameof(modelPath), ex);
        }
    }

    /// <summary>Absolute path of the local ggml model this recognizer uses.</summary>
    public string ModelPath => _modelPath;

    /// <summary>True only when the model file exists and has a plausible size. Re-checked on every read.</summary>
    public bool IsReady => Volatile.Read(ref _disposed) == 0 && WhisperModelFiles.IsPlausible(_modelPath);

    /// <summary>
    /// Transcribes an in-memory 16 kHz mono 16-bit WAV image with the local Whisper model. Language may be
    /// <c>"auto"</c> (or blank) for automatic language detection. Cancellation is observed while waiting for the
    /// single transcription slot and is forwarded to Whisper.net's async processing.
    /// </summary>
    public async Task<string> TranscribeWavAsync(byte[] wavBytes, string language, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(wavBytes);
        if (wavBytes.Length == 0) throw new ArgumentException("The WAV audio is empty.", nameof(wavBytes));
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!WhisperModelFiles.IsPlausible(_modelPath))
            throw new InvalidOperationException($"The Whisper model at '{_modelPath}' is missing or incomplete. Download it before using voice commands.");
        ct.ThrowIfCancellationRequested();

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ct.ThrowIfCancellationRequested();

            // Only the factory (loaded model) is cached; a cheap processor is created per call so language changes
            // cannot leak state between transcriptions.
            var factory = _factory ??= WhisperFactory.FromPath(_modelPath);
            var builder = factory.CreateBuilder();
            var normalizedLanguage = NormalizeLanguage(language);
            if (normalizedLanguage.Length == 0)
                builder.WithLanguageDetection();
            else
                builder.WithLanguage(normalizedLanguage);

            var processor = builder.Build();
            try
            {
                using var stream = new MemoryStream(wavBytes, writable: false);
                var transcript = new StringBuilder();
                await foreach (var segment in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
                {
                    if (!string.IsNullOrEmpty(segment.Text)) transcript.Append(segment.Text);
                }
                return transcript.ToString().Trim();
            }
            finally
            {
                await processor.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Waits for any in-flight transcription, then releases the native Whisper factory. Safe to call repeatedly.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _factory?.Dispose();
            _factory = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string NormalizeLanguage(string? language)
    {
        var value = language?.Trim();
        if (string.IsNullOrEmpty(value) || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) return "";
        return value.ToLowerInvariant();
    }
}
