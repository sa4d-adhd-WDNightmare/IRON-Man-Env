using IronManEnv.Audio;
using Xunit;

namespace IronManEnv.Tests.Audio;

public class ClapDetectorTests
{
    private static ClapDetectorOptions Options(int target = 1, double sensitivity = 0.6, int minInterval = 170, int finalize = 650) => new()
    {
        SampleRate = Pcm.Rate,
        Sensitivity = sensitivity,
        MinIntervalMs = minInterval,
        FinalizeDelayMs = finalize,
        TargetCount = target
    };

    /// <summary>Lead-in silence, evenly spaced hand claps and enough trailing silence to finalize.</summary>
    private static short[] ClapSequence(int count, int spacingMs = 300, int leadInMs = 300, int tailMs = 1100)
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

    // ---------------------------------------------------------------- silence / noise

    [Fact]
    public void Silence_NeverProducesClapsOrCompletion()
    {
        var detector = new ClapDetector(Options(target: 2));

        var summary = Pcm.Run(detector, Pcm.Silence(3000), frameMs: 20);

        Assert.Equal(0, summary.TotalClaps);
        Assert.Equal(0, summary.CompletionCount);
        Assert.Equal(0, detector.ClapCount);
        Assert.True(detector.NoiseFloorDb <= -89.0, $"silence should keep the floor at its lower bound, got {detector.NoiseFloorDb}");
        Assert.False(detector.IsEvaluatingTransient);
    }

    [Fact]
    public void SteadyBackgroundNoise_DoesNotTrigger_AndTheFloorAdaptsToIt()
    {
        var detector = new ClapDetector(Options(target: 2));

        var summary = Pcm.Run(detector, Pcm.Noise(-35, 3000, seed: 3), frameMs: 20);

        Assert.Equal(0, summary.TotalClaps);
        Assert.Equal(0, summary.CompletionCount);
        Assert.InRange(detector.NoiseFloorDb, -40.0, -30.0);
        Assert.True(detector.OnsetThresholdDb > -25.0, $"threshold should have followed the -35 dBFS noise floor, got {detector.OnsetThresholdDb}");
    }

    [Fact]
    public void VeryQuietClick_BelowTheAbsoluteGate_IsIgnored()
    {
        var detector = new ClapDetector(Options(target: 1));
        var quietClick = Pcm.Scaled(Pcm.Clap(), 0.001); // first hop about -67 dBFS
        var pcm = Pcm.Concat(Pcm.Silence(300), quietClick, Pcm.Silence(900));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(0, summary.TotalClaps);
        Assert.Equal(0, summary.CompletionCount);
    }

    // ---------------------------------------------------------------- the core clap sequence

