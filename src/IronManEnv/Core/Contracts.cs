namespace IronManEnv.Core;

/// <summary>Central application boundary used by the settings window.</summary>
public interface IAppController : IDisposable
{
    AppSettings Settings { get; }
    string DataDirectory { get; }
    string ModelDirectory { get; }
    IReadOnlyList<DisplayInfo> Displays { get; }
    bool IsListening { get; }
    bool IsSpeechModelReady { get; }

    event EventHandler? SettingsChanged;
    event EventHandler? DisplaysChanged;
    event EventHandler<TriggerStateChangedEventArgs>? TriggerStateChanged;
    event EventHandler<AppNotificationEventArgs>? Notification;

    /// <summary>Validates, saves, and applies a full settings snapshot.</summary>
    Task<SaveSettingsResult> SaveSettingsAsync(AppSettings updated, CancellationToken ct = default);
    void RefreshDisplays();
    Task ArmListeningAsync();
    void CancelListening();
    Task<WorkspaceRunResult> PreviewEnvironmentAsync(string environmentId, CancellationToken ct = default);
    Task<WorkspaceRunResult> RunQuickTargetAsync(string targetId, CancellationToken ct = default);
    Task<bool> EnsureSpeechModelAsync(IProgress<double>? progress = null, CancellationToken ct = default);
    void ReloadSettings();
    void RequestExit();
}

public interface ITriggerService : IAsyncDisposable
{
    bool IsListening { get; }
    event EventHandler<TriggerStateChangedEventArgs>? StateChanged;
    event EventHandler<TriggerDetectedEventArgs>? TriggerDetected;
    event EventHandler<AppNotificationEventArgs>? Notification;
    void UpdateConfiguration(AppSettings settings);
    Task ArmAsync(CancellationToken ct = default);
    void Cancel();
}

public interface ISpeechRecognizer : IAsyncDisposable
{
    bool IsReady { get; }
    Task<string> TranscribeWavAsync(byte[] wavBytes, string language, CancellationToken ct = default);
}

public interface ICommandMatcher
{
    TriggerMatch? MatchSpeech(string transcript, AppSettings settings);
    TriggerMatch? MatchClapCount(int count, AppSettings settings);
}

public interface IDisplayService
{
    IReadOnlyList<DisplayInfo> GetDisplays();
}

public interface IWorkspaceRunner
{
    Task<WorkspaceRunResult> RunEnvironmentAsync(
        EnvironmentProfile environment,
        AppSettings settings,
        IReadOnlyList<DisplayInfo> displays,
        Func<EnvironmentAction, Task<bool>>? confirmAction = null,
        CancellationToken ct = default);

    Task<WorkspaceRunResult> RunQuickTargetAsync(QuickTarget target, CancellationToken ct = default);
}

