namespace IronManEnv.Audio;

/// <summary>Immutable tuning for <see cref="ClapDetector"/>. Values are validated by the detector constructor.</summary>
public sealed class ClapDetectorOptions
{
    public const double MinSensitivity = 0.05;
    public const double MaxSensitivity = 1.0;
    public const int MinTargetCount = 1;
    public const int MaxTargetCount = 20;

    /// <summary>PCM sample rate of the frames fed to the detector (default 16000 Hz).</summary>
    public int SampleRate { get; init; } = 16000;

    /// <summary>
    /// Calibratable sensitivity, 0.05 (needs very loud, clean claps) to 1.0 (most sensitive).
    /// It lowers the onset overshoot, absolute gate, required rise and decay drop, and shortens the decay deadline.
    /// </summary>
    public double Sensitivity { get; init; } = 0.6;

    /// <summary>Minimum time between the onsets of two accepted claps; anything closer is treated as the same clap's tail/echo.</summary>
    public int MinIntervalMs { get; init; } = 170;

    /// <summary>Quiet time after the last accepted clap before the sequence is finalized and its count is reported.</summary>
    public int FinalizeDelayMs { get; init; } = 650;

    /// <summary>
    /// The configured number of claps expected from the armed command (1..20). The sequence is always finalized by
    /// <see cref="FinalizeDelayMs"/>; this value only drives the informational <see cref="ClapDetectorUpdate.TargetReached"/>.
    /// </summary>
    public int TargetCount { get; init; } = 1;
}

/// <summary>Result of feeding one PCM frame to <see cref="ClapDetector"/>.</summary>
public readonly record struct ClapDetectorUpdate
{
    /// <summary>Claps accepted while processing this frame.</summary>
    public int ClapsDetected { get; init; }

    /// <summary>Claps counted in the sequence currently in progress (0 after a sequence was completed).</summary>
    public int ClapCount { get; init; }

    /// <summary>True on the frame in which a quiet gap finalized the sequence.</summary>
    public bool SequenceCompleted { get; init; }

    /// <summary>Number of claps in the sequence that just completed; 0 unless <see cref="SequenceCompleted"/> is true.</summary>
    public int CompletedClapCount { get; init; }

    /// <summary>True once the current or just-completed sequence has reached the configured <see cref="ClapDetectorOptions.TargetCount"/>.</summary>
    public bool TargetReached { get; init; }

    /// <summary>RMS level of the last analysis hop in dBFS (diagnostic).</summary>
    public double LastLevelDb { get; init; }

    /// <summary>Current adaptive noise-floor estimate in dBFS (diagnostic).</summary>
    public double NoiseFloorDb { get; init; }
}

/// <summary>
/// Deterministic, allocation-free (per frame) clap analyzer for 16-bit mono PCM. It recognises a clap by its acoustic
/// signature: a loud, sharp onset followed by a quick decay, with the level staying quiet for a confirmation window.
/// Sustained sounds (speech, tones), steady background noise and the decaying tail/echo of an accepted clap are rejected.
/// The detector adapts its thresholds to a tracked noise floor; sensitivity shifts those thresholds.
///
/// Time is measured in audio time (samples consumed), never wall-clock time, so results are reproducible with synthetic PCM.
/// A sequence is finalized after <see cref="ClapDetectorOptions.FinalizeDelayMs"/> of quiet since the last accepted clap;
/// a single clap never fires immediately and the reported count is the actual number of accepted claps (it may exceed
/// <see cref="ClapDetectorOptions.TargetCount"/> so callers can reject a mismatched sequence).
/// </summary>
public sealed class ClapDetector
{
    private const double HopMilliseconds = 5.0;
    private const double LookbackMs = 30.0;
    private const double ConfirmQuietMs = 35.0;
    private const double FloorDropFactor = 0.35; // fast downward adaptation to a quieter room
    private const double FloorRiseFactor = 0.05; // slow upward adaptation to a louder background
    private const double InitialNoiseFloorDb = -90.0;
    private const double MinimumNoiseFloorDb = -90.0;
    private const double MaximumNoiseFloorDb = 0.0;
    private const double MinimumFloorHoldMs = 300.0;
    private const double FloorHoldMarginMs = 80.0;
    private const double SilenceLevelDb = -120.0;

    private enum Phase
    {
        Listening,
        Candidate,
        ConfirmingQuiet
    }

