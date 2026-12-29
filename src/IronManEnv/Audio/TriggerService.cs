using IronManEnv.Core;

namespace IronManEnv.Audio;

/// <summary>Optional capture tuning for <see cref="TriggerService"/>. Production uses the defaults.</summary>
public sealed class TriggerServiceOptions
{
    /// <summary>Capture sample rate. Whisper expects 16 kHz, which is the default.</summary>
    public int SampleRate { get; init; } = 16000;

    /// <summary>Size of one NAudio capture buffer in milliseconds.</summary>
    public int BufferMilliseconds { get; init; } = 50;

    /// <summary>Audio kept from before the detected speech onset so the first syllable is not lost.</summary>
    public int PreRollMs { get; init; } = 200;
}

/// <summary>
/// Shortcut-armed, one-shot voice/clap trigger.
///
/// The microphone is opened only inside <see cref="ArmAsync"/> and is closed as soon as the session ends (clap sequence
/// finalized, speech utterance ended and closed before recognition, timeout, cancellation, error or disposal). While
/// idle no capture object exists. <see cref="ArmAsync"/> starts capture and returns promptly; outcomes arrive through
/// events raised on background threads (callers marshal them to their UI).
///
/// Flow per armed session: PCM frames are fed to a <see cref="ClapDetector"/> and a <see cref="SpeechActivityDetector"/>.
/// A finalized clap sequence stops capture and is matched with <see cref="ICommandMatcher.MatchClapCount"/>; speech
/// audio is accumulated in memory only, built into an in-memory WAV image, transcribed after the microphone is closed
/// and matched with <see cref="ICommandMatcher.MatchSpeech"/>. Clap sound is never passed on to the VAD as speech.
/// All terminal paths (match, no match, timeout, cancel, capture/recognizer error) emit <see cref="ListenerState.Idle"/>.
/// </summary>
public sealed class TriggerService : ITriggerService
{
    private const int RecognizerDisposeWaitMs = 3000;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _armGate = new(1, 1);
    private readonly ISpeechRecognizer _recognizer;
    private readonly ICommandMatcher _matcher;
    private readonly IAudioCaptureFactory _captureFactory;
    private readonly TriggerServiceOptions _options;
    private readonly HashSet<Task> _pendingTasks = new();

    private AppSettings _settings;
    private Session? _session;
    private ListenerState _state = ListenerState.Idle;
    private bool _disposed;
    private long _sessionCounter;

    /// <summary>Usable directly by the application: default NAudio capture, 16 kHz mono, 50 ms buffers.</summary>
    public TriggerService(AppSettings settings, ISpeechRecognizer speechRecognizer, ICommandMatcher matcher)
        : this(settings, speechRecognizer, matcher, null, null)
    {
    }

    /// <summary>Test seam: injects a fake audio capture factory and/or capture options.</summary>
    public TriggerService(AppSettings settings, ISpeechRecognizer speechRecognizer, ICommandMatcher matcher,
        IAudioCaptureFactory? captureFactory, TriggerServiceOptions? options)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(speechRecognizer);
        ArgumentNullException.ThrowIfNull(matcher);

        _settings = Snapshot(settings);
        _recognizer = speechRecognizer;
        _matcher = matcher;
        _captureFactory = captureFactory ?? new WaveInAudioCaptureFactory();
        _options = options ?? new TriggerServiceOptions();

