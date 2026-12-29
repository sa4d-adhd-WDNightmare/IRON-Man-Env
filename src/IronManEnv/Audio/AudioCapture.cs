using NAudio.Wave;

namespace IronManEnv.Audio;

/// <summary>PCM format and buffer size requested from an audio capture source.</summary>
public sealed record AudioCaptureFormat(int SampleRate, int BitsPerSample, int Channels, int BufferMilliseconds);

/// <summary>One block of captured PCM. <see cref="Buffer"/> is reused by the capture source after the event returns.</summary>
public sealed class AudioCaptureDataEventArgs : EventArgs
{
    public AudioCaptureDataEventArgs(byte[] buffer, int bytesRecorded)
    {
        Buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        BytesRecorded = bytesRecorded;
    }

    public byte[] Buffer { get; }
    public int BytesRecorded { get; }
}

/// <summary>An asynchronous failure reported by a capture source (for example a lost or unplugged microphone).</summary>
public sealed class AudioCaptureErrorEventArgs : EventArgs
{
    public AudioCaptureErrorEventArgs(Exception exception)
    {
        Exception = exception ?? throw new ArgumentNullException(nameof(exception));
    }

    public Exception Exception { get; }
}

/// <summary>
/// Minimal microphone capture abstraction used by <see cref="TriggerService"/>; the production implementation wraps
/// NAudio's <see cref="WaveInEvent"/>. Tests substitute a fake so no real microphone is ever opened.
/// </summary>
public interface IAudioCapture : IDisposable
{
    event EventHandler<AudioCaptureDataEventArgs>? DataAvailable;
    event EventHandler<AudioCaptureErrorEventArgs>? Error;

    /// <summary>Opens the device and begins delivering <see cref="DataAvailable"/> events on a background thread.</summary>
    void Start();

    /// <summary>Stops delivery and closes the device. Must be safe to call when not started and more than once.</summary>
    void Stop();
}

/// <summary>Creates capture sessions. A new capture object is created for every armed listening session.</summary>
public interface IAudioCaptureFactory
{
    IAudioCapture Create(AudioCaptureFormat format);
}

/// <summary>Production factory: NAudio <see cref="WaveInEvent"/> on the system default input device (WAVE_MAPPER).</summary>
public sealed class WaveInAudioCaptureFactory : IAudioCaptureFactory
{
    public IAudioCapture Create(AudioCaptureFormat format) => new WaveInAudioCapture(format);
}

/// <summary>
/// NAudio <see cref="WaveInEvent"/> capture (16-bit PCM). The default input device is used (WAVE_MAPPER, -1).
/// The device is opened in <see cref="Start"/> and closed in <see cref="Stop"/>/<see cref="Dispose"/> only.
/// </summary>
public sealed class WaveInAudioCapture : IAudioCapture
{
    private const int StopWaitMilliseconds = 2000;

    private readonly WaveInEvent _waveIn;
    private readonly ManualResetEventSlim _recordThreadExited = new(true);
    private readonly object _sync = new();
    private bool _started;
    private bool _disposed;

    public WaveInAudioCapture(AudioCaptureFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.BitsPerSample != 16 || format.Channels != 1)
            throw new ArgumentException("Only 16-bit mono PCM capture is supported.", nameof(format));
        if (format.SampleRate is < 8000 or > 96000)
            throw new ArgumentOutOfRangeException(nameof(format), "Sample rate must be between 8000 and 96000 Hz.");
        if (format.BufferMilliseconds is < 10 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(format), "Buffer size must be between 10 and 1000 ms.");

        Format = format;

        // WaveInEvent captures SynchronizationContext.Current and posts RecordingStopped to it. Recording on a UI
        // thread would make Stop() wait for a callback that can only run when that same UI thread is free; construct
        // with no synchronization context so RecordingStopped is raised directly on the recording thread.
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            _waveIn = new WaveInEvent
            {
                DeviceNumber = -1, // WAVE_MAPPER: the system default input device
                WaveFormat = new WaveFormat(format.SampleRate, format.BitsPerSample, format.Channels),
                BufferMilliseconds = format.BufferMilliseconds,
                NumberOfBuffers = 3
            };
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        _waveIn.DataAvailable += HandleDataAvailable;
        _waveIn.RecordingStopped += HandleRecordingStopped;
    }

    /// <summary>Format this capture was created with.</summary>
    public AudioCaptureFormat Format { get; }

    /// <summary>True between a successful <see cref="Start"/> and <see cref="Stop"/> / disposal.</summary>
    public bool IsRecording
    {
        get
        {
            lock (_sync) return _started;
        }
    }

    public event EventHandler<AudioCaptureDataEventArgs>? DataAvailable;
    public event EventHandler<AudioCaptureErrorEventArgs>? Error;

    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started) throw new InvalidOperationException("Audio capture is already running.");
            _recordThreadExited.Reset();
            _started = true;
        }

        try
        {
            _waveIn.StartRecording(); // opens the device; throws e.g. MmException when no input device is available
        }
        catch
        {
            lock (_sync) _started = false;
            _recordThreadExited.Set();
            throw;
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (!_started) return;
            _started = false;
        }

        try
        {
            _waveIn.StopRecording();
        }
        catch (Exception)
        {
            // The device may already be gone (unplugged) or the handle closed; closing the capture is best effort.
        }

        // WaveInEvent signals the end of its recording thread through RecordingStopped. Wait (bounded) so a following
        // Dispose does not free buffers the recording thread may still be reading.
        try
        {
            _recordThreadExited.Wait(StopWaitMilliseconds);
        }
        catch (ObjectDisposedException)
        {
            // Concurrent disposal already released the wait handle.
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        try
        {
            Stop();
        }
        catch (Exception)
        {
            // Best effort teardown.
        }

        _waveIn.DataAvailable -= HandleDataAvailable;
        _waveIn.RecordingStopped -= HandleRecordingStopped;
        try
        {
            _waveIn.Dispose();
        }
        catch (Exception)
        {
            // Best effort teardown.
        }

        _recordThreadExited.Dispose();
    }

    private void HandleDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        DataAvailable?.Invoke(this, new AudioCaptureDataEventArgs(e.Buffer, e.BytesRecorded));
    }

    private void HandleRecordingStopped(object? sender, StoppedEventArgs e)
    {
        _recordThreadExited.Set();
        if (e.Exception is not null) Error?.Invoke(this, new AudioCaptureErrorEventArgs(e.Exception));
    }
}
