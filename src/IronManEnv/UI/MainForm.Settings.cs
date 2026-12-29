using System.Drawing;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

public partial class MainForm
{
    private TextBox _hotkeyBox = null!;
    private NumericUpDown _armedTimeoutNumeric = null!;
    private NumericUpDown _clapFinalizeNumeric = null!;
    private NumericUpDown _clapMinIntervalNumeric = null!;
    private NumericUpDown _clapSensitivityNumeric = null!;
    private NumericUpDown _speechEndSilenceNumeric = null!;
    private NumericUpDown _speechMinDurationNumeric = null!;
    private ComboBox _whisperLanguageCombo = null!;
    private TextBox _whisperModelPathBox = null!;
    private Button _browseWhisperModelButton = null!;
    private Button _clearWhisperModelButton = null!;
    private TextBox _modelDirectoryBox = null!;
    private TextBox _dataDirectoryBox = null!;
    private TextBox _displaysSummaryBox = null!;
    private Button _ensureModelButton = null!;
    private Button _refreshDisplaysButton = null!;
    private ProgressBar _modelProgressBar = null!;
    private Label _modelPercentLabel = null!;
    private Label _modelResultLabel = null!;
    private bool _ensuringModel;

    private static readonly string[] WhisperLanguageSuggestions =
    {
        "auto", "en", "ar", "fr", "de", "es", "it", "pt", "ru", "zh", "ja", "ko", "tr", "hi",
        "nl", "pl", "uk", "sv", "he", "id", "vi", "th"
    };