    private readonly ClapDetectorOptions _options;
    private readonly double _hopMs;
    private readonly int _hopSamples;
    private readonly short[] _hopBuffer;
    private readonly double[] _history;
    private readonly int _lookbackHops;
    private int _hopFill;
    private int _historyCount;
    private int _historyNext;

    // Sensitivity-derived thresholds (dB unless noted).
    private readonly double _onsetOvershootDb;
    private readonly double _absoluteGateDb;
    private readonly double _sharpRiseDb;
    private readonly double _decayDropDb;
    private readonly double _decayDeadlineMs;

    private double _noiseFloorDb = InitialNoiseFloorDb;
    private double _elapsedMs;
    private double _lastLevelDb = SilenceLevelDb;
    private int _count;

    private Phase _phase = Phase.Listening;
    private double _candidateOnsetMs;
    private double _candidatePeakDb;
    private double _confirmStartMs;
    private double _lastClapOnsetMs = double.NegativeInfinity;
    private double _lastClapAcceptedMs = double.NegativeInfinity;
    private double _ignoreCandidatesUntilMs = double.NegativeInfinity;
    private double _floorHoldUntilMs = double.NegativeInfinity;

    // Per-frame accumulators (the detector is single-threaded / not re-entrant).
    private int _frameClaps;
    private int _frameCompletedCount;
    private bool _frameCompleted;
    private bool _frameTargetReached;

    /// <summary>Creates a detector with validated options.</summary>
    public ClapDetector(ClapDetectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.SampleRate is < 8000 or > 96000)
            throw new ArgumentOutOfRangeException(nameof(options), "SampleRate must be between 8000 and 96000 Hz.");
        if (double.IsNaN(options.Sensitivity) || options.Sensitivity is < ClapDetectorOptions.MinSensitivity or > ClapDetectorOptions.MaxSensitivity)
            throw new ArgumentOutOfRangeException(nameof(options), $"Sensitivity must be between {ClapDetectorOptions.MinSensitivity} and {ClapDetectorOptions.MaxSensitivity}.");
        if (options.MinIntervalMs is < 0 or > 60_000)
            throw new ArgumentOutOfRangeException(nameof(options), "MinIntervalMs must be between 0 and 60000 ms.");
        if (options.FinalizeDelayMs is < 1 or > 60_000)
            throw new ArgumentOutOfRangeException(nameof(options), "FinalizeDelayMs must be between 1 and 60000 ms.");
        if (options.TargetCount is < ClapDetectorOptions.MinTargetCount or > ClapDetectorOptions.MaxTargetCount)
            throw new ArgumentOutOfRangeException(nameof(options), $"TargetCount must be between {ClapDetectorOptions.MinTargetCount} and {ClapDetectorOptions.MaxTargetCount}.");

        _options = options;
        _hopSamples = Math.Max(1, (int)Math.Round(options.SampleRate * HopMilliseconds / 1000.0));
        _hopMs = _hopSamples * 1000.0 / options.SampleRate;
        _hopBuffer = new short[_hopSamples];
        _lookbackHops = Math.Max(1, (int)Math.Round(LookbackMs / _hopMs));
        _history = new double[_lookbackHops];

