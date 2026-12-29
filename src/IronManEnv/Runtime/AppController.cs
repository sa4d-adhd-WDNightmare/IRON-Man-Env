using System.Collections.ObjectModel;
using IronManEnv.Audio;
using IronManEnv.Core;
using IronManEnv.Persistence;
using IronManEnv.Workspace;

namespace IronManEnv.Runtime;

/// <summary>
/// Owns the live settings, global shortcut, microphone/recognition pipeline and workspace runner.
/// The UI talks only to <see cref="IAppController"/>.
/// </summary>
public sealed class AppController : IAppController
{
    private readonly SettingsStore _store;
    private readonly ICommandMatcher _matcher = new CommandMatcher();
    private readonly IDisplayService _displayService;
    private readonly IWorkspaceRunner _workspaceRunner;
    private readonly WhisperModelManager _modelManager;
    private readonly HotkeyManager _hotkeys;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private readonly List<string> _startupProblems = new();
    private readonly bool _hotkeyRegistrationEnabled;

    private ISpeechRecognizer _recognizer = null!;
    private ITriggerService _triggerService = null!;
    private SynchronizationContext? _uiContext;
    private Control? _uiInvoker;
    private IReadOnlyList<DisplayInfo> _displays = Array.Empty<DisplayInfo>();
    private volatile bool _disposed;
    private bool _exitRequested;

    public AppController(string? dataDirectory = null, bool registerHotkey = true,
        IDisplayService? displayService = null, IWorkspaceRunner? workspaceRunner = null)
    {
        DataDirectory = Path.GetFullPath(dataDirectory ?? ResolveDefaultDataDirectory());
        Directory.CreateDirectory(DataDirectory);
        // Prefer a model the user already downloaded locally; otherwise use the model bundled
        // with the portable build when one is present.
        var localModelDirectory = Path.Combine(DataDirectory, "models");
        var bundledModelDirectory = Path.Combine(AppContext.BaseDirectory, "models");
        var localDefault = Path.Combine(localModelDirectory, WhisperModelManager.DefaultModelFileName);
        var bundledDefault = Path.Combine(bundledModelDirectory, WhisperModelManager.DefaultModelFileName);
        ModelDirectory = !File.Exists(localDefault) && File.Exists(bundledDefault) ? bundledModelDirectory : localModelDirectory;

        _uiContext = SynchronizationContext.Current;
        _hotkeyRegistrationEnabled = registerHotkey;
        _store = new SettingsStore(DataDirectory);
        var load = _store.Load();
        Settings = load.Settings;
        if (!string.IsNullOrWhiteSpace(load.Warning)) _startupProblems.Add(load.Warning!);
        var loadedErrors = TriggerValidator.Validate(Settings);
        if (loadedErrors.Count > 0)
        {
            _startupProblems.Add("The saved settings have validation issues. Open IRON-Man-Env, fix them, and press Save:\n- " +
                                 string.Join("\n- ", loadedErrors.Take(8)) +
                                 (loadedErrors.Count > 8 ? $"\n… and {loadedErrors.Count - 8} more." : ""));
        }

        _displayService = displayService ?? new WindowsDisplayService();
        _workspaceRunner = workspaceRunner ?? new WorkspaceRunner();
        _modelManager = new WhisperModelManager(ModelDirectory);
        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += OnHotkeyPressed;

        LoadDisplays(raiseEvent: false);
        CreatePipeline();

        if (registerHotkey && !_hotkeys.Register(Settings.Trigger.Hotkey, out var hotkeyError))
            _startupProblems.Add($"The global shortcut '{Settings.Trigger.Hotkey}' could not be registered ({hotkeyError}). " +
                                 "Choose a different shortcut in Settings and save.");
    }

