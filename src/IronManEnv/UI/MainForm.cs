using System.Drawing;
using System.Text;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

/// <summary>
/// The one application window: header/status, environments + actions + visual layout editor,
/// quick targets, trigger/speech settings, and a tray icon. It edits a private deep clone of the
/// controller's settings and only talks to <see cref="IAppController"/>.
/// </summary>
public partial class MainForm : Form
{
    private const int MaxTrayTextLength = 63;

    private readonly IAppController _controller;

    private AppSettings _draft;
    private bool _loading;
    private bool _dirty;
    private bool _isSaving;
    private bool _exiting;
    private bool _cleanedUp;
    private int _modalDepth;
    private bool _pendingExternalReload;
    private int _draftRevision;
    private bool _firstShown;

    private ListenerState _lastKnownState = ListenerState.Idle;
    private string _stateMessage = "";

    private string? _selectedEnvId;
    private string? _selectedActionId;
    private string? _selectedQuickId;

    // Header
    private FlowLayoutPanel _headerFlow = null!;
    private Label _titleLabel = null!;
    private Label _subtitleLabel = null!;
    private Label _stateChip = null!;
    private Label _displaysChip = null!;
    private Label _hotkeyChip = null!;
    private Label _modelChip = null!;

    // Root / tabs
    private TableLayoutPanel _root = null!;
    private TabControl _tabs = null!;
    private TabPage _environmentsPage = null!;
    private TabPage _quickTargetsPage = null!;
    private TabPage _settingsPage = null!;

    // Save bar / errors
    private Label _statusLabel = null!;
    private Button _saveButton = null!;
    private Button _discardButton = null!;
    private Panel _errorsHost = null!;
    private TextBox _errorsBox = null!;

    // Tray
    private NotifyIcon _trayIcon = null!;
    private ContextMenuStrip _trayMenu = null!;
    private ToolStripMenuItem _openTrayItem = null!;
    private ToolStripMenuItem _listenTrayItem = null!;
    private ToolStripMenuItem _cancelTrayItem = null!;
    private ToolStripMenuItem _exitTrayItem = null!;
    private ToolTip _toolTip = null!;
    private bool _trayHintShown;

    /// <summary>The single settings window for the app.</summary>
    /// <param name="controller">The application controller; the form never disposes it.</param>
    public MainForm(IAppController controller)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        _draft = TryCloneSettings(controller.Settings) ?? new AppSettings();
        NormalizeDraft(_draft);
        _lastKnownState = controller.IsListening ? ListenerState.Listening : ListenerState.Idle;
        EnsureSelections();

