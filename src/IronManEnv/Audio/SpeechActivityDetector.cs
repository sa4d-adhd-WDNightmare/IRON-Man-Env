namespace IronManEnv.Audio;

/// <summary>Result of feeding one PCM frame to <see cref="SpeechActivityDetector"/>.</summary>
public readonly record struct SpeechActivityUpdate
{
    /// <summary>True on the frame in which a voiced utterance started.</summary>
    public bool SpeechStarted { get; init; }

    /// <summary>True on the frame in which the utterance ended (after the end-silence gap or the length cap).</summary>
    public bool SpeechEnded { get; init; }

    /// <summary>True when the ended utterance was long enough to be sent to speech recognition.</summary>
    public bool UtteranceAccepted { get; init; }

    /// <summary>
    /// PCM16 audio of the accepted utterance (pre-roll + speech + trailing silence). Only set together with
    /// <see cref="SpeechEnded"/> and <see cref="UtteranceAccepted"/>; null for rejected blips or while in progress.
    /// </summary>
    public short[]? CapturedAudio { get; init; }

    /// <summary>RMS level of the last analysis hop in dBFS (diagnostic).</summary>
    public double LastLevelDb { get; init; }

    /// <summary>Current adaptive noise-floor estimate in dBFS (diagnostic).</summary>
    public double NoiseFloorDb { get; init; }

    /// <summary>True while an utterance is being captured.</summary>
    public bool IsSpeaking { get; init; }
}

/// <summary>
/// Pure, streaming speech-activity detector driven by short-time PCM RMS. It decides when a single voiced utterance
/// starts and ends: a start needs several consecutive hops above an adaptive threshold, and the utterance ends after
/// <c>speechEndSilenceMs</c> of quiet. A short pre-roll of audio from before the onset is kept so the start of the
/// utterance is not lost; an utterance whose voiced duration is shorter than <c>speechMinDurationMs</c> is discarded
/// as a blip (noise / single clap tail) and not returned.
///
/// Timing is in audio time (samples consumed), so the detector is deterministic with synthetic PCM and does not depend
/// on wall-clock scheduling. Feed frames of roughly 10-100 ms; <see cref="SpeechActivityUpdate"/> aggregates events
/// per call, and a call containing more than one utterance returns the audio of the last one.
/// </summary>
public sealed class SpeechActivityDetector
{
    private const double HopMilliseconds = 5.0;
    private const double InitialNoiseFloorDb = -90.0;
    private const double MinimumNoiseFloorDb = -90.0;
    private const double MaximumNoiseFloorDb = 0.0;
    private const double SilenceLevelDb = -120.0;
    private const double FloorDropFactor = 0.35;
    private const double FloorRiseFactor = 0.05;
    private const double WarmupRiseFactor = 0.25;
    private const double WarmupMs = 120.0;
    private const double OnsetOvershootDb = 10.0;
    private const double AbsoluteOnsetGateDb = -50.0;
    private const double ReleaseOvershootDb = 6.0;
    private const double AbsoluteReleaseGateDb = -56.0;
    private const int OnsetConfirmHops = 3; // 15 ms of voiced energy before speech is declared
    private const double MaxUtteranceMs = 30_000.0;

    private readonly int _sampleRate;
    private readonly double _hopMs;
    private readonly int _hopSamples;
    private readonly int _endSilenceMs;
    private readonly int _minDurationMs;
    private readonly short[] _hopBuffer;
    private readonly short[] _ring;
    private readonly List<short> _capture = new();
    private readonly int _warmupHops;

    private int _hopFill;
    private int _ringNext;
    private int _ringCount;
    private double _elapsedMs;
    private double _noiseFloorDb = InitialNoiseFloorDb;
    private double _lastLevelDb = SilenceLevelDb;
    private int _warmupHopsRemaining;
    private int _onsetRunHops;
    private double _onsetRunFirstHopMs;
    private bool _speaking;
    private double _speechOnsetMs;
    private double _silenceMs;

    // Per-call accumulators.
    private bool _callStarted;
    private bool _callEnded;
    private bool _callAccepted;
    private short[]? _callCaptured;

