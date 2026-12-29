using System.Text;
using IronManEnv.Audio;
using IronManEnv.Core;
using NAudio.Wave;
using Xunit;

namespace IronManEnv.Tests.Audio;

/// <summary>
/// End-to-end state/finalization tests for <see cref="TriggerService"/> using a fake audio capture factory and a fake
/// speech recognizer. No real microphone, no Whisper model and no audio file is ever touched.
/// </summary>
public class TriggerServiceTests
{
    // ---------------------------------------------------------------- helpers

    private static AppSettings CreateSettings(int[]? clapCounts = null, string[]? phrases = null, Action<TriggerSettings>? configure = null)
    {
        var settings = new AppSettings
        {
            Trigger = new TriggerSettings
            {
                ArmedTimeoutMs = 8000,
                ClapFinalizeDelayMs = 650,
                ClapMinIntervalMs = 170,
                ClapSensitivity = 0.6,
                SpeechEndSilenceMs = 400,
                SpeechMinDurationMs = 180,
                WhisperLanguage = "auto",
                WhisperModelPath = ""
            }
        };

        foreach (var count in clapCounts ?? new[] { 2 })
        {
            settings.Environments.Add(new EnvironmentProfile
            {
                Id = "env-" + count,
                Name = "Claps " + count,
                ClapCount = count
            });
        }

        var voice = phrases ?? new[] { "open notepad" };
        for (var i = 0; i < voice.Length; i++)
        {
            settings.QuickTargets.Add(new QuickTarget
            {
                Id = "quick-" + i,
                Name = "Quick " + i,
                VoicePhrases = new List<string> { voice[i] },
                TargetPath = @"C:\Windows\System32\notepad.exe"
            });
        }

        configure?.Invoke(settings.Trigger);
        return settings;
    }

    /// <summary>Lead-in silence, <paramref name="count"/> claps 300 ms apart, and enough trailing silence to finalize.</summary>
    private static short[] Claps(int count, int spacingMs = 300, int leadInMs = 300, int tailMs = 1000)
    {
        var parts = new List<short[]> { Pcm.Silence(leadInMs) };
        for (var i = 0; i < count; i++)
        {
            parts.Add(Pcm.Clap(0.9, 12.0, seed: 7 + i, lengthMs: 80));
            parts.Add(Pcm.Silence(spacingMs - 80));
        }
        parts.Add(Pcm.Silence(tailMs));
        return Pcm.Concat(parts.ToArray());
    }

    private static short[] Utterance(int voicedMs = 500, int leadInMs = 300, int tailMs = 600) =>
        Pcm.Concat(Pcm.Silence(leadInMs), Pcm.VoicedTone(voicedMs, -18.0), Pcm.Silence(tailMs));

    private sealed class TestRig : IAsyncDisposable
    {
        public TestRig(AppSettings settings)
        {
            Factory = new FakeAudioCaptureFactory();
            Recognizer = new FakeSpeechRecognizer();
            Matcher = new RecordingMatcher();
            Service = new TriggerService(settings, Recognizer, Matcher, Factory, new TriggerServiceOptions());
            Events = new TriggerEvents(Service);
        }

        public FakeAudioCaptureFactory Factory { get; }
        public FakeSpeechRecognizer Recognizer { get; }
        public RecordingMatcher Matcher { get; }
        public TriggerService Service { get; }
        public TriggerEvents Events { get; }
        public FakeAudioCapture Capture => Factory.Last;

        public async ValueTask DisposeAsync()
        {
            await Service.DisposeAsync();
            await Recognizer.DisposeAsync();
        }
    }

    private static Task WaitForAsync(Func<bool> condition, string what, int timeoutMs = 5000) =>
        TriggerEvents.WaitForAsync(condition, what, timeoutMs);

    // ---------------------------------------------------------------- idle / arming / cancelling

    [Fact]
    public async Task IdleService_HasNoCapture_AndCancelIsANoOp()
    {
        await using var rig = new TestRig(CreateSettings());

        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Service.State);
        Assert.Equal(0, rig.Factory.CreateCount);

        rig.Service.Cancel();
        rig.Service.Cancel();