        var s = options.Sensitivity;
        _onsetOvershootDb = 26.0 - 16.0 * s;
        _absoluteGateDb = -54.0 + 14.0 * s;
        _sharpRiseDb = 13.0 - 6.0 * s;
        _decayDropDb = 13.0 - 4.0 * s;
        _decayDeadlineMs = 110.0 - 30.0 * s;
    }

    /// <summary>Convenience constructor mirroring the settings fields.</summary>
    public ClapDetector(int sampleRate = 16000, double sensitivity = 0.6, int minIntervalMs = 170, int finalizeDelayMs = 650, int targetCount = 1)
        : this(new ClapDetectorOptions
        {
            SampleRate = sampleRate,
            Sensitivity = sensitivity,
            MinIntervalMs = minIntervalMs,
            FinalizeDelayMs = finalizeDelayMs,
            TargetCount = targetCount
        })
    {
    }

    /// <summary>The options this detector was created with.</summary>
    public ClapDetectorOptions Options => _options;

    /// <summary>Claps accepted in the sequence currently in progress.</summary>
    public int ClapCount => _count;

    /// <summary>Most recent adaptive noise-floor estimate in dBFS.</summary>
    public double NoiseFloorDb => _noiseFloorDb;

    /// <summary>RMS level of the most recently analysed 5 ms hop in dBFS.</summary>
    public double LastLevelDb => _lastLevelDb;

    /// <summary>True while the detector is tracking a rising transient or confirming its decay.</summary>
    public bool IsEvaluatingTransient => _phase != Phase.Listening;

    /// <summary>Threshold at or above which a hop may start a clap candidate (dBFS).</summary>
    public double OnsetThresholdDb => Math.Max(_noiseFloorDb + _onsetOvershootDb, _absoluteGateDb);

    /// <summary>
    /// Feeds little-endian 16-bit mono PCM bytes. A trailing odd byte is ignored.
    /// </summary>
    public ClapDetectorUpdate ProcessFrame(ReadOnlySpan<byte> pcm16LittleEndian)
    {
        BeginFrame();
        var sampleCount = pcm16LittleEndian.Length / 2;
        for (var i = 0; i < sampleCount; i++)
        {
            var lo = pcm16LittleEndian[i * 2];
            var hi = pcm16LittleEndian[i * 2 + 1];
            PushSample((short)(lo | (hi << 8)));
        }
        return EndFrame();
    }

    /// <summary>Feeds signed 16-bit mono PCM samples.</summary>
    public ClapDetectorUpdate ProcessFrame(ReadOnlySpan<short> pcm16)
    {
        BeginFrame();
        for (var i = 0; i < pcm16.Length; i++) PushSample(pcm16[i]);
        return EndFrame();
    }

    /// <summary>Forgets everything (sequence, noise floor and partially buffered hop) and starts fresh.</summary>
    public void Reset()
    {
        Array.Clear(_hopBuffer);
        Array.Clear(_history);
        _hopFill = 0;
        _historyCount = 0;
        _historyNext = 0;
        _noiseFloorDb = InitialNoiseFloorDb;
        _elapsedMs = 0;
        _lastLevelDb = SilenceLevelDb;
        _count = 0;
        _phase = Phase.Listening;
        _candidateOnsetMs = 0;
        _candidatePeakDb = 0;
        _confirmStartMs = 0;
        _lastClapOnsetMs = double.NegativeInfinity;
        _lastClapAcceptedMs = double.NegativeInfinity;
        _ignoreCandidatesUntilMs = double.NegativeInfinity;
        _floorHoldUntilMs = double.NegativeInfinity;
        _frameClaps = 0;
        _frameCompletedCount = 0;
        _frameCompleted = false;
        _frameTargetReached = false;
    }

    private void BeginFrame()
    {
        _frameClaps = 0;
        _frameCompletedCount = 0;
        _frameCompleted = false;
        _frameTargetReached = false;
    }

    private ClapDetectorUpdate EndFrame() => new()
    {
        ClapsDetected = _frameClaps,
        ClapCount = _count,
        SequenceCompleted = _frameCompleted,
        CompletedClapCount = _frameCompletedCount,
        TargetReached = _frameTargetReached || _count >= _options.TargetCount,
        LastLevelDb = _lastLevelDb,
        NoiseFloorDb = _noiseFloorDb
    };

    private void PushSample(short sample)
    {
        _hopBuffer[_hopFill++] = sample;
        if (_hopFill < _hopSamples) return;
        _hopFill = 0;
        ProcessHop(ComputeLevelDb(_hopBuffer));
    }

    private static double ComputeLevelDb(ReadOnlySpan<short> hop)
    {
        if (hop.IsEmpty) return SilenceLevelDb;
        double sum = 0;
        for (var i = 0; i < hop.Length; i++)
        {
            double v = hop[i] / 32768.0;
            sum += v * v;
        }
        double rms = Math.Sqrt(sum / hop.Length);
        if (rms <= 1e-6) return SilenceLevelDb;
        return Math.Max(SilenceLevelDb, 20.0 * Math.Log10(rms));
    }

    private void ProcessHop(double levelDb)
    {
        var nowMs = _elapsedMs;
        _elapsedMs += _hopMs;
        _lastLevelDb = levelDb;

        switch (_phase)
        {
            case Phase.Candidate:
                TrackCandidate(levelDb, nowMs);
                break;
            case Phase.ConfirmingQuiet:
                TrackConfirmQuiet(levelDb, nowMs);
                break;
            default:
                TrackListening(levelDb, nowMs);
                break;
        }

        PushHistory(levelDb);
    }

    private void TrackListening(double levelDb, double nowMs)
    {
        var threshold = OnsetThresholdDb;
        var priorMax = HistoryMax();
        var sharpEnough = levelDb - priorMax >= _sharpRiseDb;

        if (nowMs >= _ignoreCandidatesUntilMs && levelDb >= threshold && sharpEnough)
        {
            _phase = Phase.Candidate;
            _candidateOnsetMs = nowMs;
            _candidatePeakDb = levelDb;
            return; // never feed a transient into the noise floor
        }

        if (nowMs >= _floorHoldUntilMs)
        {
            if (levelDb < _noiseFloorDb)
                _noiseFloorDb += (levelDb - _noiseFloorDb) * FloorDropFactor;
            else
                _noiseFloorDb += (levelDb - _noiseFloorDb) * FloorRiseFactor;
            _noiseFloorDb = Math.Clamp(_noiseFloorDb, MinimumNoiseFloorDb, MaximumNoiseFloorDb);
        }

        if (_count > 0 && nowMs - _lastClapAcceptedMs >= _options.FinalizeDelayMs)
            CompleteSequence();
    }

    private void TrackCandidate(double levelDb, double nowMs)
    {
        if (levelDb > _candidatePeakDb) _candidatePeakDb = levelDb;

        if (levelDb <= _candidatePeakDb - _decayDropDb)
        {
            // The loud part is over. Hold off a little longer: a plosive burst that is followed by a vowel
            // (or any sustained sound) comes right back up and is rejected instead of counted as a clap.
            _phase = Phase.ConfirmingQuiet;
            _confirmStartMs = nowMs;
            return;
        }

        if (nowMs - _candidateOnsetMs > _decayDeadlineMs)
        {
            // Still loud well past the deadline: speech-like / sustained sound, not a clap.
            _phase = Phase.Listening;
        }
    }

    private void TrackConfirmQuiet(double levelDb, double nowMs)
    {
        if (levelDb <= _candidatePeakDb - _decayDropDb)
        {
            if (nowMs - _confirmStartMs >= ConfirmQuietMs) AcceptClap(nowMs);
            return;
        }

        // The level recovered before the quiet window elapsed. Resume tracking; it will be rejected if the
        // sound keeps going past the decay deadline.
        if (levelDb > _candidatePeakDb) _candidatePeakDb = levelDb;
        _phase = nowMs - _candidateOnsetMs > _decayDeadlineMs ? Phase.Listening : Phase.Candidate;
    }

    private void AcceptClap(double nowMs)
    {
        _phase = Phase.Listening;

        if (nowMs - _lastClapOnsetMs < _options.MinIntervalMs)
        {
            // Too close to the previous accepted onset: the decaying tail or an echo of the same clap.
            _ignoreCandidatesUntilMs = Math.Max(_ignoreCandidatesUntilMs, _lastClapOnsetMs + _options.MinIntervalMs);
            return;
        }

        _count++;
        _lastClapOnsetMs = _candidateOnsetMs;
        _lastClapAcceptedMs = nowMs;
        _ignoreCandidatesUntilMs = _candidateOnsetMs + _options.MinIntervalMs;
        _floorHoldUntilMs = nowMs + Math.Max(MinimumFloorHoldMs, _options.MinIntervalMs + FloorHoldMarginMs);
        _frameClaps++;
        if (_count >= _options.TargetCount) _frameTargetReached = true;
    }

    private void CompleteSequence()
    {
        if (!_frameCompleted)
        {
            _frameCompleted = true;
            _frameCompletedCount = _count;
        }
        _count = 0;
        _lastClapAcceptedMs = double.NegativeInfinity;
        _lastClapOnsetMs = double.NegativeInfinity;
    }

    private void PushHistory(double levelDb)
    {
        _history[_historyNext] = levelDb;
        _historyNext = (_historyNext + 1) % _history.Length;
        if (_historyCount < _history.Length) _historyCount++;
    }

    private double HistoryMax()
    {
        if (_historyCount == 0) return InitialNoiseFloorDb;
        var max = double.NegativeInfinity;
        for (var i = 0; i < _historyCount; i++)
            if (_history[i] > max) max = _history[i];
        return max;
    }
}
