using System.Buffers.Binary;
using System.Diagnostics;
using IronManEnv.Audio;
using IronManEnv.Core;
using Xunit.Sdk;

namespace IronManEnv.Tests.Audio;

/// <summary>Synthetic, fully deterministic PCM generators. No microphone is ever involved.</summary>
internal static class Pcm
{
    public const int Rate = 16000;

    public static int Count(int milliseconds, int sampleRate = Rate) => (int)Math.Round(milliseconds * sampleRate / 1000.0);

    public static short[] Silence(int milliseconds, int sampleRate = Rate) => new short[Count(milliseconds, sampleRate)];

    public static short[] Concat(params short[][] parts)
    {
        var total = 0;
        foreach (var part in parts) total += part.Length;
        var result = new short[total];
        var offset = 0;
        foreach (var part in parts)
        {
            Array.Copy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }

    public static double Rms(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0;
        double sum = 0;
        foreach (var s in samples)
        {
            double v = s / 32768.0;
            sum += v * v;
        }
        return Math.Sqrt(sum / samples.Length);
    }

    public static double RmsDb(ReadOnlySpan<short> samples)
    {
        var rms = Rms(samples);
        return rms <= 0 ? -120.0 : 20.0 * Math.Log10(rms);
    }

    public static short[] Scaled(short[] samples, double factor)
    {
        var result = new short[samples.Length];
        for (var i = 0; i < samples.Length; i++)
            result[i] = (short)Math.Clamp(Math.Round(samples[i] * factor), short.MinValue, short.MaxValue);
        return result;
    }

    private static short Clip(double value) => (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    private static uint Next(ref uint state)
    {
        state = unchecked(state * 1664525u + 1013904223u);
        return state;
    }

    /// <summary>Uniform white noise with the requested RMS level in dBFS.</summary>
    public static short[] Noise(double rmsDb, int milliseconds, int seed = 12345, int sampleRate = Rate)
    {
        var count = Count(milliseconds, sampleRate);
        var result = new short[count];
        var target = Math.Pow(10, rmsDb / 20.0) * 32768.0 * Math.Sqrt(3.0); // uniform distribution amplitude for that RMS
        var state = unchecked((uint)seed * 2654435761u + 17u);
        for (var i = 0; i < count; i++)
        {
            var u = (Next(ref state) >> 8) / (double)(1 << 24); // 0..1
            result[i] = Clip((u * 2.0 - 1.0) * target);
        }
        return result;
    }

    /// <summary>
    /// A hand-clap-like burst: full-amplitude noise from the first sample with a fast exponential decay.
    /// At <paramref name="peak"/> 0.9 the first 5 ms hop is about -7 dBFS.
    /// </summary>
    public static short[] Clap(double peak = 0.9, double decayMs = 12.0, int seed = 7, int sampleRate = Rate, int lengthMs = 100)
    {
        var count = Count(lengthMs, sampleRate);
        var result = new short[count];
        var state = unchecked((uint)seed * 2654435761u + 17u);
        for (var i = 0; i < count; i++)
        {
            var t = i * 1000.0 / sampleRate;
            var envelope = Math.Exp(-t / decayMs);
            var u = (Next(ref state) >> 8) / (double)(1 << 24);
            result[i] = Clip((u * 2.0 - 1.0) * peak * envelope * 32767.0);
        }
        return result;
    }

    /// <summary>A clap calibrated so its first 5 ms RMS hop equals <paramref name="firstHopRmsDb"/> dBFS.</summary>
    public static short[] ClapAtFirstHopRmsDb(double firstHopRmsDb, double decayMs = 12.0, int seed = 7, int sampleRate = Rate)
    {
        var probe = Clap(1.0, decayMs, seed, sampleRate);
        var hop = Math.Max(1, (int)Math.Round(sampleRate * 0.005));
        var probeRms = Rms(probe.AsSpan(0, hop));
        var targetRms = Math.Pow(10, firstHopRmsDb / 20.0);
        return Clap(targetRms / probeRms, decayMs, seed, sampleRate);
    }

    /// <summary>A pure sustained sine (speech-like voiced energy but with no envelope shape).</summary>
    public static short[] Tone(double rmsDb, int milliseconds, double frequency = 180.0, int sampleRate = Rate)
    {
        var count = Count(milliseconds, sampleRate);
        var result = new short[count];
        var amplitude = Math.Pow(10, rmsDb / 20.0) * Math.Sqrt(2.0);
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)sampleRate;
            result[i] = Clip(amplitude * Math.Sin(2 * Math.PI * frequency * t) * 32767.0);
        }
        return result;
    }