    public AppSettings Settings { get; private set; }
    public string DataDirectory { get; }
    public string ModelDirectory { get; }
    public IReadOnlyList<DisplayInfo> Displays => _displays;
    public bool IsListening => !_disposed && _triggerService.IsListening;
    public bool IsSpeechModelReady => !_disposed && _recognizer.IsReady;
    public string? StartupWarning => _startupProblems.Count == 0 ? null : string.Join(Environment.NewLine + Environment.NewLine, _startupProblems);
    public string? SettingsPath => _store.SettingsPath;
    public string DefaultModelPath => _modelManager.DefaultModelPath;

    public event EventHandler? SettingsChanged;
    public event EventHandler? DisplaysChanged;
    public event EventHandler<TriggerStateChangedEventArgs>? TriggerStateChanged;
    public event EventHandler<AppNotificationEventArgs>? Notification;

    /// <summary>Called by Program once the main window exists so confirmations can be shown on its UI thread.</summary>
    public void AttachUi(Control control)
    {
        _uiInvoker = control ?? throw new ArgumentNullException(nameof(control));
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
    }

    private static string ResolveDefaultDataDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable("IRON_MAN_ENV_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden)) return overridden;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) local = AppContext.BaseDirectory;
        return Path.Combine(local, "IRON-Man-Env");
    }

    private void CreatePipeline()
    {
        var resolvedModelPath = _modelManager.ResolveModelPath(Settings.Trigger.WhisperModelPath);
        _recognizer = new WhisperSpeechRecognizer(resolvedModelPath);
        _triggerService = CreateTriggerService(_recognizer);
    }

    private ITriggerService CreateTriggerService(ISpeechRecognizer recognizer)
    {
        var service = new TriggerService(Settings.DeepClone(), recognizer, _matcher);
        service.StateChanged += OnServiceStateChanged;
        service.TriggerDetected += OnServiceTriggerDetected;
        service.Notification += OnServiceNotification;
        return service;
    }

    private async Task SwapPipelineAsync()
    {
        var oldService = _triggerService;
        var oldRecognizer = _recognizer;
        var newRecognizer = new WhisperSpeechRecognizer(_modelManager.ResolveModelPath(Settings.Trigger.WhisperModelPath));
        var newService = CreateTriggerService(newRecognizer);
        _recognizer = newRecognizer;
        _triggerService = newService;

        if (oldService is not null)
        {
            oldService.StateChanged -= OnServiceStateChanged;
            oldService.TriggerDetected -= OnServiceTriggerDetected;
            oldService.Notification -= OnServiceNotification;
            try { oldService.Cancel(); } catch { /* already stopped */ }
            try { await oldService.DisposeAsync().ConfigureAwait(false); } catch { /* best effort during swap */ }
        }
        if (oldRecognizer is not null)
        {
            try { await oldRecognizer.DisposeAsync().ConfigureAwait(false); } catch { /* best effort during swap */ }
        }
    }

    private void OnHotkeyPressed(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (_triggerService.IsListening) CancelListening();
        else _ = ArmListeningAsync();
    }

    private void OnServiceStateChanged(object? sender, TriggerStateChangedEventArgs e) =>
        TriggerStateChanged?.Invoke(this, e);

    private void OnServiceNotification(object? sender, AppNotificationEventArgs e) =>
        Notification?.Invoke(this, e);

    private void OnServiceTriggerDetected(object? sender, TriggerDetectedEventArgs e)
    {
        if (!ReferenceEquals(sender, _triggerService)) return;
        _ = HandleTriggerAsync(e.Match);
    }

    public async Task ArmListeningAsync()
    {
        if (_disposed) return;
        try
        {
            if (_settingsAreEmpty())
            {
                RaiseNotification("Nothing is configured yet. Open IRON-Man-Env and add an environment or quick target first.", true);
                return;
            }

            if (!IsSpeechModelReady && !Settings.Environments.Any(e => e.ClapCount is not null))
            {
                RaiseNotification("The local speech model is not ready. Open Settings and press Download local speech model; clap-only environments can still arm without it.", true);
                return;
            }

            await _triggerService.ArmAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RaiseNotification($"Could not start listening: {ex.Message}", true);
        }
    }

