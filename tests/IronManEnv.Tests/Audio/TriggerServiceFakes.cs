using IronManEnv.Audio;
using IronManEnv.Core;

namespace IronManEnv.Tests.Audio;

/// <summary>Fake speech recognizer: never loads Whisper, never touches audio files.</summary>
internal sealed class FakeSpeechRecognizer : ISpeechRecognizer
{
    private readonly object _sync = new();
    private int _callCount;

    public bool IsReady { get; set; } = true;
    public string Transcript = "open notepad";

    /// <summary>When set, replaces the default immediate transcript (may block, cancel or throw).</summary>
    public Func<byte[], string, CancellationToken, Task<string>>? Handler;

    public int CallCount => Volatile.Read(ref _callCount);

    public byte[]? LastWav { get; private set; }
    public string? LastLanguage { get; private set; }
    public CancellationToken LastToken { get; private set; }
    public bool Disposed { get; private set; }

    public Task<string> TranscribeWavAsync(byte[] wavBytes, string language, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _callCount);
        lock (_sync)
        {
            LastWav = wavBytes;
            LastLanguage = language;
            LastToken = ct;
        }
        var handler = Handler;
        return handler is not null ? handler(wavBytes, language, ct) : Task.FromResult(Transcript);
    }

    public byte[]? LastWavSnapshot()
    {
        lock (_sync) return LastWav;
    }

    public (string? Language, CancellationToken Token) LastCallInfo()
    {
        lock (_sync) return (LastLanguage, LastToken);
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Wraps the real Core <see cref="CommandMatcher"/>, records calls and allows per-test overrides/exceptions.</summary>
internal sealed class RecordingMatcher : ICommandMatcher
{
    private readonly CommandMatcher _inner = new();
    private readonly object _sync = new();

    public Func<string, TriggerMatch?>? SpeechOverride { get; set; }
    public Func<int, TriggerMatch?>? ClapOverride { get; set; }
    public Exception? SpeechException { get; set; }
    public Exception? ClapException { get; set; }

    public IReadOnlyList<string> SpeechCalls
    {
        get
        {
            lock (_sync) return _speechCalls.ToArray();
        }
    }

    public IReadOnlyList<int> ClapCalls
    {
        get
        {
            lock (_sync) return _clapCalls.ToArray();
        }
    }

    private readonly List<string> _speechCalls = new();
    private readonly List<int> _clapCalls = new();

    public TriggerMatch? MatchSpeech(string transcript, AppSettings settings)
    {
        lock (_sync) _speechCalls.Add(transcript);
        if (SpeechException is not null) throw SpeechException;
        var over = SpeechOverride;
        return over is not null ? over(transcript) : _inner.MatchSpeech(transcript, settings);
    }

    public TriggerMatch? MatchClapCount(int count, AppSettings settings)
    {
        lock (_sync) _clapCalls.Add(count);
        if (ClapException is not null) throw ClapException;
        var over = ClapOverride;
        return over is not null ? over(count) : _inner.MatchClapCount(count, settings);
    }
}