    /// <summary>Creates a detector. Durations are in milliseconds; pre-roll may be 0 to disable it.</summary>
    public SpeechActivityDetector(int sampleRate = 16000, int speechEndSilenceMs = 800, int speechMinDurationMs = 180, int preRollMs = 200)
    {
        if (sampleRate is < 8000 or > 96000) throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be between 8000 and 96000 Hz.");
        if (speechEndSilenceMs is < 1 or > 60_000) throw new ArgumentOutOfRangeException(nameof(speechEndSilenceMs), "End-silence must be between 1 and 60000 ms.");
        if (speechMinDurationMs is < 0 or > 60_000) throw new ArgumentOutOfRangeException(nameof(speechMinDurationMs), "Minimum speech duration must be between 0 and 60000 ms.");
        if (preRollMs is < 0 or > 5000) throw new ArgumentOutOfRangeException(nameof(preRollMs), "Pre-roll must be between 0 and 5000 ms.");

        _sampleRate = sampleRate;
        _hopSamples = Math.Max(1, (int)Math.Round(sampleRate * HopMilliseconds / 1000.0));
        _hopMs = _hopSamples * 1000.0 / sampleRate;
        _hopBuffer = new short[_hopSamples];
        _endSilenceMs = speechEndSilenceMs;
        _minDurationMs = speechMinDurationMs;
        _ring = new short[(int)Math.Round(preRollMs / 1000.0 * sampleRate)];
        _warmupHops = Math.Max(1, (int)Math.Ceiling(WarmupMs / _hopMs));
        _warmupHopsRemaining = _warmupHops;
    }

    /// <summary>Sample rate this detector was created for.</summary>
    public int SampleRate => _sampleRate;

    /// <summary>True while an utterance is being captured.</summary>
    public bool IsSpeaking => _speaking;

    /// <summary>Current adaptive noise-floor estimate in dBFS.</summary>
    public double NoiseFloorDb => _noiseFloorDb;

    /// <summary>Level (dBFS) at or above which a hop counts as voiced.</summary>
    public double OnsetThresholdDb => Math.Max(_noiseFloorDb + OnsetOvershootDb, AbsoluteOnsetGateDb);

    /// <summary>Level (dBFS) below which a hop counts as silence while an utterance is being captured.</summary>
    public double ReleaseThresholdDb => Math.Max(_noiseFloorDb + ReleaseOvershootDb, AbsoluteReleaseGateDb);

    /// <summary>Samples currently buffered for the utterance in progress (0 when not speaking).</summary>
    public int CapturedSampleCount => _speaking ? _capture.Count : 0;

    /// <summary>Feeds little-endian signed 16-bit mono PCM bytes. A trailing odd byte is ignored.</summary>
    public SpeechActivityUpdate Process(ReadOnlySpan<byte> pcm16LittleEndian)
    {
        BeginCall();
        var sampleCount = pcm16LittleEndian.Length / 2;
        for (var i = 0; i < sampleCount; i++)
        {
            var lo = pcm16LittleEndian[i * 2];
            var hi = pcm16LittleEndian[i * 2 + 1];
            PushSample((short)(lo | (hi << 8)));
        }
        return EndCall();
    }

    /// <summary>Feeds signed 16-bit mono PCM samples.</summary>
    public SpeechActivityUpdate Process(ReadOnlySpan<short> pcm16)
    {
        BeginCall();
        for (var i = 0; i < pcm16.Length; i++) PushSample(pcm16[i]);
        return EndCall();
    }

    /// <summary>
    /// Drops any utterance in progress, the pre-roll ring and the noise-floor estimate. Used when the audio just heard
    /// was a clap, so clap sound can never leak into a transcript.
    /// </summary>
    public void Reset()
    {
        Array.Clear(_hopBuffer);
        Array.Clear(_ring);
        _capture.Clear();
        _hopFill = 0;
        _ringNext = 0;
        _ringCount = 0;
        _elapsedMs = 0;
        _noiseFloorDb = InitialNoiseFloorDb;
        _lastLevelDb = SilenceLevelDb;
        _warmupHopsRemaining = _warmupHops;
        _onsetRunHops = 0;
        _onsetRunFirstHopMs = 0;
        _speaking = false;
        _speechOnsetMs = 0;
        _silenceMs = 0;
        _callStarted = false;
        _callEnded = false;
        _callAccepted = false;
        _callCaptured = null;
    }