    /// <summary>A harmonic, slowly amplitude-modulated sustained tone that resembles a voiced vowel.</summary>
    public static short[] VoicedTone(int milliseconds, double rmsDb = -18.0, int sampleRate = Rate, double f0 = 140.0)
    {
        var count = Count(milliseconds, sampleRate);
        var raw = new double[count];
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)sampleRate;
            var harmonic = 0.6 * Math.Sin(2 * Math.PI * f0 * t)
                           + 0.25 * Math.Sin(2 * Math.PI * 2 * f0 * t + 0.4)
                           + 0.15 * Math.Sin(2 * Math.PI * 3 * f0 * t + 1.1);
            var modulation = 0.75 + 0.25 * Math.Sin(2 * Math.PI * 3.5 * t);
            raw[i] = harmonic * modulation;
        }
        double sum = 0;
        foreach (var v in raw) sum += v * v;
        var scale = Math.Pow(10, rmsDb / 20.0) / Math.Sqrt(sum / count);
        var result = new short[count];
        for (var i = 0; i < count; i++) result[i] = Clip(raw[i] * scale * 32767.0);
        return result;
    }

    /// <summary>Wraps PCM16 samples as little-endian bytes in chunks of <paramref name="frameMs"/>.</summary>
    public static IEnumerable<byte[]> Frames(short[] samples, int frameMs = 20, int sampleRate = Rate)
    {
        var frameSamples = Count(frameMs, sampleRate);
        for (var offset = 0; offset < samples.Length; offset += frameSamples)
        {
            var length = Math.Min(frameSamples, samples.Length - offset);
            var bytes = new byte[length * 2];
            for (var i = 0; i < length; i++)
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[offset + i]);
            yield return bytes;
        }
    }

    /// <summary>Feeds samples to a clap detector in frames and aggregates the updates.</summary>
    public static ClapSummary Run(ClapDetector detector, short[] samples, int frameMs = 20, int sampleRate = Rate)
    {
        var summary = new ClapSummary();
        foreach (var frame in Frames(samples, frameMs, sampleRate))
            summary.Add(detector.ProcessFrame(frame));
        return summary;
    }

    /// <summary>Feeds samples to a speech detector in frames and aggregates the updates.</summary>
    public static SpeechSummary Run(SpeechActivityDetector detector, short[] samples, int frameMs = 20, int sampleRate = Rate)
    {
        var summary = new SpeechSummary();
        foreach (var frame in Frames(samples, frameMs, sampleRate))
            summary.Add(detector.Process(frame));
        return summary;
    }
}

internal sealed class ClapSummary
{
    public int TotalClaps { get; private set; }
    public int CompletionCount { get; private set; }
    public int LastCompletedClapCount { get; private set; }
    public bool AnyTargetReached { get; private set; }
    public int LastClapCount { get; private set; }

    public void Add(ClapDetectorUpdate update)
    {
        TotalClaps += update.ClapsDetected;
        LastClapCount = update.ClapCount;
        if (update.TargetReached) AnyTargetReached = true;
        if (update.SequenceCompleted)
        {
            CompletionCount++;
            LastCompletedClapCount = update.CompletedClapCount;
        }
    }
}

internal sealed class SpeechSummary
{
    public int StartedCount { get; private set; }
    public int EndedCount { get; private set; }
    public int AcceptedCount { get; private set; }
    public int RejectedCount { get; private set; }
    public List<short[]> Captured { get; } = new();
    public bool LastIsSpeaking { get; private set; }

    public void Add(SpeechActivityUpdate update)
    {
        if (update.SpeechStarted) StartedCount++;
        if (update.SpeechEnded)
        {
            EndedCount++;
            if (update.UtteranceAccepted)
            {
                AcceptedCount++;
                if (update.CapturedAudio is not null) Captured.Add(update.CapturedAudio);
            }
            else
            {
                RejectedCount++;
            }
        }
        LastIsSpeaking = update.IsSpeaking;
    }
}

/// <summary>Thread-safe event recorder for <see cref="TriggerService"/> tests.</summary>
internal sealed class TriggerEvents
{
    private readonly object _lock = new();
    private readonly List<TriggerStateChangedEventArgs> _states = new();
    private readonly List<TriggerDetectedEventArgs> _triggers = new();
    private readonly List<AppNotificationEventArgs> _notifications = new();

    public TriggerEvents(TriggerService service)
    {
        service.StateChanged += (_, e) =>
        {
            lock (_lock) _states.Add(e);
        };
        service.TriggerDetected += (_, e) =>
        {
            lock (_lock) _triggers.Add(e);
        };
        service.Notification += (_, e) =>
        {
            lock (_lock) _notifications.Add(e);
        };
    }

    public IReadOnlyList<TriggerStateChangedEventArgs> States
    {
        get
        {
            lock (_lock) return _states.ToArray();
        }
    }

    public IReadOnlyList<TriggerDetectedEventArgs> Triggers
    {
        get
        {
            lock (_lock) return _triggers.ToArray();
        }
    }

