using IronManEnv.Audio;
using Xunit;

namespace IronManEnv.Tests.Audio;

public class SpeechActivityDetectorTests
{
    private const int Rate = Pcm.Rate;

    private static int FindSubsequence(short[] haystack, short[] needle)
    {
        if (needle.Length == 0) return 0;
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
        {
            var matched = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] == needle[j]) continue;
                matched = false;
                break;
            }
            if (matched) return i;
        }
        return -1;
    }

    // ---------------------------------------------------------------- silence / noise

    [Fact]
    public void Silence_DoesNotStartSpeech()
    {
        var detector = new SpeechActivityDetector(Rate, 800, 180, 200);

        var summary = Pcm.Run(detector, Pcm.Silence(3000), frameMs: 20);

        Assert.Equal(0, summary.StartedCount);
        Assert.Equal(0, summary.EndedCount);
        Assert.False(summary.LastIsSpeaking);
        Assert.False(detector.IsSpeaking);
    }

    [Theory]
    [InlineData(-35.0)]
    [InlineData(-45.0)]
    public void SteadyBackgroundNoise_DoesNotCountAsSpeech(double noiseDb)
    {
        var detector = new SpeechActivityDetector(Rate, 300, 100, 200);

        var summary = Pcm.Run(detector, Pcm.Noise(noiseDb, 3000, seed: 4), frameMs: 20);

        Assert.Equal(0, summary.StartedCount);
        Assert.Equal(0, summary.EndedCount);
        Assert.False(summary.LastIsSpeaking);
        Assert.InRange(detector.NoiseFloorDb, noiseDb - 3.0, noiseDb + 3.0);
    }

    [Fact]
    public void OnsetThreshold_IsStricterThanReleaseThreshold()
    {
        var detector = new SpeechActivityDetector(Rate, 800, 180, 200);

        Assert.True(detector.OnsetThresholdDb > detector.ReleaseThresholdDb);
        Assert.InRange(detector.OnsetThresholdDb, -60.0, 0.0);
    }

    // ---------------------------------------------------------------- start / end / capture

    [Fact]
    public void VoicedTone_StartsThenEndsAfterTheSilenceGap_WithPreRollAndTrailingSilence()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 800, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(Pcm.Silence(300), Pcm.VoicedTone(600, -18.0), Pcm.Silence(1000));

        var elapsedMs = 0;
        var startedAtMs = -1;
        var endedAtMs = -1;
        var speakingMidway = false;
        SpeechActivityUpdate endUpdate = default;

        foreach (var frame in Pcm.Frames(input, 20))
        {
            var update = detector.Process(frame);
            elapsedMs += 20;
            if (update.SpeechStarted) startedAtMs = elapsedMs;
            if (elapsedMs == 700) speakingMidway = detector.IsSpeaking;
            if (update.SpeechEnded)
            {
                endedAtMs = elapsedMs;
                endUpdate = update;
                break;
            }
        }

        Assert.InRange(startedAtMs, 300, 340); // shortly after the tone begins at 300 ms
        Assert.True(speakingMidway);
        Assert.InRange(endedAtMs, 1690, 1720); // 300 ms lead + 600 ms tone + 800 ms silence
        Assert.True(endUpdate.UtteranceAccepted);
        Assert.NotNull(endUpdate.CapturedAudio);

        var captured = endUpdate.CapturedAudio!;
        var capturedMs = captured.Length * 1000.0 / Rate;
        // 200 ms pre-roll + tone after the 15 ms onset confirmation (585 ms) + 800 ms trailing silence.
        Assert.InRange(capturedMs, 1560.0, 1600.0);
        Assert.False(detector.IsSpeaking);

        // The captured audio is voiced in the tone region and silent in the trailing gap.
        Assert.InRange(Pcm.RmsDb(captured.AsSpan(Pcm.Count(220), Pcm.Count(200))), -22.0, -14.0);
        Assert.True(Pcm.RmsDb(captured.AsSpan(captured.Length - Pcm.Count(780))) < -90.0);
    }

    [Fact]
    public void SpeechDoesNotEndWhileStillVoiced_EvenAfterTheMinimumDuration()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);

        foreach (var frame in Pcm.Frames(Pcm.Concat(Pcm.Silence(300), Pcm.VoicedTone(500, -18.0)), 20))
        {
            var update = detector.Process(frame);
            Assert.False(update.SpeechEnded);
        }
        Assert.True(detector.IsSpeaking);

        var silenceFrames = Pcm.Frames(Pcm.Silence(600), 20).ToList();
        var endedAtFrame = -1;
        for (var i = 0; i < silenceFrames.Count; i++)
        {
            var update = detector.Process(silenceFrames[i]);
            if (update.SpeechEnded && endedAtFrame < 0) endedAtFrame = i + 1;
        }

        Assert.Equal(20, endedAtFrame); // 400 ms of silence, 20 ms frames
    }

    [Fact]
    public void ShortBlip_IsDiscarded_AndTheDetectorRecoversForTheNextUtterance()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(
            Pcm.Silence(300), Pcm.Tone(-15, 50), Pcm.Silence(900),
            Pcm.VoicedTone(400, -18.0), Pcm.Silence(900));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(2, summary.StartedCount);
        Assert.Equal(2, summary.EndedCount);
        Assert.Equal(1, summary.RejectedCount);
        Assert.Equal(1, summary.AcceptedCount);
        Assert.Single(summary.Captured);
        Assert.False(summary.LastIsSpeaking);
    }

    [Theory]
    [InlineData(60, false)]
    [InlineData(120, false)]
    [InlineData(300, true)]
    public void UtteranceShorterThanTheMinimumDuration_IsRejected_LongerIsAccepted(int voicedMs, bool accepted)
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 200, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(Pcm.Silence(300), Pcm.VoicedTone(voicedMs, -18.0), Pcm.Silence(600));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(1, summary.EndedCount);
        Assert.Equal(accepted ? 1 : 0, summary.AcceptedCount);
        if (accepted)
        {
            Assert.Single(summary.Captured);
        }
        else
        {
            Assert.Equal(0, summary.AcceptedCount);
            Assert.Empty(summary.Captured);
        }
    }

    // ---------------------------------------------------------------- pre-roll

    [Fact]
    public void CapturedAudio_IncludesPreRollFromBeforeTheOnset()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        // The marker is -62 dBFS, below the -50 dBFS absolute onset gate: it is never speech on its own.
        var marker = Pcm.Noise(-62.0, 250, seed: 77);
        var input = Pcm.Concat(Pcm.Silence(200), marker, Pcm.VoicedTone(400, -18.0), Pcm.Silence(700));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(1, summary.AcceptedCount);
        var captured = summary.Captured[0];
        var prefix = captured.AsSpan(0, Math.Min(captured.Length, 200)).ToArray();
        var matchIndex = FindSubsequence(input, prefix);
        var speechOnsetSample = Pcm.Count(200 + 250);

        Assert.True(matchIndex >= 0, "captured audio should be a contiguous slice of the input");
        Assert.True(matchIndex < speechOnsetSample, "capture should start before the voiced onset");
        var preRollMs = (speechOnsetSample - matchIndex) * 1000.0 / Rate;
        Assert.InRange(preRollMs, 160.0, 200.0); // ~200 ms ring minus the onset-confirmation hops
    }

    [Fact]
    public void WithZeroPreRoll_CaptureStartsAtTheOnsetConfirmation()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 300, speechMinDurationMs: 100, preRollMs: 0);
        var marker = Pcm.Noise(-62.0, 250, seed: 77);
        var input = Pcm.Concat(Pcm.Silence(200), marker, Pcm.VoicedTone(400, -18.0), Pcm.Silence(600));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(1, summary.AcceptedCount);
        var captured = summary.Captured[0];
        var capturedMs = captured.Length * 1000.0 / Rate;
        Assert.InRange(capturedMs, 665.0, 705.0); // ~15 ms confirmation lost + 300 ms of trailing silence
        var matchIndex = FindSubsequence(input, captured.AsSpan(0, Math.Min(captured.Length, 200)).ToArray());
        var speechOnsetSample = Pcm.Count(200 + 250);
        var delayMs = (matchIndex - speechOnsetSample) * 1000.0 / Rate;
        Assert.InRange(delayMs, 0.0, 20.0);
    }

    // ---------------------------------------------------------------- noise + speech, pauses, repetition

    [Fact]
    public void SpeechAfterBackgroundNoise_IsDetectedAndEnds()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(Pcm.Noise(-42.0, 600, seed: 8), Pcm.VoicedTone(500, -16.0), Pcm.Noise(-42.0, 700, seed: 9));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(1, summary.AcceptedCount);
        Assert.Equal(1, summary.StartedCount);
        Assert.False(summary.LastIsSpeaking);
    }

    [Fact]
    public void ShortPauseInsideAnUtterance_DoesNotSplitIt()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(
            Pcm.Silence(300), Pcm.VoicedTone(250, -18.0), Pcm.Silence(150),
            Pcm.VoicedTone(250, -18.0), Pcm.Silence(800));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(1, summary.StartedCount);
        Assert.Equal(1, summary.AcceptedCount);
        Assert.Equal(0, summary.RejectedCount);
        Assert.InRange(summary.Captured[0].Length * 1000.0 / Rate, 1180.0, 1260.0);
    }

    [Fact]
    public void TwoUtterancesInOneStream_AreReportedSeparately()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(
            Pcm.Silence(300), Pcm.VoicedTone(300, -18.0), Pcm.Silence(600),
            Pcm.VoicedTone(300, -18.0), Pcm.Silence(600));

        var summary = Pcm.Run(detector, input, 20);

        Assert.Equal(2, summary.StartedCount);
        Assert.Equal(2, summary.EndedCount);
        Assert.Equal(2, summary.AcceptedCount);
        Assert.Equal(2, summary.Captured.Count);
    }

    // ---------------------------------------------------------------- Reset / cap / validation

    [Fact]
    public void Reset_DiscardsTheUtteranceInProgressAndThePreRoll()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 100, preRollMs: 200);
        foreach (var frame in Pcm.Frames(Pcm.Concat(Pcm.Silence(300), Pcm.VoicedTone(200, -18.0)), 20))
            detector.Process(frame);
        Assert.True(detector.IsSpeaking);

        detector.Reset();
        Assert.False(detector.IsSpeaking);

        var afterReset = Pcm.Run(detector, Pcm.Silence(700), 20);
        Assert.Equal(0, afterReset.EndedCount);
        Assert.Equal(0, afterReset.StartedCount);

        var next = Pcm.Run(detector, Pcm.Concat(Pcm.VoicedTone(300, -18.0), Pcm.Silence(600)), 20);
        Assert.Equal(1, next.AcceptedCount);
        // 200 ms pre-roll (the silence fed after Reset) + ~285 ms of the tone after onset confirmation + 400 ms silence.
        Assert.InRange(next.Captured[0].Length * 1000.0 / Rate, 860.0, 900.0);
    }

    [Fact]
    public void VeryLongSound_IsEndedAtTheThirtySecondCap()
    {
        var detector = new SpeechActivityDetector(Rate, speechEndSilenceMs: 400, speechMinDurationMs: 180, preRollMs: 200);
        var input = Pcm.Concat(Pcm.Silence(300), Pcm.Tone(-18.0, 31_000));

        short[]? captured = null;
        var elapsedMs = 0;
        foreach (var frame in Pcm.Frames(input, 20))
        {
            var update = detector.Process(frame);
            elapsedMs += 20;
            if (update.SpeechEnded)
            {
                Assert.True(update.UtteranceAccepted);
                captured = update.CapturedAudio;
                break;
            }
        }

        Assert.NotNull(captured);
        Assert.InRange(elapsedMs, 30_000, 30_400);
        Assert.InRange(captured!.Length * 1000.0 / Rate, 30_100.0, 30_300.0);
    }

    [Fact]
    public void Constructor_ValidatesItsArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechActivityDetector(4000));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechActivityDetector(16000, speechEndSilenceMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechActivityDetector(16000, speechMinDurationMs: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechActivityDetector(16000, preRollMs: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechActivityDetector(16000, preRollMs: 5001));
    }

    [Fact]
    public void ByteOverload_AndShortOverload_ProduceTheSameSummary()
    {
        var input = Pcm.Concat(Pcm.Silence(300), Pcm.VoicedTone(400, -18.0), Pcm.Silence(700));
        var fromBytes = new SpeechActivityDetector(Rate, 400, 180, 200);
        var fromShorts = new SpeechActivityDetector(Rate, 400, 180, 200);
        var byteSummary = new SpeechSummary();
        var shortSummary = new SpeechSummary();

        foreach (var frame in Pcm.Frames(input, 20)) byteSummary.Add(fromBytes.Process(frame));
        foreach (var frame in Pcm.Frames(input, 20))
        {
            var samples = new short[frame.Length / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = (short)(frame[2 * i] | (frame[2 * i + 1] << 8));
            shortSummary.Add(fromShorts.Process(samples));
        }

        Assert.Equal(byteSummary.StartedCount, shortSummary.StartedCount);
        Assert.Equal(byteSummary.EndedCount, shortSummary.EndedCount);
        Assert.Equal(byteSummary.AcceptedCount, shortSummary.AcceptedCount);
        Assert.Equal(byteSummary.Captured[0].Length, shortSummary.Captured[0].Length);
        Assert.Equal(byteSummary.Captured[0], shortSummary.Captured[0]);
    }
}
