using System.Net;

namespace IronManEnv.Audio;

/// <summary>Shared plausibility check for local ggml Whisper model files.</summary>
internal static class WhisperModelFiles
{
    /// <summary>
    /// Smallest file we are willing to treat as a real Whisper model. The smallest full whisper.cpp ggml models
    /// (tiny / tiny quantized) are tens of megabytes, so anything below 8 MiB is a stub, an error page or a partial file.
    /// </summary>
    public const long MinimumPlausibleSizeBytes = 8L * 1024 * 1024;

    public static bool IsPlausible(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return false;
        try
        {
            var info = new FileInfo(fullPath);
            return info.Exists && info.Length >= MinimumPlausibleSizeBytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

/// <summary>
/// Manages the local multilingual Whisper model. Nothing here touches the network or the file system until
/// <see cref="EnsureModelAsync"/> is explicitly called: constructing the manager, resolving paths and checking
/// readiness are side-effect free. A download goes to a <c>.part</c> file in the model directory and is only moved
/// into place (same-directory rename) after it completed and passed the size checks; a partial file is never "ready".
/// </summary>
public sealed class WhisperModelManager
{
    /// <summary>File name of the default multilingual model (whisper.cpp's ggml-base, about 148 MB).</summary>
    public const string DefaultModelFileName = "ggml-base.bin";

    /// <summary>Official whisper.cpp model repository on Hugging Face.</summary>
    public const string DefaultModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin";

    /// <summary>Minimum plausible model size (8 MiB); see <see cref="WhisperModelFiles.MinimumPlausibleSizeBytes"/>.</summary>
    public const long MinimumPlausibleSizeBytes = WhisperModelFiles.MinimumPlausibleSizeBytes;

    private const int CopyBufferBytes = 64 * 1024;

    private static readonly HttpClient SharedClient = CreateSharedClient();

    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _downloadGate = new(1, 1);

    /// <summary>Creates a manager for <paramref name="modelDirectory"/>. No directory is created and nothing is downloaded.</summary>
    public WhisperModelManager(string modelDirectory)
        : this(modelDirectory, null)
    {
    }

    /// <summary>Creates a manager using a caller-supplied <see cref="HttpClient"/> (tests / custom networking).</summary>
    public WhisperModelManager(string modelDirectory, HttpClient? httpClient)
    {
        if (string.IsNullOrWhiteSpace(modelDirectory))
            throw new ArgumentException("A model directory is required.", nameof(modelDirectory));
        ModelDirectory = Path.GetFullPath(modelDirectory);
        _httpClient = httpClient ?? SharedClient;
    }

    /// <summary>Absolute path of the directory that holds the managed default model.</summary>
    public string ModelDirectory { get; }

    /// <summary>Absolute path of the managed default model: <c>&lt;ModelDirectory&gt;\ggml-base.bin</c>.</summary>
    public string DefaultModelPath => Path.Combine(ModelDirectory, DefaultModelFileName);

    /// <summary>Downloads the default model from the official whisper.cpp Hugging Face repository.</summary>
    public static Uri DefaultModelUri { get; } = new(DefaultModelUrl, UriKind.Absolute);

    /// <summary>
    /// Resolves an explicit configured model path, or the managed default path when the setting is blank.
    /// Relative explicit paths are resolved against <see cref="ModelDirectory"/>; nothing is checked for existence here.
    /// </summary>
    public string ResolveModelPath(string? configuredModelPath)
    {
        if (string.IsNullOrWhiteSpace(configuredModelPath)) return DefaultModelPath;
        var trimmed = configuredModelPath.Trim();
        return Path.IsPathFullyQualified(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.GetFullPath(Path.Combine(ModelDirectory, trimmed));
    }

    /// <summary>
    /// True when the resolved model file exists and has a plausible size. For a blank setting this checks the managed
    /// default model. Never downloads, never creates files.
    /// </summary>
    public bool IsModelReady(string? configuredModelPath = null) => WhisperModelFiles.IsPlausible(ResolveModelPath(configuredModelPath));

    /// <summary>
    /// Ensures the managed default model exists. If it is already plausible this returns immediately and reports 1.0.
    /// Otherwise the file is downloaded (only when this method is called) to <c>ggml-base.bin.part</c> and renamed
    /// into place after the download completed. On cancellation or any error the <c>.part</c> file is deleted and the
    /// exception propagates; a partial download is never treated as ready. Concurrent calls are serialized.
    /// </summary>
    public async Task EnsureModelAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
        var partPath = DefaultModelPath + ".part";
        try
        {
            if (WhisperModelFiles.IsPlausible(DefaultModelPath))
            {
                progress?.Report(1.0);
                return;
            }

            Directory.CreateDirectory(ModelDirectory);
            TryDelete(partPath);

            using var request = new HttpRequestMessage(HttpMethod.Get, DefaultModelUri);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var contentLength = response.Content.Headers.ContentLength;
            long? totalBytes = contentLength is > 0 ? contentLength : null;
            long downloadedBytes = 0;

            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var destination = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[CopyBufferBytes];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    downloadedBytes += read;
                    if (totalBytes is long total and > 0)
                        progress?.Report(Math.Min(1.0, (double)downloadedBytes / total));
                }

                await destination.FlushAsync(ct).ConfigureAwait(false);

                if (totalBytes is long expected && downloadedBytes != expected)
                    throw new IOException($"The Whisper model download was incomplete: received {downloadedBytes} of {expected} bytes.");
                if (downloadedBytes < MinimumPlausibleSizeBytes)
                    throw new InvalidDataException($"The downloaded Whisper model is implausibly small ({downloadedBytes} bytes); the server may have returned an error page.");
            }

            ct.ThrowIfCancellationRequested();
            // Same-directory rename: atomic on a single volume and only happens after a complete, validated download.
            File.Move(partPath, DefaultModelPath, overwrite: true);
            progress?.Report(1.0);
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
        finally
        {
            _downloadGate.Release();
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup: the .part file is never considered a ready model anyway.
        }
    }

    private static HttpClient CreateSharedClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(30)
        };
        // Downloads can be large and slow; cancellation is supplied by callers via CancellationToken.
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }
}