        if (_options.SampleRate is < 8000 or > 96000)
            throw new ArgumentOutOfRangeException(nameof(options), "SampleRate must be between 8000 and 96000 Hz.");
        if (_options.BufferMilliseconds is < 10 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(options), "BufferMilliseconds must be between 10 and 1000.");
        if (_options.PreRollMs is < 0 or > 2000)
            throw new ArgumentOutOfRangeException(nameof(options), "PreRollMs must be between 0 and 2000.");
    }

    public event EventHandler<TriggerStateChangedEventArgs>? StateChanged;
    public event EventHandler<TriggerDetectedEventArgs>? TriggerDetected;
    public event EventHandler<AppNotificationEventArgs>? Notification;

    /// <summary>True while an armed session is listening or recognizing (i.e. not Idle).</summary>
    public bool IsListening
    {
        get
        {
            lock (_gate) return _state != ListenerState.Idle;
        }
    }

    /// <summary>Current listener state (extra convenience for hosts that want to render it).</summary>
    public ListenerState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    /// <summary>
    /// Arms one listening session using the current settings snapshot. An existing session is cancelled first, so a
    /// repeated call never leaves two captures running. Returns once capture has started; it does not wait for a
    /// command. Cancelling <paramref name="ct"/> cancels the session (same as <see cref="Cancel"/>).
    /// </summary>
    public async Task ArmAsync(CancellationToken ct = default)
    {
        lock (_gate) ObjectDisposedException.ThrowIf(_disposed, this);
        if (ct.IsCancellationRequested) return;

        try
        {
            await _armGate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            Session? existing;
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                existing = _session;
            }

            if (existing is not null) CancelSession(existing, "Listening restarted.");
            if (ct.IsCancellationRequested) return;

            lock (_gate) ObjectDisposedException.ThrowIf(_disposed, this);
            StartSession(ct);
        }
        finally
        {
            _armGate.Release();
        }
    }

    /// <summary>Cancels the current session, closing the microphone and returning to Idle. Safe to call while idle or repeatedly.</summary>
    public void Cancel()
    {
        Session? session;
        lock (_gate) session = _session;
        if (session is not null) CancelSession(session, "Listening cancelled.");
    }

    /// <summary>
    /// Replaces the settings snapshot used by the next <see cref="ArmAsync"/>. If a session is active it is cancelled,
    /// because its detectors were built from the previous snapshot.
    /// </summary>
    public void UpdateConfiguration(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var snapshot = Snapshot(settings);

        Session? session;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _settings = snapshot;
            session = _session;
        }

        if (session is not null) CancelSession(session, "Listening cancelled because the settings changed.");
    }

    /// <summary>
    /// Cancels any active session (closing the microphone), waits briefly for background outcome work to finish, and
    /// makes future <see cref="ArmAsync"/> calls throw <see cref="ObjectDisposedException"/>. Idempotent.
    /// The injected recognizer and matcher are owned by the caller and are not disposed here.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Session? session;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            session = _session;
        }
        if (session is not null) CancelSession(session, "Listening cancelled.");

        // Let an ArmAsync that is already in flight observe _disposed and exit, then cancel anything it started.
        await _armGate.WaitAsync().ConfigureAwait(false);
        try
        {
            Session? leftover;
            lock (_gate) leftover = _session;
            if (leftover is not null) CancelSession(leftover, "Listening cancelled.");

            Task[] pending;
            lock (_gate) pending = _pendingTasks.ToArray();
            if (pending.Length > 0)
            {
                var all = Task.WhenAll(pending);
                await Task.WhenAny(all, Task.Delay(RecognizerDisposeWaitMs)).ConfigureAwait(false);
            }
        }
        finally
        {
            _armGate.Release();
        }
    }

    // ---------------------------------------------------------------- session lifecycle

    private void StartSession(CancellationToken externalCt)
    {
        Session session;
        try
        {
            session = BuildSession();
        }
        catch (Exception ex)
        {
            AnnounceState(ListenerState.Idle, "Listening could not start.");
            AnnounceNotification($"Could not initialize listening: {ex.Message}", true);
            return;
        }

        var capture = session.Capture;
        capture.DataAvailable += (_, e) => OnDataAvailable(session, e);
        capture.Error += (_, e) => OnCaptureError(session, e);

        var assigned = false;
        lock (_gate)
        {
            if (!_disposed)
            {
                _session = session;
                _state = ListenerState.Listening;
                assigned = true;
            }
        }
        if (!assigned)
        {
            session.Ended = true;
            ReleaseCapture(session);
            return;
        }

        AnnounceState(ListenerState.Listening, "Listening for a voice command or clap sequence…");

        try
        {
            capture.Start();
        }
        catch (Exception ex)
        {
            bool wasCurrent;
            lock (_gate)
            {
                wasCurrent = ReferenceEquals(_session, session);
                if (wasCurrent)
                {
                    _session = null;
                    _state = ListenerState.Idle;
                }
                session.Ended = true;
                session.Phase = ListenerState.Idle;
            }
            ReleaseCapture(session);
            if (wasCurrent)
            {
                AnnounceState(ListenerState.Idle, "Microphone unavailable.");
                AnnounceNotification($"Microphone unavailable: {ex.Message}", true);
            }
            return;
        }

        try
        {
            session.ExternalRegistration = externalCt.Register(() => OnExternalCancellation(session));

            bool alive;
            lock (_gate) alive = ReferenceEquals(_session, session) && !session.Ended;
            if (!alive)
            {
                session.ExternalRegistration.Unregister();
                return;
            }

            if (externalCt.IsCancellationRequested)
            {
                OnExternalCancellation(session);
                return;
            }

            lock (_gate) alive = ReferenceEquals(_session, session) && !session.Ended && session.Phase == ListenerState.Listening;
            if (alive) session.TimeoutTask = RunTimeoutAsync(session);
        }
        catch (Exception ex)
        {
            FailListening(session, "Listening failed", ex);
        }
    }

    private Session BuildSession()
    {
        AppSettings snapshot;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            snapshot = _settings;
        }

        var trigger = snapshot.Trigger ?? new TriggerSettings();
        var sampleRate = _options.SampleRate;

        var sensitivity = double.IsFinite(trigger.ClapSensitivity)
            ? Math.Clamp(trigger.ClapSensitivity, ClapDetectorOptions.MinSensitivity, ClapDetectorOptions.MaxSensitivity)
            : 0.6;
        var clap = new ClapDetector(new ClapDetectorOptions
        {
            SampleRate = sampleRate,
            Sensitivity = sensitivity,
            MinIntervalMs = Math.Clamp(trigger.ClapMinIntervalMs, 0, 60_000),
            FinalizeDelayMs = Math.Clamp(trigger.ClapFinalizeDelayMs, 1, 60_000),
            TargetCount = ResolveTargetClapCount(snapshot)
        });

        var speech = new SpeechActivityDetector(
            sampleRate,
            Math.Clamp(trigger.SpeechEndSilenceMs, 1, 60_000),
            Math.Clamp(trigger.SpeechMinDurationMs, 0, 60_000),
            _options.PreRollMs);

        var capture = _captureFactory.Create(new AudioCaptureFormat(sampleRate, 16, 1, _options.BufferMilliseconds))
                      ?? throw new InvalidOperationException("The audio capture factory returned no capture source.");

        var language = string.IsNullOrWhiteSpace(trigger.WhisperLanguage) ? "auto" : trigger.WhisperLanguage.Trim();
        var session = new Session(Interlocked.Increment(ref _sessionCounter), snapshot, capture, clap, speech,
            Math.Max(1, trigger.ArmedTimeoutMs), language);
        return session;
    }

    /// <summary>Largest clap count assigned to any environment (1..20); 20 when none is configured.</summary>
    private static int ResolveTargetClapCount(AppSettings settings)
    {
        var max = 0;
        if (settings.Environments is not null)
        {
            foreach (var environment in settings.Environments)
            {
                if (environment?.ClapCount is int count && count > max) max = count;
            }
        }
        if (max == 0) return ClapDetectorOptions.MaxTargetCount;
        return Math.Clamp(max, ClapDetectorOptions.MinTargetCount, ClapDetectorOptions.MaxTargetCount);
    }

    private async Task RunTimeoutAsync(Session session)
    {
        try
        {
            await Task.Delay(session.ArmedTimeoutMs, session.TimeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        OnListeningTimeout(session);
    }

    private void OnListeningTimeout(Session session)
    {
        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_session, session) || session.Ended || session.Phase != ListenerState.Listening) return;
            _session = null;
            _state = ListenerState.Idle;
            session.Ended = true;
            session.Phase = ListenerState.Idle;
        }

        session.ExternalRegistration.Unregister();
        CancelQuietly(session.SessionCts);
        ReleaseCapture(session);
        AnnounceState(ListenerState.Idle, "Listening timed out.");
        AnnounceNotification("Listening timed out — no speech or claps were detected.", false);
    }

    private void OnExternalCancellation(Session session) => CancelSession(session, "Listening cancelled.");

    /// <summary>Detaches the session (if it is still the current one), closes the capture and announces Idle.</summary>
    private void CancelSession(Session session, string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session)) return;
            _session = null;
            _state = ListenerState.Idle;
            session.Ended = true;
            session.Phase = ListenerState.Idle;
        }

        session.ExternalRegistration.Unregister();
        CancelQuietly(session.TimeoutCts);
        CancelQuietly(session.SessionCts);
        ReleaseCapture(session);
        AnnounceState(ListenerState.Idle, message);
    }

    /// <summary>Error path while listening: detach, close capture, report the error, return to Idle. No-op if the session already ended.</summary>
    private void FailListening(Session session, string message, Exception exception)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session) || session.Ended) return;
            _session = null;
            _state = ListenerState.Idle;
            session.Ended = true;
            session.Phase = ListenerState.Idle;
        }

        session.ExternalRegistration.Unregister();
        CancelQuietly(session.TimeoutCts);
        CancelQuietly(session.SessionCts);
        ReleaseCapture(session);
        AnnounceState(ListenerState.Idle, "Listening stopped because of an error.");
        AnnounceNotification($"{message}: {exception.Message}", true);
    }

    private void OnCaptureError(Session session, AudioCaptureErrorEventArgs e)
    {
        // Once an utterance has ended the capture is already being released on purpose; a late "recording stopped"
        // error from the device teardown must not abort the recognition that is in flight.
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session) || session.Ended || session.Phase != ListenerState.Listening) return;
        }
        FailListening(session, "Microphone capture failed", e.Exception);
    }

    private void ReleaseCapture(Session session)
    {
        lock (_gate)
        {
            if (session.CaptureReleased) return;
            session.CaptureReleased = true;
        }

        try
        {
            session.Capture.Stop();
        }
        catch (Exception)
        {
            // Closing must be best effort; there is no listener left to inform reliably.
        }

        try
        {
            session.Capture.Dispose();
        }
        catch (Exception)
        {
            // Best effort teardown.
        }
    }

    // ---------------------------------------------------------------- audio callback

    private void OnDataAvailable(Session session, AudioCaptureDataEventArgs e)
    {
        var clapCompleted = false;
        var speechCompleted = false;
        var completedClaps = 0;
        byte[]? wav = null;

        try
        {
            lock (_gate)
            {
                if (_disposed || !ReferenceEquals(_session, session) || session.Ended || session.Phase != ListenerState.Listening) return;

                var buffer = e.Buffer;
                var length = Math.Min(e.BytesRecorded, buffer.Length);
                if (length < 2) return;
                length &= ~1; // 16-bit PCM: ignore a stray odd byte
                var bytes = new ReadOnlySpan<byte>(buffer, 0, length);

                var clapUpdate = session.Clap.ProcessFrame(bytes);
                if (clapUpdate.SequenceCompleted)
                {
                    completedClaps = clapUpdate.CompletedClapCount;
                    session.Ended = true;
                    session.Phase = ListenerState.Idle;
                    _session = null;
                    _state = ListenerState.Idle;
                    clapCompleted = true;
                }
                else if (clapUpdate.ClapsDetected > 0)
                {
                    // Clap sound is never a voice command: drop anything the VAD has buffered and skip this frame.
                    session.Speech.Reset();
                }
                else
                {
                    var speechUpdate = session.Speech.Process(bytes);
                    if (speechUpdate.SpeechEnded && speechUpdate.UtteranceAccepted && speechUpdate.CapturedAudio is { Length: > 0 } utterance)
                    {
                        wav = WaveAudioBuffer.CreateWhisperWav(utterance);
                        session.Phase = ListenerState.Recognizing;
                        _state = ListenerState.Recognizing;
                        speechCompleted = true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            FailListening(session, "Audio processing failed", ex);
            return;
        }

        if (clapCompleted)
        {
            session.ExternalRegistration.Unregister();
            CancelQuietly(session.TimeoutCts);
            var count = completedClaps;
            // Never stop the NAudio capture from its own callback thread: hand the terminal work to the thread pool.
            TrackBackground(Task.Run(() => CompleteClap(session, count)), session);
        }
        else if (speechCompleted)
        {
            CancelQuietly(session.TimeoutCts);
            var audio = wav!;
            TrackBackground(Task.Run(() => RunRecognitionAsync(session, audio)), session);
        }
    }

    private void TrackBackground(Task task, Session session)
    {
        lock (_gate)
        {
            _pendingTasks.Add(task);
            session.BackgroundTask = task;
        }

        _ = task.ContinueWith(static (completed, state) =>
        {
            var service = (TriggerService)state!;
            lock (service._gate) service._pendingTasks.Remove(completed);
        }, this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // ---------------------------------------------------------------- outcomes

    private void CompleteClap(Session session, int count)
    {
        try
        {
            ReleaseCapture(session);

            TriggerMatch? match;
            try
            {
                match = _matcher.MatchClapCount(count, session.Settings);
            }
            catch (Exception ex)
            {
                AnnounceState(ListenerState.Idle, "Clap command failed.");
                AnnounceNotification($"Could not resolve the clap command: {ex.Message}", true);
                return;
            }

            if (match is not null)
            {
                AnnounceState(ListenerState.Idle, $"Clap command: {match.DisplayName}");
                AnnounceTrigger(match);
            }
            else
            {
                AnnounceState(ListenerState.Idle, "No matching clap command.");
                AnnounceNotification($"No command is assigned to {count} clap{(count == 1 ? "" : "s")}.", false);
            }
        }
        catch (Exception ex)
        {
            AnnounceState(ListenerState.Idle, "Clap command failed.");
            AnnounceNotification($"Clap handling failed: {ex.Message}", true);
        }
    }

    private async Task RunRecognitionAsync(Session session, byte[] wavBytes)
    {
        try
        {
            ReleaseCapture(session);

            lock (_gate)
            {
                if (_disposed || !ReferenceEquals(_session, session) || session.Ended) return;
            }

            AnnounceState(ListenerState.Recognizing, "Recognizing speech…");

            // A StateChanged subscriber may have cancelled the session synchronously: do not start the recognizer then.
            lock (_gate)
            {
                if (_disposed || !ReferenceEquals(_session, session) || session.Ended) return;
            }

            if (!_recognizer.IsReady)
            {
                FinishRecognition(session, null, "", "The speech model isn't ready. Download the multilingual model in Settings before using voice commands.", isError: true);
                return;
            }

            string transcript;
            try
            {
                transcript = await _recognizer.TranscribeWavAsync(wavBytes, session.Language, session.SessionCts.Token).ConfigureAwait(false) ?? "";
            }
            catch (OperationCanceledException)
            {
                return; // Cancel() has already returned the service to Idle.
            }
            catch (Exception ex)
            {
                FinishRecognition(session, null, null, $"Speech recognition failed: {ex.Message}", isError: true);
                return;
            }

            // The recognizer may have ignored cancellation and returned late: a cancelled/replaced session must stay silent.
            lock (_gate)
            {
                if (_disposed || !ReferenceEquals(_session, session) || session.Ended) return;
            }

            var heard = transcript.Trim();
            TriggerMatch? match;
            try
            {
                match = _matcher.MatchSpeech(heard, session.Settings);
            }
            catch (Exception ex)
            {
                FinishRecognition(session, null, heard, $"Could not match the recognized speech: {ex.Message}", isError: true);
                return;
            }

            FinishRecognition(session, match, heard, null);
        }
        catch (Exception ex)
        {
            FinishRecognition(session, null, null, $"Speech recognition failed: {ex.Message}", isError: true);
        }
    }

    private void FinishRecognition(Session session, TriggerMatch? match, string? transcript, string? errorMessage, bool isError = false)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, session) || session.Ended) return;
            _session = null;
            _state = ListenerState.Idle;
            session.Ended = true;
            session.Phase = ListenerState.Idle;
        }

        session.ExternalRegistration.Unregister();

        if (errorMessage is not null)
        {
            AnnounceState(ListenerState.Idle, "Speech recognition failed.");
            AnnounceNotification(errorMessage, isError);
            return;
        }

        if (match is not null)
        {
            AnnounceState(ListenerState.Idle, $"Voice command: {match.DisplayName}");
            AnnounceTrigger(match);
            return;
        }

        var heard = transcript ?? "";
        AnnounceState(ListenerState.Idle, "No matching voice command.");
        if (heard.Length == 0)
            AnnounceNotification("Speech was detected but nothing recognizable was heard. Please try again.", false);
        else
            AnnounceNotification($"Heard \"{Shorten(heard, 120)}\", but it doesn't match any configured command.", false);
    }

    // ---------------------------------------------------------------- helpers

    private static AppSettings Snapshot(AppSettings settings)
    {
        try
        {
            return settings.DeepClone();
        }
        catch (Exception ex)
        {
            throw new ArgumentException("Settings could not be copied.", nameof(settings), ex);
        }
    }

    private static string Shorten(string text, int maxLength)
    {
        var collapsed = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return collapsed.Length <= maxLength ? collapsed : collapsed[..(maxLength - 1)] + "…";
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException)
        {
            // A registration callback failed; cancellation itself still happened.
        }
    }

    private void AnnounceState(ListenerState state, string message) =>
        InvokeSafely(StateChanged, new TriggerStateChangedEventArgs(state, message));

    private void AnnounceTrigger(TriggerMatch match) =>
        InvokeSafely(TriggerDetected, new TriggerDetectedEventArgs(match));

    private void AnnounceNotification(string message, bool isError) =>
        InvokeSafely(Notification, new AppNotificationEventArgs(message, isError));

    /// <summary>Invokes each subscriber separately so one faulty UI handler cannot break the audio pipeline or other handlers.</summary>
    private void InvokeSafely<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null) return;
        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler<T>)subscriber).Invoke(this, args);
            }
            catch (Exception)
            {
                // A subscriber exception must not take down capture or the armed session.
            }
        }
    }

    private sealed class Session
    {
        public Session(long id, AppSettings settings, IAudioCapture capture, ClapDetector clap,
            SpeechActivityDetector speech, int armedTimeoutMs, string language)
        {
            Id = id;
            Settings = settings;
            Capture = capture;
            Clap = clap;
            Speech = speech;
            ArmedTimeoutMs = armedTimeoutMs;
            Language = language;
        }

        public long Id { get; }
        public AppSettings Settings { get; }
        public IAudioCapture Capture { get; }
        public ClapDetector Clap { get; }
        public SpeechActivityDetector Speech { get; }
        public int ArmedTimeoutMs { get; }
        public string Language { get; }

        public ListenerState Phase = ListenerState.Listening;
        public bool Ended;
        public bool CaptureReleased;
        public CancellationTokenSource TimeoutCts { get; } = new();
        public CancellationTokenSource SessionCts { get; } = new();
        public CancellationTokenRegistration ExternalRegistration;
        public Task TimeoutTask = Task.CompletedTask;
        public Task? BackgroundTask;
    }
}