        // Measured runtime AutoScaleDimensions for Segoe UI 9pt at 96 DPI in .NET 8. Using a
        // different design value makes WinForms auto-shrink the form on first show.
        AutoScaleDimensions = new SizeF(8F, 20F);
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9F);
        Text = "IRON-Man-Env";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 800);
        MinimumSize = new Size(840, 560);
        BackColor = UiTheme.PageBackground;
        ForeColor = UiTheme.Text;
        Icon = SystemIcons.Application;
        Name = "MainForm";

        BuildRootLayout();
        BuildTrayIcon();
        HookControllerEvents();

        RefreshAllFromDraft();
        // "First show opens settings": the window is the settings UI and starts on the Settings tab.
        _tabs.SelectedTab = _settingsPage;
        SetStatus("Ready. Edit a page, then click Save to apply changes. Nothing is saved or downloaded until you do.", null);
        UpdateHeader();
    }

    // ------------------------------------------------------------------ public entry points

    /// <summary>Restores and focuses the window from the tray (safe to call from any thread).</summary>
    public void ShowFromTray()
    {
        if (_cleanedUp || IsDisposed) return;
        if (IsHandleCreated && InvokeRequired)
        {
            try { BeginInvoke(new Action(ShowFromTray)); }
            catch (InvalidOperationException) { }
            return;
        }

        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        UpdateHeader();
    }

    /// <summary>
    /// Real exit: asks the controller to stop (releasing the shortcut/listener), removes the tray
    /// icon, then ends the message loop. Also used by the tray Exit item.
    /// </summary>
    public void ExitApplication()
    {
        if (_cleanedUp) return;
        if (IsHandleCreated && InvokeRequired)
        {
            try { BeginInvoke(new Action(ExitApplication)); }
            catch (InvalidOperationException) { }
            return;
        }
        if (_exiting) return;

        _exiting = true;
        try
        {
            _controller.RequestExit();
        }
        catch
        {
            // Exiting must not depend on the controller being healthy.
        }

        CleanupForExit();
        Application.Exit();
    }

    // ------------------------------------------------------------------ construction

    private void BuildRootLayout()
    {
        _toolTip = new ToolTip { AutoPopDelay = 12_000, InitialDelay = 450, ReshowDelay = 150 };

        // --- header flow: title, tagline, status chips. Wrap when the window is narrow.
        _headerFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = UiTheme.HeaderBackground,
            ForeColor = UiTheme.HeaderText,
            Padding = new Padding(14, 10, 14, 8),
            Margin = Padding.Empty
        };

        _titleLabel = new Label
        {
            Text = "IRON-Man-Env",
            AutoSize = true,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            ForeColor = UiTheme.HeaderText,
            Margin = new Padding(0, 0, 12, 0)
        };
        _subtitleLabel = new Label
        {
            Text = "Private voice & clap launcher — nothing listens until you arm it",
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = UiTheme.HeaderMuted,
            Margin = new Padding(0, 6, 14, 0)
        };

        _stateChip = CreateChip("● Idle — mic off", UiTheme.ChipIdle);
        _displaysChip = CreateChip("Displays: 0", UiTheme.ChipIdle);
        _hotkeyChip = CreateChip("Hotkey: Ctrl+Alt+Space", UiTheme.ChipIdle);
        _modelChip = CreateChip("Speech model: checking…", UiTheme.ChipWarn);

        _headerFlow.Controls.Add(_titleLabel);
        _headerFlow.Controls.Add(_subtitleLabel);
        _headerFlow.Controls.Add(_stateChip);
        _headerFlow.Controls.Add(_displaysChip);
        _headerFlow.Controls.Add(_hotkeyChip);
        _headerFlow.Controls.Add(_modelChip);

        // --- root: header | tabs | errors | save bar
        _root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = UiTheme.PageBackground
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(_headerFlow, 0, 0);

        _tabs = new TabControl { Dock = DockStyle.Fill, Margin = new Padding(10, 8, 10, 4) };
        _environmentsPage = BuildEnvironmentsPage();
        _quickTargetsPage = BuildQuickTargetsPage();
        _settingsPage = BuildSettingsPage();
        _tabs.TabPages.Add(_environmentsPage);
        _tabs.TabPages.Add(_quickTargetsPage);
        _tabs.TabPages.Add(_settingsPage);
        _root.Controls.Add(_tabs, 0, 1);

        _errorsHost = BuildErrorsHost();
        _root.Controls.Add(_errorsHost, 0, 2);
        _root.Controls.Add(BuildSaveBar(), 0, 3);

        Controls.Add(_root);
    }

    private Label CreateChip(string text, Color foreColor) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        BackColor = UiTheme.ChipBackground,
        ForeColor = foreColor,
        Padding = new Padding(8, 3, 8, 3),
        Margin = new Padding(4, 3, 4, 3),
        AccessibleRole = AccessibleRole.StaticText
    };

    private Panel BuildErrorsHost()
    {
        _errorsBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = UiTheme.ErrorBackground,
            ForeColor = UiTheme.DangerText,
            BorderStyle = BorderStyle.FixedSingle,
            Dock = DockStyle.Fill,
            TabStop = false,
            AccessibleName = "Save errors",
            Margin = Padding.Empty
        };

        var host = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 86,
            AutoSize = false,
            Visible = false,
            Padding = new Padding(10, 0, 10, 4),
            Margin = Padding.Empty,
            BackColor = UiTheme.PageBackground
        };
        host.Controls.Add(_errorsBox);
        return host;
    }

    private TableLayoutPanel BuildSaveBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = UiTheme.SaveBarBackground,
            Padding = new Padding(12, 8, 12, 8),
            Margin = Padding.Empty
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _statusLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            ForeColor = UiTheme.MutedText,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 9, 10, 2),
            AccessibleName = "Save status"
        };

        _discardButton = new Button
        {
            Text = "Discard changes",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(108, 32),
            Margin = new Padding(6, 0, 0, 0),
            UseVisualStyleBackColor = true,
            AccessibleName = "Discard unsaved changes"
        };

        _saveButton = new Button
        {
            Text = "Save",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(84, 32),
            Margin = new Padding(6, 0, 0, 0),
            UseVisualStyleBackColor = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            AccessibleName = "Save settings"
        };

        _discardButton.Click += (_, _) => DiscardChanges();
        _saveButton.Click += async (_, _) => await SaveAsync();

        bar.Controls.Add(_statusLabel, 0, 0);
        bar.Controls.Add(_discardButton, 1, 0);
        bar.Controls.Add(_saveButton, 2, 0);

        _toolTip.SetToolTip(_saveButton, "Validate and save everything on all pages.");
        _toolTip.SetToolTip(_discardButton, "Reload the saved settings and throw away edits made in this window.");
        return bar;
    }

    private void BuildTrayIcon()
    {
        _trayMenu = new ContextMenuStrip { ShowImageMargin = false };
        _openTrayItem = new ToolStripMenuItem("Open IRON-Man-Env");
        _listenTrayItem = new ToolStripMenuItem("Listen Now");
        _cancelTrayItem = new ToolStripMenuItem("Cancel Listening");
        _exitTrayItem = new ToolStripMenuItem("Exit");

        _openTrayItem.Click += (_, _) => ShowFromTray();
        _listenTrayItem.Click += async (_, _) => await ArmListeningFromTrayAsync();
        _cancelTrayItem.Click += (_, _) => CancelListeningFromTray();
        _exitTrayItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.AddRange(new ToolStripItem[]
        {
            _openTrayItem,
            _listenTrayItem,
            _cancelTrayItem,
            new ToolStripSeparator(),
            _exitTrayItem
        });

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "IRON-Man-Env",
            Visible = true,
            ContextMenuStrip = _trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();
        _trayIcon.BalloonTipClicked += (_, _) => ShowFromTray();
    }

    // ------------------------------------------------------------------ controller events

    private void HookControllerEvents()
    {
        _controller.SettingsChanged += Controller_SettingsChanged;
        _controller.DisplaysChanged += Controller_DisplaysChanged;
        _controller.TriggerStateChanged += Controller_TriggerStateChanged;
        _controller.Notification += Controller_Notification;
        Application.ApplicationExit += Application_ApplicationExit;
    }

    private void UnhookControllerEvents()
    {
        _controller.SettingsChanged -= Controller_SettingsChanged;
        _controller.DisplaysChanged -= Controller_DisplaysChanged;
        _controller.TriggerStateChanged -= Controller_TriggerStateChanged;
        _controller.Notification -= Controller_Notification;
        Application.ApplicationExit -= Application_ApplicationExit;
    }

    private void Controller_SettingsChanged(object? sender, EventArgs e) =>
        RunOnUiThread(() => Guarded("Settings could not be refreshed", HandleExternalSettingsChanged));

    private void Controller_DisplaysChanged(object? sender, EventArgs e) =>
        RunOnUiThread(() => Guarded("Displays could not be refreshed", HandleExternalDisplaysChanged));

    private void Controller_TriggerStateChanged(object? sender, TriggerStateChangedEventArgs e) =>
        RunOnUiThread(() => Guarded("Listening status could not be updated", () =>
        {
            _lastKnownState = e.State;
            _stateMessage = e.Message ?? "";
            UpdateHeader();
            _toolTip.SetToolTip(_stateChip, _stateMessage);
            if (_exiting || _trayIcon is null) return;
            var trayText = "IRON-Man-Env — " + StateShortText(e.State);
            _trayIcon.Text = trayText.Length > MaxTrayTextLength ? trayText[..MaxTrayTextLength] : trayText;
        }));

    private void Controller_Notification(object? sender, AppNotificationEventArgs e) =>
        RunOnUiThread(() => Guarded("A notification could not be shown", () =>
        {
            if (e is null) return;
            ShowBalloon("IRON-Man-Env", e.Message, e.IsError ? ToolTipIcon.Error : ToolTipIcon.Info);
        }));

    private void HandleExternalDisplaysChanged()
    {
        if (_cleanedUp || IsDisposed) return;
        RefreshDisplaysUi();
        UpdateHeader();
    }

    private void HandleExternalSettingsChanged()
    {
        if (_cleanedUp || IsDisposed) return;
        UpdateHeader();

        if (_modalDepth > 0 || _isSaving)
        {
            // Never swap the draft out from under an open dialog or an in-flight save.
            if (!_dirty) _pendingExternalReload = true;
            return;
        }

        if (_dirty)
        {
            SetStatus(
                "Settings were changed outside this window. Your unsaved edits are kept — Save overwrites them, or Discard changes reloads the saved settings.",
                UiTheme.WarningText);
            return;
        }

        if (!ReloadDraftFromController()) return;
        SetStatus("Settings were changed outside this window and have been reloaded.", null);
        UpdateHeader();
    }

    private void RunOnUiThread(Action action)
    {
        if (_cleanedUp || IsDisposed || Disposing) return;
        if (!IsHandleCreated)
        {
            // The window has not been created yet; the constructor already loaded current state.
            return;
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }
        else
        {
            action();
        }
    }

    private void Guarded(string context, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            try
            {
                if (!IsDisposed) SetStatus($"{context}: {ex.Message}", UiTheme.DangerText);
            }
            catch
            {
                // Never let a background event bring the UI down.
            }
        }
    }

    private void Application_ApplicationExit(object? sender, EventArgs e) => CleanupForExit();

    // ------------------------------------------------------------------ tray actions

    private async Task ArmListeningFromTrayAsync()
    {
        try
        {
            await _controller.ArmListeningAsync();
        }
        catch (Exception ex)
        {
            ShowBalloon("IRON-Man-Env", "Could not start listening: " + ex.Message, ToolTipIcon.Error);
        }

        if (!IsDisposed && !_cleanedUp) UpdateHeader();
    }

    private void CancelListeningFromTray()
    {
        try
        {
            _controller.CancelListening();
        }
        catch (Exception ex)
        {
            ShowBalloon("IRON-Man-Env", "Could not cancel listening: " + ex.Message, ToolTipIcon.Error);
        }

        if (!IsDisposed && !_cleanedUp) UpdateHeader();
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_cleanedUp || IsDisposed || _trayIcon is null) return;
        try
        {
            var text = string.IsNullOrWhiteSpace(message) ? "(no details)" : message.Trim();
            if (text.Length > 250) text = text[..249] + "…";
            var caption = string.IsNullOrWhiteSpace(title) ? "IRON-Man-Env" : title.Trim();
            if (caption.Length > 60) caption = caption[..60];

            _trayIcon.BalloonTipTitle = caption;
            _trayIcon.BalloonTipText = text;
            _trayIcon.BalloonTipIcon = icon;
            _trayIcon.ShowBalloonTip(4500);
        }
        catch
        {
            // Balloon tips are best-effort and must never disturb listening or editing.
        }
    }

    // ------------------------------------------------------------------ header / status

    private void UpdateHeader()
    {
        if (IsDisposed || _cleanedUp) return;

        var state = _lastKnownState;
        if (!_controller.IsListening && state == ListenerState.Listening)
        {
            // A missed state event (or a failed arm): do not keep claiming the mic is live.
            state = ListenerState.Idle;
        }

        var (stateText, stateColor) = state switch
        {
            ListenerState.Listening => ("Listening", UiTheme.ChipGood),
            ListenerState.Recognizing => ("Recognizing…", UiTheme.ChipWarn),
            _ => ("Idle — mic off", UiTheme.ChipIdle)
        };
        _stateChip.Text = "● " + stateText;
        _stateChip.ForeColor = stateColor;

        var displayCount = GetDisplaysSnapshot().Length;
        _displaysChip.Text = $"Displays: {displayCount}";
        _displaysChip.ForeColor = displayCount > 0 ? UiTheme.ChipIdle : UiTheme.ChipWarn;

        var appliedHotkey = _controller.Settings?.Trigger?.Hotkey;
        appliedHotkey = string.IsNullOrWhiteSpace(appliedHotkey) ? "(not set)" : appliedHotkey.Trim();
        _hotkeyChip.Text = "Hotkey: " + appliedHotkey;

        var ready = _controller.IsSpeechModelReady;
        _modelChip.Text = "Speech model: " + (ready ? "ready" : "not ready");
        _modelChip.ForeColor = ready ? UiTheme.ChipGood : UiTheme.ChipWarn;

        var trayText = "IRON-Man-Env — " + StateShortText(state);
        if (_trayIcon is not null)
        {
            _trayIcon.Text = trayText.Length > MaxTrayTextLength ? trayText[..MaxTrayTextLength] : trayText;
        }

        UpdateSettingsSummary();
    }

    private static string StateShortText(ListenerState state) => state switch
    {
        ListenerState.Listening => "Listening",
        ListenerState.Recognizing => "Recognizing",
        _ => "Idle"
    };

    private void SetStatus(string text, Color? color)
    {
        if (IsDisposed) return;
        _statusLabel.Text = text ?? "";
        _statusLabel.ForeColor = color ?? UiTheme.MutedText;
    }

    private void ShowSaveErrors(SaveSettingsResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("The settings were not saved.");
        if (!string.IsNullOrWhiteSpace(result.Message)) sb.AppendLine(result.Message.Trim());

        var count = 0;
        foreach (var error in result.Errors ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(error)) continue;
            sb.AppendLine("• " + error.Trim());
            count++;
        }
        if (count == 0 && string.IsNullOrWhiteSpace(result.Message)) sb.AppendLine("The controller did not report a reason.");

        _errorsBox.Text = sb.ToString().TrimEnd();
        _errorsBox.SelectionStart = 0;
        _errorsBox.SelectionLength = 0;
        _errorsHost.Visible = true;

        SetStatus(count > 0
            ? $"Not saved — {count} issue{(count == 1 ? "" : "s")} to fix. Details are shown above."
            : "Not saved — see the details shown above.", UiTheme.DangerText);
    }

    private void ShowSaveFailure(string detail)
    {
        HideSaveErrors();

        var sb = new StringBuilder();
        sb.AppendLine("The settings were not saved.");
        sb.AppendLine(string.IsNullOrWhiteSpace(detail) ? "The save did not complete." : detail.Trim());
        _errorsBox.Text = sb.ToString().TrimEnd();
        _errorsHost.Visible = true;

        SetStatus("Not saved — see the details shown above.", UiTheme.DangerText);
    }

    private void HideSaveErrors()
    {
        _errorsHost.Visible = false;
        _errorsBox.Text = "";
    }

    private void UpdateSaveButtons()
    {
        if (_saveButton is null || _saveButton.IsDisposed) return;
        _saveButton.Enabled = !_isSaving && !_cleanedUp;
        _discardButton.Enabled = !_isSaving && !_cleanedUp;
    }

    // ------------------------------------------------------------------ draft lifecycle / saving

    /// <summary>Runs control mutations without treating them as user edits.</summary>
    private void WithoutEvents(Action action)
    {
        var previous = _loading;
        _loading = true;
        try { action(); }
        finally { _loading = previous; }
    }

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        _draftRevision++;
        if (!_isSaving)
        {
            SetStatus("Unsaved changes — click Save to apply them.", UiTheme.WarningText);
        }
    }

    private async Task SaveAsync()
    {
        if (_isSaving || _cleanedUp || IsDisposed) return;

        _isSaving = true;
        UpdateSaveButtons();
        HideSaveErrors();
        SetStatus("Saving…", null);

        var revisionAtSave = _draftRevision;
        var saved = false;
        SaveSettingsResult? result = null;
        string? failure = null;

        try
        {
            // Hand the controller an independent snapshot so later edits cannot alias its state.
            var snapshot = _draft.DeepClone();
            result = await _controller.SaveSettingsAsync(snapshot);
            saved = true;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        finally
        {
            _isSaving = false;
        }

        if (IsDisposed || _cleanedUp) return;
        UpdateSaveButtons();

        if (!saved || result is null)
        {
            ShowSaveFailure(failure ?? "The controller did not return a result.");
            return;
        }

        if (!result.Success)
        {
            ShowSaveErrors(result);
            UpdateHeader();
            return;
        }

        HideSaveErrors();
        UpdateHeader();

        if (_draftRevision == revisionAtSave)
        {
            // Reload the clone from the controller's applied settings (normalized/validated version).
            ReloadDraftFromController();
            SetStatus(string.IsNullOrWhiteSpace(result.Message) ? "All changes saved." : result.Message.Trim(),
                UiTheme.SuccessText);
        }
        else
        {
            // The user kept editing while the save was running; keep those edits and let them save again.
            _dirty = true;
            SetStatus("Saved the earlier snapshot, but there are newer unsaved edits — click Save again.", UiTheme.WarningText);
        }

        ProcessDeferredExternalChanges();
    }

    private void DiscardChanges()
    {
        if (_isSaving || _cleanedUp) return;
        if (!_dirty)
        {
            SetStatus("There are no unsaved changes to discard.", null);
            return;
        }

        if (ReloadDraftFromController())
        {
            SetStatus("Changes discarded — the saved settings were reloaded.", null);
        }
    }

    private bool ReloadDraftFromController()
    {
        AppSettings? clone;
        try
        {
            clone = _controller.Settings.DeepClone();
        }
        catch (Exception ex)
        {
            SetStatus("Could not reload the saved settings: " + ex.Message, UiTheme.DangerText);
            return false;
        }

        if (clone is null) return false;
        NormalizeDraft(clone);
        _draft = clone;
        _dirty = false;
        _draftRevision = 0;
        _pendingExternalReload = false;
        EnsureSelections();
        HideSaveErrors();
        RefreshAllFromDraft();
        UpdateHeader();
        return true;
    }

    private void ProcessDeferredExternalChanges()
    {
        if (_cleanedUp || IsDisposed || _modalDepth > 0 || _isSaving || !_pendingExternalReload) return;
        _pendingExternalReload = false;

        if (_dirty)
        {
            SetStatus(
                "Settings were changed outside this window. Your unsaved edits are kept — Save overwrites them, or Discard changes reloads the saved settings.",
                UiTheme.WarningText);
            return;
        }

        if (ReloadDraftFromController())
        {
            SetStatus("Settings were changed outside this window and have been reloaded.", null);
        }
    }

    /// <summary>Runs a modal dialog while deferring external draft swaps until it closes.</summary>
    private T RunModal<T>(Func<T> show)
    {
        _modalDepth++;
        try
        {
            return show();
        }
        finally
        {
            _modalDepth--;
            if (_modalDepth == 0 && !IsDisposed) ProcessDeferredExternalChanges();
        }
    }

    private void RefreshAllFromDraft()
    {
        WithoutEvents(() =>
        {
            _envList.BeginUpdate();
            try
            {
                _envList.Items.Clear();
                foreach (var env in _draft.Environments) _envList.Items.Add(new EnvironmentListItem(env));
                _envList.SelectedIndex = _draft.Environments.FindIndex(e => e.Id == _selectedEnvId);
            }
            finally
            {
                _envList.EndUpdate();
            }

            _quickTargetsList.BeginUpdate();
            try
            {
                _quickTargetsList.Items.Clear();
                foreach (var target in _draft.QuickTargets) _quickTargetsList.Items.Add(new QuickTargetListItem(target));
                _quickTargetsList.SelectedIndex = _draft.QuickTargets.FindIndex(q => q.Id == _selectedQuickId);
            }
            finally
            {
                _quickTargetsList.EndUpdate();
            }
        });

        RefreshEnvironmentEditor();
        RefreshQuickTargetEditor();
        LoadSettingsFields();
        UpdateSaveButtons();
    }

    private void RefreshDisplaysUi()
    {
        // Rebuild every display-dependent view without touching the draft placements.
        RefreshLayoutUi();
        UpdateSettingsSummary();
    }

    /// <summary>A stable snapshot of the controller's current display list (never live-mutated).</summary>
    private DisplayInfo[] GetDisplaysSnapshot()
    {
        try
        {
            var displays = _controller.Displays;
            return displays is null ? Array.Empty<DisplayInfo>() : displays.ToArray();
        }
        catch
        {
            return Array.Empty<DisplayInfo>();
        }
    }

    // ------------------------------------------------------------------ selection helpers

    private EnvironmentProfile? SelectedEnvironment =>
        _selectedEnvId is null
            ? null
            : _draft.Environments.FirstOrDefault(e => string.Equals(e.Id, _selectedEnvId, StringComparison.Ordinal));

    private QuickTarget? SelectedQuickTarget =>
        _selectedQuickId is null
            ? null
            : _draft.QuickTargets.FirstOrDefault(q => string.Equals(q.Id, _selectedQuickId, StringComparison.Ordinal));

    private EnvironmentAction? SelectedAction =>
        SelectedEnvironment?.Actions.FirstOrDefault(a => string.Equals(a.Id, _selectedActionId, StringComparison.Ordinal));

    private void EnsureSelections()
    {
        if (_selectedEnvId is null || !_draft.Environments.Any(e => string.Equals(e.Id, _selectedEnvId, StringComparison.Ordinal)))
        {
            _selectedEnvId = _draft.Environments.FirstOrDefault()?.Id;
        }

        var env = SelectedEnvironment;
        if (env is null)
        {
            _selectedActionId = null;
        }
        else if (_selectedActionId is null || !env.Actions.Any(a => string.Equals(a.Id, _selectedActionId, StringComparison.Ordinal)))
        {
            _selectedActionId = env.Actions.FirstOrDefault()?.Id;
        }

        if (_selectedQuickId is null || !_draft.QuickTargets.Any(q => string.Equals(q.Id, _selectedQuickId, StringComparison.Ordinal)))
        {
            _selectedQuickId = _draft.QuickTargets.FirstOrDefault()?.Id;
        }
    }

    // ------------------------------------------------------------------ cloning / normalization

    private static AppSettings? TryCloneSettings(AppSettings? settings)
    {
        if (settings is null) return null;
        try { return settings.DeepClone(); }
        catch { return null; }
    }

    /// <summary>
    /// Defensive copy normalization for the draft (the controller/store normally does this already):
    /// no null collections/strings, missing IDs generated. Present values are never rewritten.
    /// </summary>
    private static void NormalizeDraft(AppSettings draft)
    {
        draft.Trigger ??= new TriggerSettings();
        var trigger = draft.Trigger;
        trigger.Hotkey ??= "Ctrl+Alt+Space";
        trigger.WhisperLanguage ??= "auto";
        trigger.WhisperModelPath ??= "";

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (draft.DisplayLabels is not null)
        {
            foreach (var pair in draft.DisplayLabels)
            {
                if (pair.Key is null) continue;
                labels[pair.Key] = pair.Value ?? "";
            }
        }
        draft.DisplayLabels = labels;

        var targets = new List<QuickTarget>();
        if (draft.QuickTargets is not null)
        {
            foreach (var target in draft.QuickTargets)
            {
                if (target is null) continue;
                if (string.IsNullOrWhiteSpace(target.Id)) target.Id = Guid.NewGuid().ToString("N");
                target.Name ??= "";
                target.TargetPath ??= "";
                target.Arguments ??= "";
                target.WorkingDirectory ??= "";
                target.VoicePhrases ??= new List<string>();
                target.VoicePhrases.RemoveAll(static p => p is null);
                targets.Add(target);
            }
        }
        draft.QuickTargets = targets;

        var environments = new List<EnvironmentProfile>();
        if (draft.Environments is not null)
        {
            foreach (var env in draft.Environments)
            {
                if (env is null) continue;
                if (string.IsNullOrWhiteSpace(env.Id)) env.Id = Guid.NewGuid().ToString("N");
                env.Name ??= "";
                env.Notes ??= "";
                env.VoicePhrases ??= new List<string>();
                env.VoicePhrases.RemoveAll(static p => p is null);

                var actions = new List<EnvironmentAction>();
                if (env.Actions is not null)
                {
                    foreach (var action in env.Actions)
                    {
                        if (action is null) continue;
                        if (string.IsNullOrWhiteSpace(action.Id)) action.Id = Guid.NewGuid().ToString("N");
                        action.Name ??= "";
                        action.Target ??= "";
                        action.Arguments ??= "";
                        action.WorkingDirectory ??= "";
                        action.Notes ??= "";
                        if (action.Placement is { } placement) placement.DisplayId ??= "";
                        actions.Add(action);
                    }
                }
                env.Actions = actions;
                environments.Add(env);
            }
        }
        draft.Environments = environments;
    }

    // ------------------------------------------------------------------ window lifecycle

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            // Fit a smaller screen; all pages scroll internally if this makes the window short.
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width || Height > area.Height)
            {
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            }
        }
        catch
        {
            // Screen lookup is best effort only.
        }
        UpdateHeader();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_firstShown)
        {
            _firstShown = true;
            _tabs.SelectedTab = _settingsPage; // first show opens the Settings page
        }
        UpdateHeader();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized || !Visible || _exiting || IsDisposed) return;

        // Hide to the tray after the resize settles (never terminate on minimize).
        if (IsHandleCreated)
        {
            try { BeginInvoke(new Action(HideMinimizedToTray)); }
            catch (InvalidOperationException) { }
        }
    }

    private void HideMinimizedToTray()
    {
        if (_exiting || IsDisposed || !Visible || WindowState != FormWindowState.Minimized) return;
        HideToTray();
    }

    private void HideToTray()
    {
        if (IsDisposed || !Visible) return;
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        ShowBalloon("IRON-Man-Env is still running",
            "Use the tray icon to open this window, listen now, cancel listening, or exit.", ToolTipIcon.Info);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // X (user close) hides to the tray. Real exits (tray Exit, controller RequestExit +
        // Application.Exit, Windows shutdown, Task Manager) are allowed to close the form.
        var realExit = _exiting ||
                       e.CloseReason is CloseReason.ApplicationExitCall or CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing;
        if (!realExit)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _exiting = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        CleanupForExit();
    }

    private void CleanupForExit()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;

        try { UnhookControllerEvents(); } catch { /* best effort */ }
        try
        {
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }
        catch { /* best effort */ }
        try { _trayMenu?.Dispose(); } catch { /* best effort */ }
        try { _toolTip?.Dispose(); } catch { /* best effort */ }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) CleanupForExit();
        base.Dispose(disposing);
    }

    // Item wrappers so lists show live, human-friendly names and can map back to draft objects.
    private sealed class EnvironmentListItem
    {
        public EnvironmentListItem(EnvironmentProfile value) => Value = value;
        public EnvironmentProfile Value { get; }
        public override string ToString() => string.IsNullOrWhiteSpace(Value.Name) ? "(unnamed environment)" : Value.Name;
    }

    private sealed class QuickTargetListItem
    {
        public QuickTargetListItem(QuickTarget value) => Value = value;
        public QuickTarget Value { get; }
        public override string ToString() => string.IsNullOrWhiteSpace(Value.Name) ? "(unnamed quick target)" : Value.Name;
    }
}