        Assert.Equal(0, rig.Factory.CreateCount);
        Assert.Empty(rig.Events.States);
        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Events.Notifications);
    }

    [Fact]
    public async Task ArmAsync_StartsTheCaptureWithTheExpectedFormat_AndReturnsWhileListening()
    {
        await using var rig = new TestRig(CreateSettings());

        await rig.Service.ArmAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(rig.Service.IsListening);
        Assert.Equal(ListenerState.Listening, rig.Service.State);
        Assert.Equal(1, rig.Factory.CreateCount);
        var capture = rig.Capture;
        Assert.Equal(1, capture.StartCountSnapshot);
        Assert.True(capture.IsRecordingNow);
        Assert.Equal(new AudioCaptureFormat(16000, 16, 1, 50), capture.Format);
        Assert.Equal(1, rig.Factory.ActiveCaptureCount);

        var state = Assert.Single(rig.Events.States);
        Assert.Equal(ListenerState.Listening, state.State);
        Assert.False(string.IsNullOrWhiteSpace(state.Message));
    }

    [Fact]
    public async Task Cancel_ClosesTheMicrophone_ReturnsToIdle_IsRepeatable_AndCanBeRearmed()
    {
        await using var rig = new TestRig(CreateSettings());
        await rig.Service.ArmAsync();
        var first = rig.Capture;

        rig.Service.Cancel();

        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Service.State);
        Assert.False(first.IsRecordingNow);
        Assert.Equal(1, first.StopCountSnapshot);
        Assert.Equal(1, first.DisposeCountSnapshot);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);

        rig.Service.Cancel(); // repeatable
        rig.Service.Cancel();
        Assert.Equal(1, first.StopCountSnapshot);

        // Late audio from the dead capture is ignored.
        first.EmitInFrames(Claps(1), 20);
        await Task.Delay(60);
        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Matcher.ClapCalls);
        Assert.False(rig.Service.IsListening);

        await rig.Service.ArmAsync();
        Assert.Equal(2, rig.Factory.CreateCount);
        Assert.True(rig.Capture.IsRecordingNow);
        Assert.Equal(1, rig.Factory.ActiveCaptureCount);
        Assert.Equal(ListenerState.Listening, rig.Events.States[^1].State);
    }

    [Fact]
    public async Task RepeatedArmAsync_CancelsTheOldCapture_AndLeavesOnlyOneActive()
    {
        await using var rig = new TestRig(CreateSettings());
        await rig.Service.ArmAsync();
        var first = rig.Capture;

        await rig.Service.ArmAsync();

        var second = rig.Capture;
        Assert.NotSame(first, second);
        Assert.Equal(2, rig.Factory.CreateCount);
        Assert.False(first.IsRecordingNow);
        Assert.True(second.IsRecordingNow);
        Assert.Equal(1, rig.Factory.ActiveCaptureCount);
        Assert.True(rig.Service.IsListening);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle, ListenerState.Listening },
            rig.Events.States.Select(s => s.State));

        // The old capture can no longer influence the new session.
        first.EmitInFrames(Claps(2), 20);
        await Task.Delay(60);
        Assert.Empty(rig.Events.Triggers);
        Assert.True(rig.Service.IsListening);
        Assert.True(second.IsRecordingNow);
    }

    [Fact]
    public async Task UpdateConfiguration_CancelsTheActiveSession_AndTheNextArmUsesTheNewSnapshot()
    {
        await using var rig = new TestRig(CreateSettings(clapCounts: new[] { 2 }));
        await rig.Service.ArmAsync();
        var firstCapture = rig.Capture;

        var updated = CreateSettings(clapCounts: new[] { 3 });
        rig.Service.UpdateConfiguration(updated);

        Assert.False(rig.Service.IsListening);
        Assert.False(firstCapture.IsRecordingNow);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);

        // Mutating the caller's object after UpdateConfiguration must not leak into the applied snapshot.
        updated.Trigger.WhisperLanguage = "fr";
        updated.Environments.Clear();
        updated.Environments.Add(new EnvironmentProfile { Id = "env-9", Name = "Claps 9", ClapCount = 9 });

        await rig.Service.ArmAsync();
        var secondCapture = rig.Capture;
        Assert.Equal(2, rig.Factory.CreateCount);
        Assert.Equal(1, rig.Factory.ActiveCaptureCount);
        Assert.True(secondCapture.IsRecordingNow);

        secondCapture.EmitInFrames(Claps(3), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the 3-clap command from the updated snapshot");

        var match = rig.Events.Triggers[0].Match;
        Assert.Equal(TriggerKind.Claps, match.Kind);
        Assert.Equal("env-3", match.TargetId);
        Assert.Equal(3, match.ClapCount);
        Assert.Equal(new[] { 3 }, rig.Matcher.ClapCalls);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
        Assert.False(rig.Service.IsListening);
    }

    [Fact]
    public async Task ArmAsync_UsesAnIsolatedSnapshotOfTheSettings()
    {
        var settings = CreateSettings();
        await using var rig = new TestRig(settings);
        await rig.Service.ArmAsync();

        // Mutate the caller's settings object after arming: the armed session must keep its own snapshot.
        settings.Trigger.WhisperLanguage = "de";
        settings.Environments.Clear();
        settings.QuickTargets[0].VoicePhrases.Clear();
        settings.QuickTargets.Clear();

        rig.Capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the command from the armed snapshot");

        Assert.Equal("auto", rig.Recognizer.LastCallInfo().Language);
        Assert.Equal("quick-0", rig.Events.Triggers[0].Match.TargetId);
    }

    // ---------------------------------------------------------------- clap triggers

    [Fact]
    public async Task ClapSequence_TriggersOnTheQuietGap_ClosesTheMic_AndNeverCallsSpeechRecognition()
    {
        await using var rig = new TestRig(CreateSettings(clapCounts: new[] { 2, 3 }));
        await rig.Service.ArmAsync();
        var capture = rig.Capture;
        var clap = Pcm.Clap(0.9, 12.0, seed: 7, lengthMs: 80);

        // First clap is counted but does not fire: no completed sequence and no events yet.
        capture.EmitInFrames(Pcm.Concat(Pcm.Silence(300), clap, Pcm.Silence(200)), 20);
        await Task.Delay(80);
        Assert.True(rig.Service.IsListening);
        Assert.Empty(rig.Matcher.ClapCalls);
        Assert.Empty(rig.Events.Triggers);
        Assert.Single(rig.Events.States); // only the Listening announcement so far

        // Second clap 300 ms after the first onset, then the quiet gap finalizes the sequence.
        capture.EmitInFrames(Pcm.Concat(Pcm.Silence(20), clap, Pcm.Silence(1000)), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the two-clap trigger");

        var match = rig.Events.Triggers[0].Match;
        Assert.Equal(TriggerKind.Claps, match.Kind);
        Assert.Equal(CommandTargetKind.Environment, match.TargetKind);
        Assert.Equal("env-2", match.TargetId);
        Assert.Equal("Claps 2", match.DisplayName);
        Assert.Equal("2 claps", match.MatchedPhrase);
        Assert.Equal(2, match.ClapCount);
        Assert.Null(match.Transcript);

        Assert.Equal(new[] { 2 }, rig.Matcher.ClapCalls);
        Assert.Empty(rig.Matcher.SpeechCalls);
        Assert.Equal(0, rig.Recognizer.CallCount);
        Assert.Empty(rig.Events.Notifications);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(1, capture.StopCountSnapshot);
        Assert.Equal(1, capture.DisposeCountSnapshot);
    }

    [Fact]
    public async Task UnmatchedClapCount_NotifiesWithoutError_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings(clapCounts: new[] { 3 }));
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Claps(1), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the unmatched-clap notification");

        var notification = rig.Events.Notifications[0];
        Assert.False(notification.IsError);
        Assert.Contains("1 clap", notification.Message);
        Assert.Empty(rig.Events.Triggers);
        Assert.Equal(new[] { 1 }, rig.Matcher.ClapCalls);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(0, rig.Recognizer.CallCount);
    }

    [Fact]
    public async Task ClapMatcherException_NotifiesError_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings(clapCounts: new[] { 2 }));
        rig.Matcher.ClapException = new InvalidOperationException("clap matcher boom");
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Claps(2), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the clap matcher error notification");

        var notification = rig.Events.Notifications[0];
        Assert.True(notification.IsError);
        Assert.Contains("clap matcher boom", notification.Message);
        Assert.Empty(rig.Events.Triggers);
        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
        Assert.False(capture.IsRecordingNow);
    }

    // ---------------------------------------------------------------- voice triggers

    [Fact]
    public async Task VoiceUtterance_IsSentAsOneInMemoryWav_AndMatchesTheRecognizedPhrase()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Recognizer.Transcript = "Open notepad";
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the voice trigger");

        var match = rig.Events.Triggers[0].Match;
        Assert.Equal(TriggerKind.Voice, match.Kind);
        Assert.Equal(CommandTargetKind.QuickTarget, match.TargetKind);
        Assert.Equal("quick-0", match.TargetId);
        Assert.Equal("open notepad", match.MatchedPhrase);
        Assert.Equal("Open notepad", match.Transcript);
        Assert.Null(match.ClapCount);

        Assert.Equal(1, rig.Recognizer.CallCount);
        Assert.Equal(new[] { "Open notepad" }, rig.Matcher.SpeechCalls);
        Assert.Empty(rig.Matcher.ClapCalls);
        Assert.Equal("auto", rig.Recognizer.LastCallInfo().Language);
        Assert.Empty(rig.Events.Notifications);

        // The recognizer received a 16 kHz mono 16-bit WAV image held only in memory.
        var wav = rig.Recognizer.LastWavSnapshot();
        Assert.NotNull(wav);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav!, 0, 4));
        using (var reader = new WaveFileReader(new MemoryStream(wav!, writable: false)))
        {
            Assert.Equal(16000, reader.WaveFormat.SampleRate);
            Assert.Equal(1, reader.WaveFormat.Channels);
            Assert.Equal(16, reader.WaveFormat.BitsPerSample);
            // 200 ms pre-roll + ~485 ms of voiced audio + 400 ms trailing silence.
            var samples = reader.SampleCount;
            Assert.InRange(samples, Pcm.Count(1040), Pcm.Count(1120));
        }

        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Recognizing, ListenerState.Idle },
            rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(1, capture.DisposeCountSnapshot);
    }

    [Theory]
    [InlineData("do something else", "do something else")]
    [InlineData("", "nothing recognizable")]
    [InlineData("   ", "nothing recognizable")]
    public async Task UnmatchedTranscript_NotifiesWithoutError_AndReturnsToIdle(string transcript, string expectedFragment)
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Recognizer.Transcript = transcript;
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the unmatched-speech notification");

        var notification = rig.Events.Notifications[0];
        Assert.False(notification.IsError);
        Assert.Contains(expectedFragment, notification.Message);
        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Matcher.ClapCalls);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Recognizing, ListenerState.Idle },
            rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
    }

    [Fact]
    public async Task RecognizerException_NotifiesError_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Recognizer.Handler = (_, _, _) => Task.FromException<string>(new InvalidOperationException("boom"));
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the recognizer error notification");

        var notification = rig.Events.Notifications[0];
        Assert.True(notification.IsError);
        Assert.Contains("boom", notification.Message);
        Assert.Empty(rig.Events.Triggers);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Recognizing, ListenerState.Idle },
            rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
    }

    [Fact]
    public async Task RecognizerNotReady_NotifiesError_WithoutCallingTranscribe()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Recognizer.IsReady = false;
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the model-not-ready notification");

        var notification = rig.Events.Notifications[0];
        Assert.True(notification.IsError);
        Assert.Contains("model", notification.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, rig.Recognizer.CallCount);
        Assert.Empty(rig.Events.Triggers);
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
    }

    [Fact]
    public async Task SpeechMatcherException_NotifiesError_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Matcher.SpeechException = new InvalidOperationException("speech matcher boom");
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.EmitInFrames(Utterance(), 20);
        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the speech matcher error notification");

        var notification = rig.Events.Notifications[0];
        Assert.True(notification.IsError);
        Assert.Contains("speech matcher boom", notification.Message);
        Assert.Empty(rig.Events.Triggers);
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
    }

    // ---------------------------------------------------------------- timeout and cancellation

    [Fact]
    public async Task ArmedTimeout_ClosesTheMic_Notifies_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings(configure: t => t.ArmedTimeoutMs = 400));

        await rig.Service.ArmAsync();
        Assert.True(rig.Service.IsListening); // ArmAsync returned promptly, the session is still active
        var capture = rig.Capture;

        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the armed-timeout notification", timeoutMs: 5000);

        var notification = rig.Events.Notifications[0];
        Assert.False(notification.IsError);
        Assert.Contains("timed out", notification.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.False(capture.IsRecordingNow);
        Assert.False(rig.Service.IsListening);
        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Matcher.ClapCalls);
        Assert.Empty(rig.Matcher.SpeechCalls);

        // The service is reusable after a timeout.
        await rig.Service.ArmAsync();
        Assert.True(rig.Service.IsListening);
        Assert.Equal(2, rig.Factory.CreateCount);
        rig.Service.Cancel();
    }

    [Fact]
    public async Task ArmedTimeout_IsCancelledOnceRecognitionHasStarted()
    {
        var settings = CreateSettings(configure: t =>
        {
            t.ArmedTimeoutMs = 500;
            t.SpeechEndSilenceMs = 100;
            t.SpeechMinDurationMs = 100;
        });
        await using var rig = new TestRig(settings);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Recognizer.Handler = async (_, _, ct) =>
        {
            started.TrySetResult();
            return await release.Task.WaitAsync(ct);
        };

        await rig.Service.ArmAsync();
        rig.Capture.EmitInFrames(Pcm.Concat(Pcm.Silence(150), Pcm.VoicedTone(300, -18.0), Pcm.Silence(200)), 20);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Task.Delay(900); // well past the 500 ms armed timeout

        Assert.True(rig.Service.IsListening);
        Assert.Equal(ListenerState.Recognizing, rig.Service.State);
        Assert.Empty(rig.Events.Notifications);
        Assert.DoesNotContain(rig.Events.States, s => s.State == ListenerState.Idle);

        release.SetResult("open notepad");
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the trigger after slow recognition");
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
        Assert.False(rig.Service.IsListening);
    }

    [Fact]
    public async Task CancelDuringRecognition_ReturnsToIdle_AndIgnoresALateTranscript()
    {
        await using var rig = new TestRig(CreateSettings());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Recognizer.Handler = async (_, _, _) =>
        {
            started.TrySetResult();
            return await release.Task; // deliberately ignores cancellation: models a recognizer that returns late
        };

        await rig.Service.ArmAsync();
        var capture = rig.Capture;
        capture.EmitInFrames(Utterance(), 20);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ListenerState.Recognizing, rig.Service.State);

        rig.Service.Cancel();

        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Service.State);
        Assert.False(capture.IsRecordingNow);
        Assert.True(rig.Recognizer.LastCallInfo().Token.IsCancellationRequested);

        release.SetResult("open notepad");
        await Task.Delay(100);

        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Events.Notifications);
        Assert.Empty(rig.Matcher.SpeechCalls);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Recognizing, ListenerState.Idle },
            rig.Events.States.Select(s => s.State));
        Assert.False(rig.Service.IsListening);
    }

    [Fact]
    public async Task CancellingFromTheRecognizingStateEvent_PreventsTheRecognizerCall()
    {
        await using var rig = new TestRig(CreateSettings());
        var recognizingSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Service.StateChanged += (_, e) =>
        {
            if (e.State != ListenerState.Recognizing) return;
            rig.Service.Cancel(); // re-entrant cancel from inside a state notification
            recognizingSeen.TrySetResult();
        };

        await rig.Service.ArmAsync();
        var capture = rig.Capture;
        capture.EmitInFrames(Utterance(), 20);
        await recognizingSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(80);

        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Service.State);
        Assert.Equal(0, rig.Recognizer.CallCount);
        Assert.Empty(rig.Events.Triggers);
        Assert.Empty(rig.Events.Notifications);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Recognizing, ListenerState.Idle },
            rig.Events.States.Select(s => s.State));
    }

    [Fact]
    public async Task ArmAsync_WithACancelledToken_DoesNothing_AndTokenCancellationEndsAnArmedSession()
    {
        await using var rig = new TestRig(CreateSettings());
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();

        await rig.Service.ArmAsync(alreadyCancelled.Token);

        Assert.False(rig.Service.IsListening);
        Assert.Equal(0, rig.Factory.CreateCount);
        Assert.Empty(rig.Events.States);

        using var cts = new CancellationTokenSource();
        await rig.Service.ArmAsync(cts.Token);
        Assert.True(rig.Service.IsListening);
        var capture = rig.Capture;

        cts.Cancel();
        await WaitForAsync(() => !rig.Service.IsListening, "cancellation through the ArmAsync token");

        Assert.False(capture.IsRecordingNow);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.Equal(ListenerState.Idle, rig.Service.State);
    }

    // ---------------------------------------------------------------- capture failures

    [Fact]
    public async Task MicrophoneFactoryFailure_NotifiesError_AndLeavesTheServiceUsable()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Factory.CreateException = _ => new InvalidOperationException("no microphone");

        await rig.Service.ArmAsync();

        var notification = Assert.Single(rig.Events.Notifications);
        Assert.True(notification.IsError);
        Assert.Contains("no microphone", notification.Message);
        Assert.False(rig.Service.IsListening);
        Assert.Equal(ListenerState.Idle, rig.Service.State);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
        Assert.Equal(0, rig.Factory.CreateCount);
        Assert.Equal(0, rig.Factory.ActiveCaptureCount);

        rig.Factory.CreateException = null;
        await rig.Service.ArmAsync();
        Assert.True(rig.Service.IsListening);
        Assert.Equal(1, rig.Factory.CreateCount);
        rig.Service.Cancel();
    }

    [Fact]
    public async Task CaptureStartFailure_NotifiesError_ReleasesTheCapture_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings());
        rig.Factory.AfterCreate = capture => capture.StartException = new InvalidOperationException("device busy");

        await rig.Service.ArmAsync();

        var capture = rig.Capture;
        var notification = Assert.Single(rig.Events.Notifications);
        Assert.True(notification.IsError);
        Assert.Contains("device busy", notification.Message);
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(1, capture.DisposeCountSnapshot);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);
        Assert.Empty(rig.Events.Triggers);
    }

    [Fact]
    public async Task CaptureErrorWhileListening_NotifiesError_ClosesTheMic_AndReturnsToIdle()
    {
        await using var rig = new TestRig(CreateSettings());
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        capture.RaiseError(new InvalidOperationException("device removed"));

        await WaitForAsync(() => rig.Events.Notifications.Count == 1, "the capture error notification");
        var notification = rig.Events.Notifications[0];
        Assert.True(notification.IsError);
        Assert.Contains("device removed", notification.Message);
        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(new[] { ListenerState.Listening, ListenerState.Idle }, rig.Events.States.Select(s => s.State));
        Assert.Empty(rig.Events.Triggers);

        capture.EmitInFrames(Claps(2), 20); // late audio from the stopped capture
        await Task.Delay(60);
        Assert.Empty(rig.Events.Triggers);
    }

    // ---------------------------------------------------------------- one-shot / speech safeguards

    [Fact]
    public async Task SpeechShorterThanTheMinimumDuration_IsNotTranscribed_AndTheSessionKeepsListening()
    {
        var settings = CreateSettings(configure: t =>
        {
            t.SpeechEndSilenceMs = 100;
            t.SpeechMinDurationMs = 400;
        });
        await using var rig = new TestRig(settings);
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        // 150 ms of voice: enough to trigger the VAD, too short to be accepted as an utterance.
        capture.EmitInFrames(Pcm.Concat(Pcm.Silence(200), Pcm.VoicedTone(150, -18.0), Pcm.Silence(400)), 20);
        await Task.Delay(80);

        Assert.Equal(0, rig.Recognizer.CallCount);
        Assert.Empty(rig.Events.Notifications);
        Assert.Empty(rig.Events.Triggers);
        Assert.True(rig.Service.IsListening);
        Assert.True(capture.IsRecordingNow);

        // The same armed session still accepts the next, complete utterance.
        capture.EmitInFrames(Pcm.Concat(Pcm.VoicedTone(500, -18.0), Pcm.Silence(300)), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the utterance following the rejected blip");
        Assert.Equal(1, rig.Recognizer.CallCount);
        Assert.Equal(TriggerKind.Voice, rig.Events.Triggers[0].Match.Kind);
    }

    [Fact]
    public async Task SessionIsOneShot_FurtherAudioIsIgnored_UntilTheNextArm()
    {
        await using var rig = new TestRig(CreateSettings(clapCounts: new[] { 1 }));
        await rig.Service.ArmAsync();
        var capture = rig.Capture;
        var audio = Claps(1);

        capture.EmitInFrames(audio, 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the one-clap trigger");
        Assert.Single(rig.Events.Triggers);

        capture.EmitInFrames(audio, 20); // more audio pushed through the old capture
        await Task.Delay(100);

        Assert.Single(rig.Events.Triggers);
        Assert.Equal(2, rig.Events.States.Count); // Listening, Idle: nothing else was announced
        Assert.False(rig.Service.IsListening);
        Assert.Single(rig.Matcher.ClapCalls);

        await rig.Service.ArmAsync();
        Assert.Equal(2, rig.Factory.CreateCount);
        var second = rig.Capture;
        second.EmitInFrames(audio, 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 2, "the trigger after the second arm");
        Assert.Equal(2, rig.Matcher.ClapCalls.Count);
        Assert.False(second.IsRecordingNow);
    }

    [Fact]
    public async Task ClapSequence_LongEnoughToLookLikeSpeech_IsNeverTranscribed()
    {
        var settings = CreateSettings(clapCounts: new[] { 2 }, configure: t =>
        {
            t.SpeechEndSilenceMs = 300;
            t.SpeechMinDurationMs = 100;
        });
        await using var rig = new TestRig(settings);
        await rig.Service.ArmAsync();

        rig.Capture.EmitInFrames(Claps(2, spacingMs: 300, leadInMs: 300, tailMs: 1200), 20);
        await WaitForAsync(() => rig.Events.Triggers.Count == 1, "the two-clap trigger");

        Assert.Equal(TriggerKind.Claps, rig.Events.Triggers[0].Match.Kind);
        Assert.Equal(0, rig.Recognizer.CallCount);
        Assert.Empty(rig.Matcher.SpeechCalls);
        Assert.Empty(rig.Events.Notifications);
    }

    // ---------------------------------------------------------------- disposal / options / constructor

    [Fact]
    public async Task DisposeAsync_ClosesTheCapture_IsIdempotent_AndRejectsFurtherUse()
    {
        var rig = new TestRig(CreateSettings());
        await rig.Service.ArmAsync();
        var capture = rig.Capture;

        await rig.Service.DisposeAsync();

        Assert.False(rig.Service.IsListening);
        Assert.False(capture.IsRecordingNow);
        Assert.Equal(1, capture.DisposeCountSnapshot);
        Assert.Equal(ListenerState.Idle, rig.Events.States[^1].State);

        await rig.Service.DisposeAsync(); // idempotent
        rig.Service.Cancel();             // safe no-op
        Assert.Equal(1, capture.StopCountSnapshot);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => rig.Service.ArmAsync());
        Assert.Throws<ObjectDisposedException>(() => rig.Service.UpdateConfiguration(CreateSettings()));
        Assert.Equal(1, rig.Factory.CreateCount);

        await rig.DisposeAsync();
    }

    [Fact]
    public async Task Options_ArePassedToTheCaptureFactory_AndInvalidOptionsAreRejected()
    {
        var factory = new FakeAudioCaptureFactory();
        var recognizer = new FakeSpeechRecognizer();
        var service = new TriggerService(CreateSettings(), recognizer, new RecordingMatcher(), factory,
            new TriggerServiceOptions { SampleRate = 8000, BufferMilliseconds = 20, PreRollMs = 100 });

        await service.ArmAsync();

        Assert.Equal(new AudioCaptureFormat(8000, 16, 1, 20), factory.Last.Format);
        Assert.True(service.IsListening);
        service.Cancel();
        await service.DisposeAsync();

        Assert.Throws<ArgumentOutOfRangeException>(() => new TriggerService(CreateSettings(), recognizer, new RecordingMatcher(), factory,
            new TriggerServiceOptions { SampleRate = 4000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TriggerService(CreateSettings(), recognizer, new RecordingMatcher(), factory,
            new TriggerServiceOptions { BufferMilliseconds = 5 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TriggerService(CreateSettings(), recognizer, new RecordingMatcher(), factory,
            new TriggerServiceOptions { PreRollMs = 5000 }));
    }

    [Fact]
    public async Task ThreeArgumentConstructor_CanBeCreatedAndDisposed_WithoutOpeningAMicrophone()
    {
        var recognizer = new FakeSpeechRecognizer();
        var service = new TriggerService(CreateSettings(), recognizer, new RecordingMatcher());

        Assert.False(service.IsListening);
        Assert.Equal(ListenerState.Idle, service.State);

        service.Cancel();
        await service.DisposeAsync();
        await service.DisposeAsync();

        // The injected recognizer is owned by the caller and is not disposed by TriggerService.
        Assert.False(recognizer.Disposed);
    }

    [Fact]
    public async Task NullArguments_AreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new TriggerService(null!, new FakeSpeechRecognizer(), new RecordingMatcher(), null, null));
        Assert.Throws<ArgumentNullException>(() => new TriggerService(CreateSettings(), null!, new RecordingMatcher(), null, null));
        Assert.Throws<ArgumentNullException>(() => new TriggerService(CreateSettings(), new FakeSpeechRecognizer(), null!, null, null));

        await using var rig = new TestRig(CreateSettings());
        Assert.Throws<ArgumentNullException>(() => rig.Service.UpdateConfiguration(null!));
        Assert.False(rig.Service.IsListening);
        Assert.Equal(0, rig.Factory.CreateCount);
    }
}