    [Fact]
    public void SingleClap_IsCountedButFinalizesOnlyAfterTheQuietGap()
    {
        var detector = new ClapDetector(Options(target: 1));
        foreach (var frame in Pcm.Frames(Pcm.Silence(300), 20)) detector.ProcessFrame(frame);

        var clapFrame = detector.ProcessFrame(Pcm.Clap());

        Assert.Equal(1, clapFrame.ClapsDetected);
        Assert.Equal(1, clapFrame.ClapCount);
        Assert.False(clapFrame.SequenceCompleted); // one clap must never fire immediately
        Assert.Equal(0, clapFrame.CompletedClapCount);

        var silentMsAfterClapFrame = 0;
        var completed = false;
        var completionMs = 0;
        foreach (var frame in Pcm.Frames(Pcm.Silence(1200), 20))
        {
            var update = detector.ProcessFrame(frame);
            Assert.Equal(0, update.ClapsDetected);
            silentMsAfterClapFrame += 20;
            if (update.SequenceCompleted)
            {
                completed = true;
                completionMs = silentMsAfterClapFrame;
                Assert.Equal(1, update.CompletedClapCount);
                Assert.Equal(0, update.ClapCount); // the sequence counter is cleared for the next sequence
                break;
            }
            if (silentMsAfterClapFrame < 600) Assert.False(update.SequenceCompleted);
        }

        Assert.True(completed, "the sequence should finalize after the quiet gap");
        // The clap was accepted part-way through its 100 ms frame, so slightly less than 650 ms of extra silence is needed.
        Assert.InRange(completionMs, 580, 680);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(20)]
    public void SpacedClaps_AreCountedAndFinalizedWithTheConfiguredCount(int count)
    {
        var detector = new ClapDetector(Options(target: count));

        var summary = Pcm.Run(detector, ClapSequence(count), frameMs: 20);

        Assert.Equal(count, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(count, summary.LastCompletedClapCount);
        Assert.True(summary.AnyTargetReached);
        Assert.Equal(0, detector.ClapCount);
    }

    [Fact]
    public void ReportedCountIsTheActualCount_EvenAboveTarget_SoTheCallerCanRejectAMismatch()
    {
        var detector = new ClapDetector(Options(target: 2));

        var summary = Pcm.Run(detector, ClapSequence(3), frameMs: 20);

        Assert.Equal(3, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(3, summary.LastCompletedClapCount);
        Assert.True(summary.AnyTargetReached);
    }

    [Fact]
    public void EachClapInASequenceRaisesClapsDetectedInTheFrameThatAcceptsIt()
    {
        var detector = new ClapDetector(Options(target: 3));
        var updates = new List<ClapDetectorUpdate>();
        foreach (var frame in Pcm.Frames(ClapSequence(3), 20)) updates.Add(detector.ProcessFrame(frame));

        var acceptingFrames = updates.Where(u => u.ClapsDetected > 0).ToList();
        Assert.Equal(3, acceptingFrames.Count);
        Assert.All(acceptingFrames, u => Assert.Equal(1, u.ClapsDetected));
        Assert.Equal(new[] { 1, 2, 3 }, acceptingFrames.Select(u => u.ClapCount));
        Assert.DoesNotContain(updates, u => u.SequenceCompleted && u.CompletedClapCount != 3);
    }

    [Fact]
    public void AfterFinalization_TheDetectorIsEmpty_AndDoesNotCompleteAgain()
    {
        var detector = new ClapDetector(Options(target: 2));

        var summary = Pcm.Run(detector, Pcm.Concat(ClapSequence(2), Pcm.Silence(1500)), frameMs: 20);

        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(2, summary.LastCompletedClapCount);
        Assert.Equal(0, summary.LastClapCount);
        Assert.Equal(0, detector.ClapCount);
    }

    [Fact]
    public void AQuietGapAfterSomeClaps_OnlyReportsWhatWasHeard()
    {
        // Only one of the two expected claps arrives: the quiet gap still finalizes, with count 1, so the
        // caller can tell the user instead of hanging until the armed timeout.
        var detector = new ClapDetector(Options(target: 2));

        var summary = Pcm.Run(detector, ClapSequence(1), frameMs: 20);

        Assert.Equal(1, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(1, summary.LastCompletedClapCount);
        Assert.False(summary.AnyTargetReached);
    }

    // ---------------------------------------------------------------- debounce / tails

    [Fact]
    public void ClapTooSoonAfterAnother_IsTreatedAsItsEchoAndNotCounted()
    {
        var detector = new ClapDetector(Options(target: 2));
        var secondOnsetMs = 300 + 100 + 10; // 110 ms after the first onset: inside MinIntervalMs
        var pcm = Pcm.Concat(Pcm.Silence(300), Pcm.Clap(), Pcm.Silence(10), Pcm.Clap(seed: 8), Pcm.Silence(1200));
        Assert.Equal(410, secondOnsetMs);

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(1, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(1, summary.LastCompletedClapCount);
    }

    [Fact]
    public void DecayingEchoesInsideTheDebounceWindow_AreNotNewClaps()
    {
        var detector = new ClapDetector(Options(target: 3));
        // First clap at 300 ms, then two smaller sharp-ish repeats at +70 ms and +130 ms (same hand clap's tail/echo).
        var pcm = Pcm.Concat(
            Pcm.Silence(300), Pcm.Clap(0.9, seed: 1, lengthMs: 60), Pcm.Silence(10),
            Pcm.Clap(0.5, 14.0, seed: 2, lengthMs: 40), Pcm.Silence(20),
            Pcm.Clap(0.3, 16.0, seed: 3, lengthMs: 40), Pcm.Silence(1200));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(1, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(1, summary.LastCompletedClapCount);
    }

    [Fact]
    public void ANextClapAfterTheMinimumInterval_StartsANewCount()
    {
        var detector = new ClapDetector(Options(target: 2, minInterval: 100));
        var pcm = Pcm.Concat(Pcm.Silence(300), Pcm.Clap(), Pcm.Silence(70), Pcm.Clap(seed: 8), Pcm.Silence(1200));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(2, summary.TotalClaps);
        Assert.Equal(2, summary.LastCompletedClapCount);
    }

    [Fact]
    public void QuietGapTimer_IsResetByEachNewClap()
    {
        var detector = new ClapDetector(Options(target: 2, finalize: 650));
        // Second clap arrives 600 ms after the first onset, i.e. before the 650 ms gap has fully elapsed.
        var pcm = Pcm.Concat(Pcm.Silence(300), Pcm.Clap(), Pcm.Silence(500), Pcm.Clap(seed: 8), Pcm.Silence(800));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(2, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(2, summary.LastCompletedClapCount);
    }

    // ---------------------------------------------------------------- speech-like sounds are not claps

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SustainedSpeechLikeSound_IsNotAClap(bool pureTone)
    {
        var detector = new ClapDetector(Options(target: 3));
        short[] sound = pureTone ? Pcm.Tone(-15, 600) : Pcm.VoicedTone(600, -15.0);
        var pcm = Pcm.Concat(Pcm.Silence(300), sound, Pcm.Silence(900));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(0, summary.TotalClaps);
        Assert.Equal(0, summary.CompletionCount);
    }

    [Fact]
    public void SeveralVoicedSyllables_AreNotClaps()
    {
        var detector = new ClapDetector(Options(target: 2));
        var syllable = Pcm.VoicedTone(180, -16.0);
        var pcm = Pcm.Concat(Pcm.Silence(300), syllable, Pcm.Silence(120), syllable, Pcm.Silence(80), syllable, Pcm.Silence(900));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(0, summary.TotalClaps);
        Assert.Equal(0, summary.CompletionCount);
    }

    [Fact]
    public void ClapAfterSpeech_IsStillDetected()
    {
        var detector = new ClapDetector(Options(target: 1));
        var pcm = Pcm.Concat(Pcm.Silence(200), Pcm.VoicedTone(500, -16.0), Pcm.Silence(250), Pcm.Clap(), Pcm.Silence(900));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(1, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(1, summary.LastCompletedClapCount);
    }

    // ---------------------------------------------------------------- noise floor and sensitivity

    [Fact]
    public void ClapInBackgroundNoise_IsDetectedAfterTheFloorHasAdapted()
    {
        var detector = new ClapDetector(Options(target: 1));
        var pcm = Pcm.Concat(Pcm.Noise(-35, 800, seed: 3), Pcm.Clap(), Pcm.Noise(-35, 1000, seed: 4));

        var summary = Pcm.Run(detector, pcm, frameMs: 20);

        Assert.Equal(1, summary.TotalClaps);
        Assert.Equal(1, summary.CompletionCount);
        Assert.Equal(1, summary.LastCompletedClapCount);
        // The gap timer runs on audio time, not on digital silence, so low background noise still finalizes.
        Assert.InRange(detector.NoiseFloorDb, -40.0, -30.0);
    }

    [Fact]
    public void HigherSensitivity_DetectsAQuieterClapInTheSameBackground()
    {
        // A -50 dBFS room and a clap whose first hop is -37 dBFS: too quiet for the default sensitivity, but a more
        // sensitive setting catches it - which is exactly what the calibratable sensitivity is for.
        var room = Pcm.Noise(-50, 600, seed: 11);
        var clap = Pcm.ClapAtFirstHopRmsDb(-37.0, seed: 5);
        var after = Pcm.Noise(-50, 1000, seed: 12);

        ClapSummary RunWith(double sensitivity)
        {
            var detector = new ClapDetector(Options(sensitivity: sensitivity));
            return Pcm.Run(detector, Pcm.Concat(room, clap, after), frameMs: 20);
        }

        var high = RunWith(1.0);
        var normal = RunWith(0.6);
        var low = RunWith(0.1);

        Assert.Equal(1, high.TotalClaps);
        Assert.Equal(1, high.CompletionCount);
        Assert.Equal(0, normal.TotalClaps);
        Assert.Equal(0, low.TotalClaps);

        ClapDetector FeedTheRoom(double sensitivity)
        {
            var detector = new ClapDetector(Options(sensitivity: sensitivity));
            foreach (var frame in Pcm.Frames(room, 20)) detector.ProcessFrame(frame);
            return detector;
        }

        var highDetector = FeedTheRoom(1.0);
        var normalDetector = FeedTheRoom(0.6);
        Assert.InRange(highDetector.NoiseFloorDb, -53.0, -47.0);
        Assert.True(highDetector.OnsetThresholdDb < normalDetector.OnsetThresholdDb,
            $"high={highDetector.OnsetThresholdDb}, normal={normalDetector.OnsetThresholdDb}");
    }

    [Fact]
    public void SensitivityOutsideTheCalibratedRange_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(Options(sensitivity: 0.04)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(Options(sensitivity: 1.01)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(Options(sensitivity: double.NaN)));
    }

    // ---------------------------------------------------------------- configuration / bounds / determinism

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(19)]
    [InlineData(20)]
    public void TargetCount_AllowsEveryConfiguredValueFrom1To20(int target)
    {
        var detector = new ClapDetector(Options(target));

        Assert.Equal(target, detector.Options.TargetCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-3)]
    public void TargetCount_Outside1To20_IsRejected(int target)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(Options(target)));
    }

    [Fact]
    public void InvalidOptions_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(new ClapDetectorOptions { SampleRate = 4000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(new ClapDetectorOptions { MinIntervalMs = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClapDetector(new ClapDetectorOptions { FinalizeDelayMs = 0 }));
        Assert.Throws<ArgumentNullException>(() => new ClapDetector((ClapDetectorOptions)null!));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(100)]
    public void Result_IsIndependentOfFrameBoundaries(int frameMs)
    {
        var pcm = ClapSequence(3);

        var whole = Pcm.Run(new ClapDetector(Options(target: 3)), pcm, frameMs: 200);
        var split = Pcm.Run(new ClapDetector(Options(target: 3)), pcm, frameMs: frameMs);

        Assert.Equal(3, whole.TotalClaps);
        Assert.Equal(whole.TotalClaps, split.TotalClaps);
        Assert.Equal(whole.CompletionCount, split.CompletionCount);
        Assert.Equal(whole.LastCompletedClapCount, split.LastCompletedClapCount);
    }

    [Fact]
    public void Reset_ClearsAnInProgressSequence()
    {
        var detector = new ClapDetector(Options(target: 3));
        var twoClaps = Pcm.Concat(Pcm.Silence(300), Pcm.Clap(), Pcm.Silence(220), Pcm.Clap(seed: 8), Pcm.Silence(100));

        var first = Pcm.Run(detector, twoClaps, frameMs: 20);
        Assert.Equal(2, first.TotalClaps);
        Assert.Equal(0, first.CompletionCount);
        Assert.Equal(2, detector.ClapCount);

        detector.Reset();
        Assert.Equal(0, detector.ClapCount);
        Assert.False(detector.IsEvaluatingTransient);

        var second = Pcm.Run(detector, Pcm.Concat(Pcm.Silence(300), Pcm.Clap(seed: 9), Pcm.Silence(900)), frameMs: 20);
        Assert.Equal(1, second.TotalClaps);
        Assert.Equal(1, second.CompletionCount);
        Assert.Equal(1, second.LastCompletedClapCount);
    }

    [Fact]
    public void ByteOverload_AndShortOverload_ProduceTheSameResult()
    {
        var pcm = ClapSequence(2);
        var fromBytes = new ClapDetector(Options(target: 2));
        var fromShorts = new ClapDetector(Options(target: 2));
        var byteSummary = new ClapSummary();
        var shortSummary = new ClapSummary();

        foreach (var frame in Pcm.Frames(pcm, 20)) byteSummary.Add(fromBytes.ProcessFrame(frame));
        foreach (var frame in Pcm.Frames(pcm, 20))
        {
            var samples = new short[frame.Length / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = (short)(frame[2 * i] | (frame[2 * i + 1] << 8));
            shortSummary.Add(fromShorts.ProcessFrame(samples));
        }

        Assert.Equal(2, byteSummary.TotalClaps);
        Assert.Equal(byteSummary.TotalClaps, shortSummary.TotalClaps);
        Assert.Equal(byteSummary.LastCompletedClapCount, shortSummary.LastCompletedClapCount);
        Assert.Equal(fromBytes.ClapCount, fromShorts.ClapCount);
        Assert.Equal(fromBytes.NoiseFloorDb, fromShorts.NoiseFloorDb, 6);
    }
}