    public IReadOnlyList<AppNotificationEventArgs> Notifications
    {
        get
        {
            lock (_lock) return _notifications.ToArray();
        }
    }

    public int IdleCount
    {
        get
        {
            lock (_lock) return _states.Count(s => s.State == ListenerState.Idle);
        }
    }

    public static async Task WaitForAsync(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.ElapsedMilliseconds > timeoutMs) throw new XunitException($"Timed out after {timeoutMs} ms waiting for: {what}");
            await Task.Delay(5).ConfigureAwait(false);
        }
    }

    public Task WaitForAsync(Func<TriggerEvents, bool> condition, string what, int timeoutMs = 5000) =>
        WaitForAsync(() => condition(this), what, timeoutMs);
}

/// <summary>Fake microphone used in place of NAudio; it records lifecycle calls and never touches real hardware.</summary>
internal sealed class FakeAudioCapture : IAudioCapture
{
    private readonly object _sync = new();

    public FakeAudioCapture(AudioCaptureFormat format) => Format = format;

    public AudioCaptureFormat Format { get; }
    public event EventHandler<AudioCaptureDataEventArgs>? DataAvailable;
    public event EventHandler<AudioCaptureErrorEventArgs>? Error;

    public int StartCount { get; private set; }
    public int StopCount { get; private set; }
    public int DisposeCount { get; private set; }
    public bool IsStarted { get; private set; }
    public bool IsDisposed { get; private set; }
    public Exception? StartException { get; set; }
    public Exception? StopException { get; set; }

    public void Start()
    {
        lock (_sync)
        {
            StartCount++;
            if (StartException is not null) throw StartException;
            IsStarted = true;
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopCount++;
            IsStarted = false;
            if (StopException is not null) throw StopException;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            DisposeCount++;
            IsStarted = false;
            IsDisposed = true;
        }
    }

    public bool IsRecordingNow
    {
        get
        {
            lock (_sync) return IsStarted && !IsDisposed;
        }
    }

    public int StartCountSnapshot
    {
        get
        {
            lock (_sync) return StartCount;
        }
    }

    public int StopCountSnapshot
    {
        get
        {
            lock (_sync) return StopCount;
        }
    }

    public int DisposeCountSnapshot
    {
        get
        {
            lock (_sync) return DisposeCount;
        }
    }

    public void Emit(short[] samples) => Emit(WaveAudioBuffer.ToBytes(samples));

    public void Emit(byte[] bytes) => DataAvailable?.Invoke(this, new AudioCaptureDataEventArgs(bytes, bytes.Length));

    public void EmitInFrames(short[] samples, int frameMs = 20)
    {
        foreach (var frame in Pcm.Frames(samples, frameMs)) Emit(frame);
    }

    public void RaiseError(Exception exception) => Error?.Invoke(this, new AudioCaptureErrorEventArgs(exception));
}

internal sealed class FakeAudioCaptureFactory : IAudioCaptureFactory
{
    private readonly object _sync = new();
    private readonly List<FakeAudioCapture> _created = new();

    public Func<AudioCaptureFormat, Exception?>? CreateException { get; set; }

    /// <summary>Optional hook invoked right after a capture is created (before the service starts it).</summary>
    public Action<FakeAudioCapture>? AfterCreate { get; set; }

    public int CreateCount
    {
        get
        {
            lock (_sync) return _created.Count;
        }
    }

    public IReadOnlyList<FakeAudioCapture> Created
    {
        get
        {
            lock (_sync) return _created.ToArray();
        }
    }

    public FakeAudioCapture Last
    {
        get
        {
            lock (_sync) return _created[^1];
        }
    }

    public int ActiveCaptureCount
    {
        get
        {
            lock (_sync) return _created.Count(c => c.IsRecordingNow);
        }
    }

    public IAudioCapture Create(AudioCaptureFormat format)
    {
        var failure = CreateException?.Invoke(format);
        if (failure is not null) throw failure;
        var capture = new FakeAudioCapture(format);
        lock (_sync) _created.Add(capture);
        AfterCreate?.Invoke(capture);
        return capture;
    }
}

/// <summary>Unique directory under the process temp folder; removed (best effort) on Dispose. Not used for recordings.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ironmanenv-audio-tests", Guid.NewGuid().ToString("N"));
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
        catch (Exception)
        {
            // Best effort test cleanup.
        }
    }
}

/// <summary>Synchronous IProgress collector (Progress&lt;T&gt; would post asynchronously to the thread pool).</summary>
internal sealed class RecordingProgress : IProgress<double>
{
    private readonly object _lock = new();
    private readonly List<double> _values = new();

    public Action<double>? OnReport { get; set; }

    public void Report(double value)
    {
        lock (_lock) _values.Add(value);
        OnReport?.Invoke(value);
    }

    public IReadOnlyList<double> Values
    {
        get
        {
            lock (_lock) return _values.ToArray();
        }
    }
}