    private bool _settingsAreEmpty() =>
        Settings.Environments.Count == 0 && Settings.QuickTargets.Count == 0;

    public void CancelListening()
    {
        if (_disposed) return;
        try { _triggerService.Cancel(); }
        catch (Exception ex) { RaiseNotification($"Could not cancel listening: {ex.Message}", true); }
    }

    public async Task<SaveSettingsResult> SaveSettingsAsync(AppSettings updated, CancellationToken ct = default)
    {
        if (_disposed) return new SaveSettingsResult(false, "The application is closing.", new[] { "The application is closing." });
        if (updated is null) return new SaveSettingsResult(false, "No settings were supplied.", new[] { "No settings were supplied." });

        var snapshot = updated.DeepClone();
        var errors = TriggerValidator.Validate(snapshot).ToList();
        if (!HotkeyParser.TryParse(snapshot.Trigger.Hotkey, out var parsedHotkey, out var keyError))
            errors.Add(keyError);
        if (errors.Count > 0)
            return new SaveSettingsResult(false, "Some settings need attention. Nothing was saved.", errors);

        snapshot.Trigger.Hotkey = parsedHotkey.Canonical;
        var previousHotkey = Settings.Trigger.Hotkey;
        if (_hotkeyRegistrationEnabled && !_hotkeys.Register(snapshot.Trigger.Hotkey, out var registerError))
            return new SaveSettingsResult(false, $"The shortcut '{snapshot.Trigger.Hotkey}' could not be registered: {registerError}",
                new[] { registerError });

        try
        {
            ct.ThrowIfCancellationRequested();
            _store.Save(snapshot);
        }
        catch (Exception ex)
        {
            if (_hotkeyRegistrationEnabled) _hotkeys.Register(previousHotkey, out _);
            return new SaveSettingsResult(false, $"Could not save settings: {ex.Message}", new[] { ex.Message });
        }

        Settings = snapshot;
        try
        {
            await SwapPipelineAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            RaiseNotification($"Settings were saved, but the listening service could not be restarted: {ex.Message}", true);
        }

        LoadDisplays(raiseEvent: false);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        DisplaysChanged?.Invoke(this, EventArgs.Empty);
        TriggerStateChanged?.Invoke(this, new TriggerStateChangedEventArgs(ListenerState.Idle,
            "Settings saved. The microphone is off; press the shortcut to listen."));
        return new SaveSettingsResult(true, "Settings saved.", Array.Empty<string>());
    }

    public void RefreshDisplays()
    {
        LoadDisplays(raiseEvent: true);
    }