    private void BeginCall()
    {
        _callStarted = false;
        _callEnded = false;
        _callAccepted = false;
        _callCaptured = null;
    }

    private SpeechActivityUpdate EndCall() => new()
    {
        SpeechStarted = _callStarted,
        SpeechEnded = _callEnded,
        UtteranceAccepted = _callAccepted,
        CapturedAudio = _callCaptured,
        LastLevelDb = _lastLevelDb,
        NoiseFloorDb = _noiseFloorDb,
        IsSpeaking = _speaking
    };

    private void PushSample(short sample)
    {
        _hopBuffer[_hopFill++] = sample;

        if (_ring.Length > 0)
        {
            _ring[_ringNext] = sample;
            _ringNext++;
            if (_ringNext == _ring.Length) _ringNext = 0;
            if (_ringCount < _ring.Length) _ringCount++;
        }

        if (_speaking) _capture.Add(sample);

        if (_hopFill == _hopSamples)
        {
            _hopFill = 0;
            ProcessHop(ComputeLevelDb(_hopBuffer));
        }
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
        var hopStartMs = _elapsedMs;
        var hopEndMs = hopStartMs + _hopMs;
        _elapsedMs = hopEndMs;
        _lastLevelDb = levelDb;

        if (_speaking)
        {
            TrackSpeaking(levelDb, hopStartMs, hopEndMs);
            return;
        }

        if (_warmupHopsRemaining > 0)
        {
            // Let the noise floor learn the room before any voiced onset is allowed.
            _warmupHopsRemaining--;
            AdaptFloor(levelDb, WarmupRiseFactor);
            return;
        }

        if (levelDb >= OnsetThresholdDb)
        {
            if (_onsetRunHops == 0) _onsetRunFirstHopMs = hopStartMs;
            _onsetRunHops++;
            if (_onsetRunHops >= OnsetConfirmHops) StartUtterance(hopEndMs);
            return; // never adapt the floor to a voiced onset
        }

        _onsetRunHops = 0;
        AdaptFloor(levelDb, FloorRiseFactor);
    }

    private void AdaptFloor(double levelDb, double riseFactor)
    {
        if (levelDb < _noiseFloorDb)
            _noiseFloorDb += (levelDb - _noiseFloorDb) * FloorDropFactor;
        else
            _noiseFloorDb += (levelDb - _noiseFloorDb) * riseFactor;
        _noiseFloorDb = Math.Clamp(_noiseFloorDb, MinimumNoiseFloorDb, MaximumNoiseFloorDb);
    }

    private void StartUtterance(double nowMs)
    {
        _speaking = true;
        _onsetRunHops = 0;
        _silenceMs = 0;
        _speechOnsetMs = _onsetRunFirstHopMs;
        _capture.Clear();
        AppendPreRoll();
        _callStarted = true;
    }

    private void AppendPreRoll()
    {
        if (_ringCount == 0) return;
        var oldest = _ringNext - _ringCount;
        if (oldest < 0) oldest += _ring.Length;
        for (var i = 0; i < _ringCount; i++)
            _capture.Add(_ring[(oldest + i) % _ring.Length]);
    }

    private void TrackSpeaking(double levelDb, double hopStartMs, double hopEndMs)
    {
        if (levelDb >= ReleaseThresholdDb)
            _silenceMs = 0;
        else
            _silenceMs += _hopMs;

        var elapsedMs = hopEndMs - _speechOnsetMs;
        var voicedMs = elapsedMs - _silenceMs;

        var silenceReached = _silenceMs >= _endSilenceMs;
        var lengthCapReached = elapsedMs >= MaxUtteranceMs;
        if (!silenceReached && !lengthCapReached) return;

        var accepted = lengthCapReached || voicedMs >= _minDurationMs;
        if (accepted)
        {
            _callEnded = true;
            _callAccepted = true;
            _callCaptured = _capture.ToArray();
        }
        else
        {
            // Too short to be speech: a blip, a single clap tail or a door click. Drop it.
            _callEnded = true;
            _callAccepted = false;
            _callCaptured = null;
        }

        _speaking = false;
        _capture.Clear();
        _silenceMs = 0;
        _onsetRunHops = 0;
    }
}
