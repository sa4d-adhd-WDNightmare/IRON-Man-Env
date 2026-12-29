using System.Net;
using IronManEnv.Audio;
using Xunit;

namespace IronManEnv.Tests.Audio;

/// <summary>
/// Model manager tests using a stub HttpMessageHandler: no network and no real model download ever happens here.
/// Files are written only inside a unique temp directory that is deleted afterwards.
/// </summary>
public class WhisperModelManagerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly List<HttpClient> _clients = new();

    public void Dispose()
    {
        foreach (var client in _clients) client.Dispose();
        _temp.Dispose();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) => _responder = responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            : this((request, _) => Task.FromResult(responder(request)))
        {
        }

        public int RequestCount;
        public Uri? LastUri;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref RequestCount);
            LastUri = request.RequestUri;
            return _responder(request, cancellationToken);
        }
    }

    /// <summary>An HttpContent whose declared Content-Length can differ from the bytes it actually produces.</summary>
    private sealed class DeclaredLengthContent : HttpContent
    {
        private readonly byte[] _body;
        private readonly long _declaredLength;

        public DeclaredLengthContent(byte[] body, long declaredLength)
        {
            _body = body;
            _declaredLength = declaredLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_body, 0, _body.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }
    }

    private WhisperModelManager CreateManager(StubHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _clients.Add(client);
        return new WhisperModelManager(_temp.Path, client);
    }

    private static byte[] Body(long length)
    {
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)(i % 251);
        return data;
    }

    private static long PlausibleLength => WhisperModelManager.MinimumPlausibleSizeBytes + 4096;

    private static HttpResponseMessage Ok(HttpContent content) => new(HttpStatusCode.OK) { Content = content };

    // ---------------------------------------------------------------- construction and paths (no I/O)

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsBlankDirectories(string? directory)
    {
        Assert.Throws<ArgumentException>(() => new WhisperModelManager(directory!));
    }

    [Fact]
    public void Constants_DescribeTheOfficialMultilingualBaseModel()
    {
        Assert.Equal("ggml-base.bin", WhisperModelManager.DefaultModelFileName);
        Assert.Equal("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin", WhisperModelManager.DefaultModelUrl);
        Assert.Equal(new Uri(WhisperModelManager.DefaultModelUrl), WhisperModelManager.DefaultModelUri);
        Assert.Equal("huggingface.co", WhisperModelManager.DefaultModelUri.Host);
    }

    [Fact]
    public void Constructor_ResolvesTheDirectory_AndExposesTheDefaultModelPath()
    {
        var relative = Path.Combine("some", "relative", "models");
        var manager = new WhisperModelManager(relative);

        Assert.Equal(Path.GetFullPath(relative), manager.ModelDirectory);
        Assert.Equal(Path.Combine(manager.ModelDirectory, "ggml-base.bin"), manager.DefaultModelPath);
        Assert.Equal(WhisperModelManager.DefaultModelFileName, Path.GetFileName(manager.DefaultModelPath));
    }

    [Fact]
    public void ConstructingAndQueryingPaths_HasNoSideEffects()
    {
        var missingDirectory = _temp.File("never-created-by-the-manager");
        var manager = new WhisperModelManager(missingDirectory);

        Assert.Equal(Path.Combine(missingDirectory, "ggml-base.bin"), manager.ResolveModelPath(null));
        Assert.Equal(Path.Combine(missingDirectory, "other.bin"), manager.ResolveModelPath("other.bin"));
        Assert.False(manager.IsModelReady());
        Assert.False(manager.IsModelReady("other.bin"));

        Assert.False(Directory.Exists(missingDirectory));
    }

    [Fact]
    public void ResolveModelPath_UsesTheDefaultForBlank_ModelDirectoryForRelative_AndAsIsForAbsolute()
    {
        var manager = new WhisperModelManager(_temp.Path);
        var absolute = Path.Combine(Path.GetPathRoot(_temp.Path)!, "elsewhere", "ggml-small.bin");
        Assert.True(Path.IsPathFullyQualified(absolute));

        Assert.Equal(manager.DefaultModelPath, manager.ResolveModelPath(null));
        Assert.Equal(manager.DefaultModelPath, manager.ResolveModelPath(""));
        Assert.Equal(manager.DefaultModelPath, manager.ResolveModelPath("   "));
        Assert.Equal(Path.Combine(_temp.Path, "ggml-small.bin"), manager.ResolveModelPath("ggml-small.bin"));
        Assert.Equal(Path.Combine(_temp.Path, "nested", "ggml-small.bin"), manager.ResolveModelPath(Path.Combine("nested", "ggml-small.bin")));
        Assert.Equal(Path.GetFullPath(absolute), manager.ResolveModelPath(absolute));
        Assert.Equal(Path.GetFullPath(absolute), manager.ResolveModelPath("  " + absolute + "  "));
    }

    // ---------------------------------------------------------------- readiness

    [Fact]
    public void IsModelReady_NeedsTheFinalFileWithAPlausibleSize_PartFilesNeverCount()
    {
        Directory.CreateDirectory(_temp.Path);
        var manager = new WhisperModelManager(_temp.Path);

        Assert.False(manager.IsModelReady());

        // A large .part file is still only a partial download.
        using (var part = new FileStream(manager.DefaultModelPath + ".part", FileMode.CreateNew, FileAccess.Write))
            part.SetLength(PlausibleLength);
        Assert.False(manager.IsModelReady());

        // A too-small final file is a stub, not a model.
        using (var stub = new FileStream(manager.DefaultModelPath, FileMode.CreateNew, FileAccess.Write))
            stub.SetLength(WhisperModelManager.MinimumPlausibleSizeBytes - 1);
        Assert.False(manager.IsModelReady());

        using (var final = new FileStream(manager.DefaultModelPath, FileMode.Open, FileAccess.ReadWrite))
            final.SetLength(WhisperModelManager.MinimumPlausibleSizeBytes);
        Assert.True(manager.IsModelReady());

        // An explicit configured path is checked the same way and overrides the default.
        var explicitPath = _temp.File("custom.bin");
        Assert.False(manager.IsModelReady(explicitPath));
        using (var custom = new FileStream(explicitPath, FileMode.CreateNew, FileAccess.Write))
            custom.SetLength(PlausibleLength);
        Assert.True(manager.IsModelReady(explicitPath));
        Assert.False(manager.IsModelReady(_temp.File("missing.bin")));
    }

    // ---------------------------------------------------------------- successful downloads

    [Fact]
    public async Task EnsureModelAsync_DownloadsToPartThenMovesIntoPlace_AndReportsProgress()
    {
        var body = Body(PlausibleLength);
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(body)));
        var manager = CreateManager(handler);
        var progress = new RecordingProgress();

        Assert.False(File.Exists(manager.DefaultModelPath));
        await manager.EnsureModelAsync(progress);

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(WhisperModelManager.DefaultModelUri, handler.LastUri);
        Assert.True(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.Equal(body.Length, new FileInfo(manager.DefaultModelPath).Length);
        Assert.Equal(body, await File.ReadAllBytesAsync(manager.DefaultModelPath));
        Assert.True(manager.IsModelReady());

        var values = progress.Values;
        Assert.NotEmpty(values);
        Assert.Equal(1.0, values[^1]);
        Assert.All(values, v => Assert.InRange(v, 0.0, 1.0));
        Assert.Contains(values, v => v > 0.0 && v < 1.0);
    }

    [Fact]
    public async Task EnsureModelAsync_WhenTheModelIsAlreadyReady_SkipsTheDownload()
    {
        var body = Body(PlausibleLength);
        var handler = new StubHandler(_ => throw new InvalidOperationException("must not download when the model is ready"));
        var manager = CreateManager(handler);
        Directory.CreateDirectory(_temp.Path);
        await File.WriteAllBytesAsync(manager.DefaultModelPath, body);

        var progress = new RecordingProgress();
        await manager.EnsureModelAsync(progress);

        Assert.Equal(0, handler.RequestCount);
        Assert.Equal(new[] { 1.0 }, progress.Values);
        Assert.True(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_ReplacesATooSmallExistingFile()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);
        Directory.CreateDirectory(_temp.Path);
        await File.WriteAllBytesAsync(manager.DefaultModelPath, new byte[100]);

        await manager.EnsureModelAsync();

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(PlausibleLength, new FileInfo(manager.DefaultModelPath).Length);
        Assert.True(manager.IsModelReady());
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
    }

    [Fact]
    public async Task EnsureModelAsync_CleansAStalePartFile()
    {
        Directory.CreateDirectory(_temp.Path);
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);
        await File.WriteAllTextAsync(manager.DefaultModelPath + ".part", "leftover from an interrupted run");

        await manager.EnsureModelAsync();

        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.True(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_WithNoProgressReporter_StillWorks()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);

        await manager.EnsureModelAsync(null);

        Assert.True(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_ConcurrentCalls_OnlyDownloadOnce()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);

        await Task.WhenAll(manager.EnsureModelAsync(), manager.EnsureModelAsync(), manager.EnsureModelAsync());

        Assert.Equal(1, handler.RequestCount);
        Assert.True(manager.IsModelReady());
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
    }

    // ---------------------------------------------------------------- failures never leave a "ready" partial model

    [Fact]
    public async Task EnsureModelAsync_HttpError_Throws_AndLeavesNoFiles()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("not found") });
        var manager = CreateManager(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => manager.EnsureModelAsync());

        Assert.Equal(1, handler.RequestCount);
        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_NetworkFailure_Propagates_AndLeavesNoFiles()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("offline"));
        var manager = CreateManager(handler);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => manager.EnsureModelAsync());

        Assert.Contains("offline", error.Message);
        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_CancellationDuringDownload_RemovesPart_AndTheModelIsNotReady()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);
        using var cts = new CancellationTokenSource();
        var progress = new RecordingProgress
        {
            // Cancel synchronously as soon as the first chunk has been accounted for.
            OnReport = value =>
            {
                if (value > 0.0 && value < 1.0) cts.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.EnsureModelAsync(progress, cts.Token));

        Assert.True(progress.Values.Count > 0);
        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(manager.IsModelReady());

        // The failed attempt does not poison the manager: a fresh call downloads and succeeds.
        var retry = new RecordingProgress();
        await manager.EnsureModelAsync(retry);
        Assert.Equal(2, handler.RequestCount);
        Assert.True(manager.IsModelReady());
        Assert.Equal(1.0, retry.Values[^1]);
    }

    [Fact]
    public async Task EnsureModelAsync_AlreadyCancelledToken_DoesNothing()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(PlausibleLength))));
        var manager = CreateManager(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.EnsureModelAsync(null, cts.Token));

        Assert.Equal(0, handler.RequestCount);
        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(Directory.Exists(_temp.Path));
    }

    [Fact]
    public async Task EnsureModelAsync_BodyShorterThanDeclaredLength_Throws_AndRemovesPart()
    {
        var actual = Body(PlausibleLength - 1000);
        var handler = new StubHandler(_ => Ok(new DeclaredLengthContent(actual, PlausibleLength)));
        var manager = CreateManager(handler);

        await Assert.ThrowsAsync<IOException>(() => manager.EnsureModelAsync());

        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(manager.IsModelReady());
    }

    [Fact]
    public async Task EnsureModelAsync_ImplausiblySmallBody_Throws_AndRemovesPart()
    {
        var handler = new StubHandler(_ => Ok(new ByteArrayContent(Body(2048))));
        var manager = CreateManager(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() => manager.EnsureModelAsync());

        Assert.False(File.Exists(manager.DefaultModelPath));
        Assert.False(File.Exists(manager.DefaultModelPath + ".part"));
        Assert.False(manager.IsModelReady());
    }
}