    private void LoadDisplays(bool raiseEvent)
    {
        IReadOnlyList<DisplayInfo> next;
        try
        {
            next = _displayService.GetDisplays().ToList();
        }
        catch (Exception ex)
        {
            if (raiseEvent) RaiseNotification($"Could not read the display layout: {ex.Message}", true);
            else _startupProblems.Add($"Could not read the display layout: {ex.Message}");
            return;
        }

        _displays = new ReadOnlyCollection<DisplayInfo>(next.ToList());
        if (raiseEvent) DisplaysChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task HandleTriggerAsync(TriggerMatch match)
    {
        try
        {
            await _runGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_disposed) return;
                if (match.TargetKind == CommandTargetKind.QuickTarget)
                {
                    var quick = Settings.QuickTargets.FirstOrDefault(t => t.Id == match.TargetId);
                    if (quick is null)
                    {
                        RaiseNotification($"The quick target for '{match.MatchedPhrase}' no longer exists.", true);
                        return;
                    }
                    var result = await _workspaceRunner.RunQuickTargetAsync(quick).ConfigureAwait(false);
                    RaiseRunResult(result, "Quick target", quick.Name);
                    return;
                }

                var environment = Settings.Environments.FirstOrDefault(env => env.Id == match.TargetId);
                if (environment is null)
                {
                    RaiseNotification($"The environment for '{match.MatchedPhrase}' no longer exists.", true);
                    return;
                }
                await ExecuteEnvironmentAsync(environment).ConfigureAwait(false);
            }
            finally
            {
                _runGate.Release();
            }
        }
        catch (Exception ex)
        {
            RaiseNotification($"Could not execute the command: {ex.Message}", true);
        }
    }

    private async Task<WorkspaceRunResult> ExecuteEnvironmentAsync(EnvironmentProfile environment)
    {
        IReadOnlyList<DisplayInfo> liveDisplays;
        try { liveDisplays = _displayService.GetDisplays().ToList(); }
        catch (Exception ex)
        {
            var failure = WorkspaceRunResult.Fail($"Could not read the displays: {ex.Message}", ex.Message);
            RaiseRunResult(failure, "Environment", environment.Name);
            return failure;
        }
        _displays = new ReadOnlyCollection<DisplayInfo>(liveDisplays.ToList());

        WorkspaceRunResult result;
        try
        {
            result = await _workspaceRunner.RunEnvironmentAsync(environment.DeepClone(), Settings.DeepClone(), liveDisplays,
                ConfirmActionAsync).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = WorkspaceRunResult.Fail($"Could not prepare '{environment.Name}': {ex.Message}", ex.Message);
        }
        RaiseRunResult(result, "Environment", environment.Name);
        return result;
    }

    private async Task<bool> ConfirmActionAsync(EnvironmentAction action)
    {
        var invoker = _uiInvoker;
        var context = _uiContext;
        if ((invoker is null || !invoker.IsHandleCreated) && context is null)
        {
            RaiseNotification($"Confirmation is unavailable for '{action.Name}', so it was not run.", true);
            return false;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Show()
        {
            try
            {
                var target = string.IsNullOrWhiteSpace(action.Target) ? action.Kind.ToString() : action.Target;
                var answer = MessageBox.Show(
                    $"Run this action now?\r\n\r\n{action.Name}\r\n{target}",
                    "IRON-Man-Env — confirm action",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                tcs.TrySetResult(answer == DialogResult.Yes);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }

        try
        {
            if (invoker is { IsHandleCreated: true }) invoker.BeginInvoke(Show);
            else context!.Post(_ => Show(), null);
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
        return await tcs.Task.ConfigureAwait(false);
    }

    private void RaiseRunResult(WorkspaceRunResult result, string kind, string name)
    {
        if (result.Success)
        {
            var summary = string.IsNullOrWhiteSpace(result.Summary) ? $"{kind} '{name}' started." : result.Summary;
            RaiseNotification(summary);
        }
        else
        {
            var details = result.ErrorList.Count > 0 ? "\n" + string.Join("\n", result.ErrorList) : "";
            RaiseNotification($"{result.Summary}{details}", true);
        }
    }

    public async Task<WorkspaceRunResult> PreviewEnvironmentAsync(string environmentId, CancellationToken ct = default)
    {
        if (_disposed) return WorkspaceRunResult.Fail("The application is closing.");
        var environment = Settings.Environments.FirstOrDefault(env => env.Id == environmentId);
        if (environment is null) return WorkspaceRunResult.Fail("Select an environment first.");
        await _runGate.WaitAsync(ct).ConfigureAwait(false);
        try { return await ExecuteEnvironmentAsync(environment).ConfigureAwait(false); }
        finally { _runGate.Release(); }
    }

    public async Task<WorkspaceRunResult> RunQuickTargetAsync(string targetId, CancellationToken ct = default)
    {
        if (_disposed) return WorkspaceRunResult.Fail("The application is closing.");
        var target = Settings.QuickTargets.FirstOrDefault(t => t.Id == targetId);
        if (target is null) return WorkspaceRunResult.Fail("Select a quick target first.");
        await _runGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await _workspaceRunner.RunQuickTargetAsync(target).ConfigureAwait(false);
            RaiseRunResult(result, "Quick target", target.Name);
            return result;
        }
        finally { _runGate.Release(); }
    }

    public async Task<bool> EnsureSpeechModelAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (_disposed) return false;
        try
        {
            var resolved = _modelManager.ResolveModelPath(Settings.Trigger.WhisperModelPath);
            var configuredIsDefault = string.IsNullOrWhiteSpace(Settings.Trigger.WhisperModelPath) ||
                string.Equals(resolved, _modelManager.DefaultModelPath, StringComparison.OrdinalIgnoreCase);
            if (!configuredIsDefault)
            {
                if (_modelManager.IsModelReady(Settings.Trigger.WhisperModelPath))
                {
                    RaiseNotification("The configured local speech model is ready.");
                    return true;
                }
                RaiseNotification("The custom speech model file was not found. Place the model at the configured path, or clear the model path to use the built-in download.", true);
                return false;
            }

            if (!_modelManager.IsModelReady(Settings.Trigger.WhisperModelPath))
            {
                progress?.Report(0);
                await _modelManager.EnsureModelAsync(progress, ct).ConfigureAwait(false);
            }
            progress?.Report(1);
            await SwapPipelineAsync().ConfigureAwait(true);
            RaiseNotification("The local speech model is ready. Voice commands are now available.");
            return IsSpeechModelReady;
        }
        catch (OperationCanceledException)
        {
            RaiseNotification("Speech model download was cancelled.", true);
            return false;
        }
        catch (Exception ex)
        {
            RaiseNotification($"Could not prepare the local speech model: {ex.Message}", true);
            return false;
        }
    }

    public void ReloadSettings()
    {
        if (_disposed) return;
        try
        {
            var load = _store.Load();
            Settings = load.Settings;
            if (_hotkeyRegistrationEnabled)
            {
                _hotkeys.Register(Settings.Trigger.Hotkey, out var hotkeyError);
                if (!string.IsNullOrWhiteSpace(hotkeyError))
                    RaiseNotification($"The shortcut '{Settings.Trigger.Hotkey}' could not be registered: {hotkeyError}", true);
            }
            SwapPipelineAsync().ConfigureAwait(false).GetAwaiter().GetResult();
            LoadDisplays(raiseEvent: false);
            SettingsChanged?.Invoke(this, EventArgs.Empty);
            DisplaysChanged?.Invoke(this, EventArgs.Empty);
            if (!string.IsNullOrWhiteSpace(load.Warning)) RaiseNotification(load.Warning!, true);
        }
        catch (Exception ex)
        {
            RaiseNotification($"Could not reload settings: {ex.Message}", true);
        }
    }

    public void RequestExit()
    {
        if (_exitRequested) return;
        _exitRequested = true;
        void Exit() => Application.Exit();
        try
        {
            var invoker = _uiInvoker;
            if (invoker is { IsHandleCreated: true } && invoker.InvokeRequired) invoker.BeginInvoke(Exit);
            else if (_uiContext is not null) _uiContext.Post(_ => Exit(), null);
            else Exit();
        }
        catch
        {
            Application.Exit();
        }
    }

    private void RaiseNotification(string message, bool isError = false)
    {
        try { Notification?.Invoke(this, new AppNotificationEventArgs(message, isError)); }
        catch { /* a notification listener must never break command execution */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hotkeys.Pressed -= OnHotkeyPressed;
        try { _triggerService.Cancel(); } catch { }
        _triggerService.StateChanged -= OnServiceStateChanged;
        _triggerService.TriggerDetected -= OnServiceTriggerDetected;
        _triggerService.Notification -= OnServiceNotification;
        try { _triggerService.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
        try { _recognizer.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
        try { _hotkeys.Dispose(); } catch { }
        try { _runGate.Dispose(); } catch { }
    }
}