    private TabPage BuildSettingsPage()
    {
        var tab = new TabPage("Settings")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(10, 8, 10, 8)
        };

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.PageBackground };
        var grid = GridLayout.CreateFormGrid();

        // ---------------- Triggers ----------------
        GridLayout.AddHeading(grid, "Triggers", 11f);

        _hotkeyBox = new TextBox
        {
            PlaceholderText = "Ctrl+Alt+Space",
            AccessibleName = "Global shortcut"
        };
        _hotkeyBox.TextChanged += HotkeyBox_TextChanged;
        GridLayout.AddRow(grid, "Global shortcut", _hotkeyBox);
        GridLayout.AddNote(grid,
            "Example: Ctrl+Alt+Space. The microphone is opened only after this global shortcut, while the app is listening.");

        _armedTimeoutNumeric = MakeSettingNumeric(2_000M, 60_000M, 500M, 0, "Listening timeout in milliseconds");
        _clapFinalizeNumeric = MakeSettingNumeric(250M, 3_000M, 50M, 0, "Clap finish delay in milliseconds");
        _clapMinIntervalNumeric = MakeSettingNumeric(80M, 600M, 10M, 0, "Minimum gap between claps in milliseconds");
        _clapSensitivityNumeric = MakeSettingNumeric(0.05M, 1.00M, 0.05M, 2, "Clap sensitivity, from 0.05 to 1.00");
        _speechEndSilenceNumeric = MakeSettingNumeric(250M, 3_000M, 50M, 0, "Speech end silence in milliseconds");
        _speechMinDurationNumeric = MakeSettingNumeric(50M, 1_500M, 10M, 0, "Minimum speech duration in milliseconds");

        foreach (var numeric in new[]
                 {
                     _armedTimeoutNumeric, _clapFinalizeNumeric, _clapMinIntervalNumeric,
                     _clapSensitivityNumeric, _speechEndSilenceNumeric, _speechMinDurationNumeric
                 })
        {
            numeric.ValueChanged += TriggerNumeric_ValueChanged;
        }

        GridLayout.AddRow(grid, "Listening timeout (ms)", _armedTimeoutNumeric);
        GridLayout.AddRow(grid, "Clap finish delay (ms)", _clapFinalizeNumeric);
        GridLayout.AddRow(grid, "Minimum gap between claps (ms)", _clapMinIntervalNumeric);
        GridLayout.AddRow(grid, "Clap sensitivity (0.05–1.00)", _clapSensitivityNumeric);
        GridLayout.AddNote(grid,
            "Higher clap sensitivity reacts to softer sounds; lower it if background noise triggers false claps. " +
            "The finish delay is how long claps are collected, and the minimum gap filters echoes.");
        GridLayout.AddRow(grid, "Speech end silence (ms)", _speechEndSilenceNumeric);
        GridLayout.AddRow(grid, "Minimum speech duration (ms)", _speechMinDurationNumeric);
        GridLayout.AddNote(grid, "These ranges match the controller's trigger validation; out-of-range saves are rejected.");

        // ---------------- Speech & local model ----------------
        GridLayout.AddHeading(grid, "Speech & local model", 11f);

        _whisperLanguageCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems,
            AccessibleName = "Speech language"
        };
        _whisperLanguageCombo.Items.AddRange(WhisperLanguageSuggestions.Cast<object>().ToArray());
        _whisperLanguageCombo.TextChanged += WhisperLanguageCombo_TextChanged;
        GridLayout.AddRow(grid, "Speech language", _whisperLanguageCombo);
        GridLayout.AddNote(grid,
            "\"auto\" lets Whisper detect the language. Use codes such as en (English) or ar (Arabic); any Whisper language code can be typed.");

        _whisperModelPathBox = new TextBox
        {
            PlaceholderText = "Optional override — leave empty to use the model folder below",
            AccessibleName = "Local speech model override path"
        };
        _whisperModelPathBox.TextChanged += WhisperModelPathBox_TextChanged;

        _browseWhisperModelButton = MakeSmallButton("Browse…", "Browse for a local Whisper model file");
        _browseWhisperModelButton.Margin = new Padding(2, 0, 2, 0);
        _browseWhisperModelButton.Click += (_, _) => BrowseWhisperModel();
        _clearWhisperModelButton = MakeSmallButton("Clear", "Clear the model override path");
        _clearWhisperModelButton.Margin = new Padding(2, 0, 0, 0);
        _clearWhisperModelButton.Click += (_, _) => _whisperModelPathBox.Text = "";

        var modelButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        modelButtons.Controls.Add(_browseWhisperModelButton);
        modelButtons.Controls.Add(_clearWhisperModelButton);

        GridLayout.AddRow(grid, "Model override", _whisperModelPathBox, modelButtons);

        _modelDirectoryBox = new TextBox
        {
            ReadOnly = true,
            BackColor = SystemColors.Control,
            AccessibleName = "Resolved model folder",
            TabStop = true
        };
        GridLayout.AddRow(grid, "Model folder", _modelDirectoryBox);

        _dataDirectoryBox = new TextBox
        {
            ReadOnly = true,
            BackColor = SystemColors.Control,
            AccessibleName = "Settings folder",
            TabStop = true
        };

        _ensureModelButton = new Button
        {
            Text = "Download / prepare local model",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(220, 32),
            UseVisualStyleBackColor = true,
            AccessibleName = "Download or prepare the local speech model",
            Margin = new Padding(0, 0, 8, 0)
        };
        _ensureModelButton.Click += async (_, _) => await EnsureSpeechModelAsync();

        _modelProgressBar = new ProgressBar
        {
            Dock = DockStyle.Fill,
            Height = 22,
            Minimum = 0,
            Maximum = 100,
            Style = ProgressBarStyle.Marquee,
            Visible = false,
            AccessibleName = "Speech model preparation progress",
            Margin = new Padding(0, 4, 8, 4)
        };
        _modelPercentLabel = new Label
        {
            AutoSize = true,
            Text = "",
            UseMnemonic = false,
            ForeColor = UiTheme.MutedText,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0),
            Visible = false
        };

        var ensureRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        ensureRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ensureRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        ensureRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ensureRow.Controls.Add(_ensureModelButton, 0, 0);
        ensureRow.Controls.Add(_modelProgressBar, 1, 0);
        ensureRow.Controls.Add(_modelPercentLabel, 2, 0);
        GridLayout.AddWide(grid, ensureRow, 8f, 4f);

        _modelResultLabel = GridLayout.MakeWrappingLabel();
        _modelResultLabel.ForeColor = UiTheme.MutedText;
        GridLayout.AddWrappingLabel(grid, _modelResultLabel, 2f, 2f);

        GridLayout.AddNote(grid,
            "The local speech model may be large (hundreds of MB). It is never downloaded automatically — " +
            "clicking the button above asks the controller to download/prepare it into the model folder. " +
            "The model override, when set, is passed through to the controller.");

        // ---------------- Displays ----------------
        GridLayout.AddHeading(grid, "Displays", 11f);

        _displaysSummaryBox = new TextBox
        {
            ReadOnly = true,
            BackColor = SystemColors.Control,
            AccessibleName = "Connected displays summary",
            TabStop = true
        };
        _refreshDisplaysButton = MakeSmallButton("Refresh displays", "Refresh connected displays");
        _refreshDisplaysButton.Click += (_, _) => RefreshDisplaysNow();
        GridLayout.AddRow(grid, "Connected displays", _displaysSummaryBox, _refreshDisplaysButton);
        GridLayout.AddNote(grid,
            "Refresh after connecting, disconnecting, or rearranging monitors. Placements are mapped by display ID, " +
            "so windows on a disconnected display are flagged on the Layout tab instead of being rewritten.");

        // ---------------- Storage ----------------
        GridLayout.AddHeading(grid, "Storage", 11f);

        GridLayout.AddRow(grid, "Settings folder", _dataDirectoryBox);
        GridLayout.AddNote(grid,
            "Environments, quick targets, triggers, and layouts are stored locally in this folder. " +
            "Nothing is written until you click Save. There are no preset environments or layouts.",
            topMargin: 4f);

        scroll.Controls.Add(grid);
        tab.Controls.Add(scroll);
        return tab;
    }

    private static NumericUpDown MakeSettingNumeric(decimal minimum, decimal maximum, decimal increment, int decimalPlaces, string accessibleName) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Increment = increment,
        DecimalPlaces = decimalPlaces,
        Width = 124,
        TextAlign = HorizontalAlignment.Right,
        AccessibleName = accessibleName,
        Margin = new Padding(3, 2, 3, 4)
    };

    // ------------------------------------------------------------------ load / summary

    private void LoadSettingsFields()
    {
        WithoutEvents(() =>
        {
            var trigger = _draft.Trigger;

            _hotkeyBox.Text = trigger.Hotkey ?? "";
            SetNumericClamped(_armedTimeoutNumeric, trigger.ArmedTimeoutMs);
            SetNumericClamped(_clapFinalizeNumeric, trigger.ClapFinalizeDelayMs);
            SetNumericClamped(_clapMinIntervalNumeric, trigger.ClapMinIntervalMs);
            SetNumericClamped(_clapSensitivityNumeric, double.IsFinite(trigger.ClapSensitivity) ? trigger.ClapSensitivity : 0.6);
            SetNumericClamped(_speechEndSilenceNumeric, trigger.SpeechEndSilenceMs);
            SetNumericClamped(_speechMinDurationNumeric, trigger.SpeechMinDurationMs);

            _whisperLanguageCombo.Text = trigger.WhisperLanguage ?? "auto";
            _whisperModelPathBox.Text = trigger.WhisperModelPath ?? "";

            _modelDirectoryBox.Text = SafeModelDirectory();
            _dataDirectoryBox.Text = SafeDataDirectory();
        });

        UpdateSettingsSummary();
    }

    private static void SetNumericClamped(NumericUpDown numeric, int value)
    {
        var clamped = Math.Clamp((decimal)value, numeric.Minimum, numeric.Maximum);
        numeric.Value = clamped;
    }

    private static void SetNumericClamped(NumericUpDown numeric, double value)
    {
        var asDecimal = double.IsFinite(value) ? (decimal)Math.Clamp(value, -1_000_000_000.0, 1_000_000_000.0) : numeric.Minimum;
        numeric.Value = Math.Clamp(asDecimal, numeric.Minimum, numeric.Maximum);
    }

    private string SafeModelDirectory()
    {
        try { return _controller.ModelDirectory ?? ""; }
        catch { return ""; }
    }

    private string SafeDataDirectory()
    {
        try { return _controller.DataDirectory ?? ""; }
        catch { return ""; }
    }

    /// <summary>Refreshes read-only path/count summaries from the controller. Called from UpdateHeader.</summary>
    private void UpdateSettingsSummary()
    {
        if (_modelDirectoryBox is null || _modelDirectoryBox.IsDisposed) return;

        var modelDirectory = SafeModelDirectory();
        if (!string.Equals(_modelDirectoryBox.Text, modelDirectory, StringComparison.Ordinal))
        {
            _modelDirectoryBox.Text = modelDirectory;
        }

        var dataDirectory = SafeDataDirectory();
        if (!string.Equals(_dataDirectoryBox.Text, dataDirectory, StringComparison.Ordinal))
        {
            _dataDirectoryBox.Text = dataDirectory;
        }

        var displays = GetDisplaysSnapshot();
        string summary;
        if (displays.Length == 0)
        {
            summary = "No displays detected — connect one, then click Refresh displays.";
        }
        else
        {
            summary = displays.Length + (displays.Length == 1 ? " display: " : " displays: ") +
                      string.Join(", ", displays.Select((d, i) => LayoutGeometry.GetDisplayTitle(d, i)));
        }

        if (!string.Equals(_displaysSummaryBox.Text, summary, StringComparison.Ordinal))
        {
            _displaysSummaryBox.Text = summary;
        }
    }

    // ------------------------------------------------------------------ trigger field handlers

    private void HotkeyBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _draft.Trigger.Hotkey = _hotkeyBox.Text;
        MarkDirty();
    }

    private void TriggerNumeric_ValueChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var trigger = _draft.Trigger;

        if (ReferenceEquals(sender, _armedTimeoutNumeric))
            trigger.ArmedTimeoutMs = (int)_armedTimeoutNumeric.Value;
        else if (ReferenceEquals(sender, _clapFinalizeNumeric))
            trigger.ClapFinalizeDelayMs = (int)_clapFinalizeNumeric.Value;
        else if (ReferenceEquals(sender, _clapMinIntervalNumeric))
            trigger.ClapMinIntervalMs = (int)_clapMinIntervalNumeric.Value;
        else if (ReferenceEquals(sender, _clapSensitivityNumeric))
            trigger.ClapSensitivity = (double)_clapSensitivityNumeric.Value;
        else if (ReferenceEquals(sender, _speechEndSilenceNumeric))
            trigger.SpeechEndSilenceMs = (int)_speechEndSilenceNumeric.Value;
        else if (ReferenceEquals(sender, _speechMinDurationNumeric))
            trigger.SpeechMinDurationMs = (int)_speechMinDurationNumeric.Value;
        else
            return;

        MarkDirty();
    }

    private void WhisperLanguageCombo_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _draft.Trigger.WhisperLanguage = _whisperLanguageCombo.Text.Trim();
        MarkDirty();
    }

    private void WhisperModelPathBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _draft.Trigger.WhisperModelPath = _whisperModelPathBox.Text;
        MarkDirty();
    }

    private void BrowseWhisperModel()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose a local Whisper model (.bin)",
            Filter = "Whisper model files (*.bin)|*.bin|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true
        };

        var current = _whisperModelPathBox.Text.Trim().Trim('"');
        if (current.Length > 0)
        {
            var directory = Path.GetDirectoryName(current);
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)) dialog.InitialDirectory = directory;
            if (File.Exists(current)) dialog.FileName = Path.GetFileName(current);
        }
        else
        {
            var modelDirectory = SafeModelDirectory();
            if (!string.IsNullOrWhiteSpace(modelDirectory) && Directory.Exists(modelDirectory))
            {
                dialog.InitialDirectory = modelDirectory;
            }
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _whisperModelPathBox.Text = dialog.FileName;
        }
    }

    // ------------------------------------------------------------------ model preparation

    private async Task EnsureSpeechModelAsync()
    {
        if (_ensuringModel || _cleanedUp || IsDisposed) return;

        _ensuringModel = true;
        _ensureModelButton.Enabled = false;
        _modelProgressBar.Style = ProgressBarStyle.Marquee;
        _modelProgressBar.Value = 0;
        _modelProgressBar.Visible = true;
        _modelPercentLabel.Text = "";
        _modelPercentLabel.Visible = true;
        _modelResultLabel.ForeColor = UiTheme.MutedText;
        _modelResultLabel.Text = "Preparing the local speech model…";

        var progress = new Progress<double>(ReportModelProgress);

        try
        {
            var ready = await _controller.EnsureSpeechModelAsync(progress);
            if (IsDisposed || _cleanedUp) return;

            if (ready)
            {
                _modelResultLabel.ForeColor = UiTheme.SuccessText;
                _modelResultLabel.Text = "Speech model is ready.";
            }
            else
            {
                _modelResultLabel.ForeColor = UiTheme.DangerText;
                _modelResultLabel.Text =
                    "The speech model is not ready yet. Check the model path or your internet connection, then try again.";
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !_cleanedUp)
            {
                _modelResultLabel.ForeColor = UiTheme.DangerText;
                _modelResultLabel.Text = "Could not prepare the speech model: " + ex.Message;
            }
        }
        finally
        {
            if (!IsDisposed && !_cleanedUp)
            {
                _ensuringModel = false;
                _ensureModelButton.Enabled = true;
                _modelProgressBar.Visible = false;
                _modelPercentLabel.Visible = false;
                _modelPercentLabel.Text = "";
                UpdateHeader();
            }
        }
    }

    private void ReportModelProgress(double reported)
    {
        if (IsDisposed || _cleanedUp || !_ensuringModel) return;

        var percent = ProgressMath.ToPercent(reported);
        _modelProgressBar.Style = ProgressBarStyle.Continuous;
        _modelProgressBar.Value = Math.Clamp(percent, _modelProgressBar.Minimum, _modelProgressBar.Maximum);
        _modelPercentLabel.Text = percent + "%";
        _modelResultLabel.Text = "Preparing the local speech model… " + percent + "%";
    }

    // ------------------------------------------------------------------ displays

    private void RefreshDisplaysNow()
    {
        try
        {
            _controller.RefreshDisplays();
        }
        catch (Exception ex)
        {
            SetStatus("Could not refresh displays: " + ex.Message, UiTheme.DangerText);
            return;
        }

        // DisplaysChanged normally refreshes everything asynchronously; do it immediately too.
        RefreshDisplaysUi();
        UpdateHeader();
    }
}
