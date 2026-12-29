using System.Drawing;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

/// <summary>
/// Add/edit dialog for one environment action. It edits a private clone and returns it on OK;
/// Cancel leaves the caller's action untouched. The dialog deliberately allows drafts with
/// missing fields — the central validation runs when the main window saves.
/// </summary>
internal sealed class ActionDialog : Form
{
    private sealed record KindItem(ActionKind Kind, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record IfRunningItem(ExistingWindowBehavior Behavior, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly EnvironmentAction _working;
    private readonly IReadOnlyList<DisplayInfo> _displays;
    private WindowPlacement? _rememberedPlacement;
    private bool _loading;

    private readonly TextBox _nameBox = new() { PlaceholderText = "e.g. Chrome — main window" };
    private readonly ComboBox _kindCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 12 };
    private readonly TextBox _targetBox = new() { PlaceholderText = "Path, URL, or command" };
    private readonly Button _browseTargetButton = new() { Text = "Browse…" };
    private readonly Label _targetHint = GridLayout.MakeWrappingLabel();
    private readonly TextBox _argumentsBox = new() { PlaceholderText = "Optional" };
    private readonly TextBox _workingDirectoryBox = new() { PlaceholderText = "Optional — defaults to the program's folder" };
    private readonly Button _browseWorkingDirectoryButton = new() { Text = "Browse…" };
    private readonly CheckBox _enabledCheck = new() { Text = "Enabled — run this action when the environment opens", AutoSize = true, UseMnemonic = false };
    private readonly ComboBox _ifRunningCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 10 };
    private readonly Label _ifRunningHint = GridLayout.MakeWrappingLabel();
    private readonly CheckBox _includeLayoutCheck = new() { Text = "Include in layout (window placement)", AutoSize = true, UseMnemonic = false };
    private readonly Label _includeLayoutHint = GridLayout.MakeWrappingLabel();
    private readonly CheckBox _runHiddenCheck = new() { Text = "Run hidden (no console window)", AutoSize = true, UseMnemonic = false };
    private readonly CheckBox _confirmCheck = new() { Text = "Confirm before running", AutoSize = true, UseMnemonic = false };
    private readonly TextBox _notesBox = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, WordWrap = true };
    private readonly Button _okButton = new() { Text = "OK" };
    private readonly Button _cancelButton = new() { Text = "Cancel", DialogResult = DialogResult.Cancel };

    private ActionDialog(EnvironmentAction action, IReadOnlyList<DisplayInfo> displays)
    {
        _working = CloneAction(action);
        _displays = displays ?? Array.Empty<DisplayInfo>();
        _rememberedPlacement = _working.Placement is null ? null : CopyPlacement(_working.Placement);

        AutoScaleDimensions = new SizeF(8F, 20F);
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9F);
        Text = "Edit action";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(700, 660);
        MinimumSize = new Size(580, 520);
        BackColor = SystemColors.Control;

        BuildLayout();
        LoadFields();

        _kindCombo.SelectedIndexChanged += KindCombo_SelectedIndexChanged;
        _ifRunningCombo.SelectedIndexChanged += IfRunningCombo_SelectedIndexChanged;
        _includeLayoutCheck.CheckedChanged += IncludeLayoutCheck_CheckedChanged;
        _browseTargetButton.Click += BrowseTargetButton_Click;
        _browseWorkingDirectoryButton.Click += BrowseWorkingDirectoryButton_Click;
        _okButton.Click += OkButton_Click;

        AcceptButton = _okButton;
        CancelButton = _cancelButton;
    }

    /// <summary>Shows the dialog modally. Returns the edited clone on OK, or null on cancel.</summary>
    public static EnvironmentAction? Edit(IWin32Window owner, EnvironmentAction action, IReadOnlyList<DisplayInfo>? displays)
    {
        using var dialog = new ActionDialog(action, displays ?? Array.Empty<DisplayInfo>());
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._working : null;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            // Keep the dialog on a smaller or high-DPI screen; the field grid scrolls.
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width) Width = area.Width;
            if (Height > area.Height) Height = area.Height;
        }
        catch
        {
            // Best effort only.
        }
    }

    private void BuildLayout()
    {
        FormBorderStyle = FormBorderStyle.Sizable;

        foreach (var kind in Enum.GetValues<ActionKind>())
        {
            _kindCombo.Items.Add(new KindItem(kind, ActionKindText.Label(kind)));
        }
        foreach (var behavior in Enum.GetValues<ExistingWindowBehavior>())
        {
            _ifRunningCombo.Items.Add(new IfRunningItem(behavior, ActionKindText.ExistingWindowLabel(behavior)));
        }

        _notesBox.PlaceholderText = "Anything worth remembering about this action";

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(12, 12, 12, 10)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var grid = GridLayout.CreateFormGrid();

        GridLayout.AddRow(grid, "Name", _nameBox);
        GridLayout.AddRow(grid, "Kind", _kindCombo);
        GridLayout.AddRow(grid, "Target", _targetBox, _browseTargetButton);
        GridLayout.AddWrappingLabel(grid, _targetHint, 0f, 4f);
        GridLayout.AddRow(grid, "Arguments", _argumentsBox);
        GridLayout.AddRow(grid, "Working folder", _workingDirectoryBox, _browseWorkingDirectoryButton);
        GridLayout.AddWide(grid, _enabledCheck, 8f, 2f);
        GridLayout.AddRow(grid, "If already running", _ifRunningCombo);
        GridLayout.AddWrappingLabel(grid, _ifRunningHint, 0f, 2f);
        GridLayout.AddWide(grid, _includeLayoutCheck, 8f, 1f);
        GridLayout.AddWrappingLabel(grid, _includeLayoutHint, 0f, 2f);
        GridLayout.AddWide(grid, _runHiddenCheck, 6f, 1f);
        GridLayout.AddWide(grid, _confirmCheck, 2f, 2f);
        GridLayout.AddRow(grid, "Notes", _notesBox, height: 82f);
        GridLayout.AddNote(grid,
            "Drafts are allowed here. Missing or invalid fields are reported when you click Save on the main window.",
            topMargin: 6f);

        scroll.Controls.Add(grid);
        root.Controls.Add(scroll, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Margin = new Padding(0, 10, 0, 0)
        };
        foreach (var button in new[] { _okButton, _cancelButton })
        {
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(88, 30);
            buttons.Controls.Add(button);
        }
        root.Controls.Add(buttons, 0, 1);
        Controls.Add(root);
    }

    private void LoadFields()
    {
        _loading = true;
        try
        {
            _nameBox.Text = _working.Name;
            SelectKind(_working.Kind);
            _targetBox.Text = _working.Target;
            _argumentsBox.Text = _working.Arguments;
            _workingDirectoryBox.Text = _working.WorkingDirectory;
            _enabledCheck.Checked = _working.Enabled;
            SelectIfRunning(_working.IfRunning);
            _includeLayoutCheck.Checked = _working.Placement is not null;
            _runHiddenCheck.Checked = _working.RunHidden;
            _confirmCheck.Checked = _working.ConfirmBeforeRun;
            _notesBox.Text = _working.Notes;
        }
        finally
        {
            _loading = false;
        }

        ApplyKindRules();
    }

    private void SelectKind(ActionKind kind)
    {
        for (var i = 0; i < _kindCombo.Items.Count; i++)
        {
            if (_kindCombo.Items[i] is KindItem item && item.Kind == kind)
            {
                _kindCombo.SelectedIndex = i;
                return;
            }
        }
        // Unknown enum value from hand-edited data: present the first kind; the user decides.
        if (_kindCombo.Items.Count > 0) _kindCombo.SelectedIndex = 0;
    }

    private void SelectIfRunning(ExistingWindowBehavior behavior)
    {
        for (var i = 0; i < _ifRunningCombo.Items.Count; i++)
        {
            if (_ifRunningCombo.Items[i] is IfRunningItem item && item.Behavior == behavior)
            {
                _ifRunningCombo.SelectedIndex = i;
                return;
            }
        }
        _ifRunningCombo.SelectedIndex = 0;
    }

    private ActionKind SelectedKind()
    {
        if (_kindCombo.SelectedItem is KindItem item) return item.Kind;
        return _kindCombo.Items.Count > 0 && _kindCombo.Items[0] is KindItem first ? first.Kind : ActionKind.Application;
    }

    private ExistingWindowBehavior SelectedIfRunning()
    {
        if (_ifRunningCombo.SelectedItem is IfRunningItem item) return item.Behavior;
        return ExistingWindowBehavior.LaunchNew;
    }

    private bool HasUsableDisplay()
    {
        foreach (var display in _displays)
        {
            if (LayoutGeometry.IsUsable(display)) return true;
        }
        return false;
    }

    private void ApplyKindRules()
    {
        var kind = SelectedKind();
        var supportsPlacement = kind.SupportsWindowPlacement();

        _targetBox.Enabled = kind != ActionKind.Comment;
        var canBrowseTarget = kind is ActionKind.Application or ActionKind.File or ActionKind.Folder
            or ActionKind.PowerShellScript or ActionKind.BatchScript;
        _browseTargetButton.Visible = canBrowseTarget;
        _browseTargetButton.Enabled = canBrowseTarget;

        _argumentsBox.Enabled = kind.SupportsArguments();
        _workingDirectoryBox.Enabled = kind.SupportsWorkingDirectory();
        _browseWorkingDirectoryButton.Visible = kind.SupportsWorkingDirectory();
        _browseWorkingDirectoryButton.Enabled = kind.SupportsWorkingDirectory();

        _ifRunningCombo.Enabled = kind.SupportsIfRunning();
        _runHiddenCheck.Enabled = kind.SupportsHidden();
        _confirmCheck.Enabled = kind != ActionKind.Comment;

        // A placement may be kept while checked (even on a currently missing display), and a new
        // one needs at least one connected display to start from.
        _includeLayoutCheck.Enabled = supportsPlacement && (_includeLayoutCheck.Checked || HasUsableDisplay());

        _targetHint.Text = ActionKindText.TargetHint(kind);
        _ifRunningHint.Text = ActionKindText.ExistingWindowDescription(SelectedIfRunning());

        _includeLayoutHint.Text = !supportsPlacement
            ? "Window placement is only available for Application actions. It will be removed if you click OK."
            : _includeLayoutCheck.Checked
                ? "This window is in the layout. Its starting display is the primary or first connected display; adjust the rectangle on the Layout tab after saving."
                : HasUsableDisplay()
                    ? "The window is not placed or resized. Tick this to add a starting rectangle on the primary/first display; it can be moved and resized on the Layout tab."
                    : "The window is not placed. No connected display is available right now; connect a display and refresh before adding it to the layout.";
    }

    private void KindCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        ApplyKindRules();
    }

    private void IfRunningCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        _ifRunningHint.Text = ActionKindText.ExistingWindowDescription(SelectedIfRunning());
    }

    private void IncludeLayoutCheck_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loading) return;

        if (!_includeLayoutCheck.Checked)
        {
            // The user explicitly removed the placement; forget the rectangle so re-ticking later
            // (in this same dialog session) starts fresh only after they tick it again.
            _rememberedPlacement = null;
        }

        ApplyKindRules();
    }

    private void BrowseTargetButton_Click(object? sender, EventArgs e)
    {
        var kind = SelectedKind();
        if (kind == ActionKind.Folder)
        {
            using var folderDialog = new FolderBrowserDialog
            {
                Description = "Choose the folder to open",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true
            };
            var current = _targetBox.Text.Trim();
            if (current.Length > 0 && Directory.Exists(current)) folderDialog.SelectedPath = current;
            if (folderDialog.ShowDialog(this) == DialogResult.OK)
            {
                ApplyPickedTarget(kind, folderDialog.SelectedPath);
            }
            return;
        }

        var (title, filter) = kind switch
        {
            ActionKind.Application => ("Choose a program", "Programs (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|All files (*.*)|*.*"),
            ActionKind.PowerShellScript => ("Choose a PowerShell script", "PowerShell scripts (*.ps1)|*.ps1|All files (*.*)|*.*"),
            ActionKind.BatchScript => ("Choose a batch script", "Batch scripts (*.bat;*.cmd)|*.bat;*.cmd|All files (*.*)|*.*"),
            _ => ("Choose a file", "All files (*.*)|*.*")
        };

        using var fileDialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true
        };
        var existing = _targetBox.Text.Trim().Trim('"');
        if (existing.Length > 0)
        {
            if (File.Exists(existing))
            {
                fileDialog.InitialDirectory = Path.GetDirectoryName(existing) ?? "";
                fileDialog.FileName = Path.GetFileName(existing);
            }
            else if (Directory.Exists(existing))
            {
                fileDialog.InitialDirectory = existing;
            }
        }
        if (fileDialog.ShowDialog(this) == DialogResult.OK)
        {
            ApplyPickedTarget(kind, fileDialog.FileName);
        }
    }

    private void ApplyPickedTarget(ActionKind kind, string pickedPath)
    {
        _targetBox.Text = pickedPath;

        if (string.IsNullOrWhiteSpace(_nameBox.Text))
        {
            string? suggestedName = null;
            if (kind == ActionKind.Folder)
            {
                var trimmed = pickedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                suggestedName = Path.GetFileName(trimmed);
            }
            else if (kind is ActionKind.Application or ActionKind.File or ActionKind.PowerShellScript or ActionKind.BatchScript)
            {
                suggestedName = Path.GetFileNameWithoutExtension(pickedPath);
            }
            if (!string.IsNullOrWhiteSpace(suggestedName)) _nameBox.Text = suggestedName;
        }

        if (kind.SupportsWorkingDirectory() && string.IsNullOrWhiteSpace(_workingDirectoryBox.Text) &&
            kind is ActionKind.Application or ActionKind.PowerShellScript or ActionKind.BatchScript)
        {
            var directory = Path.GetDirectoryName(pickedPath);
            if (!string.IsNullOrWhiteSpace(directory)) _workingDirectoryBox.Text = directory;
        }
    }

    private void BrowseWorkingDirectoryButton_Click(object? sender, EventArgs e)
    {
        using var folderDialog = new FolderBrowserDialog
        {
            Description = "Choose the working folder",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        var current = _workingDirectoryBox.Text.Trim();
        if (current.Length > 0 && Directory.Exists(current)) folderDialog.SelectedPath = current;
        if (folderDialog.ShowDialog(this) == DialogResult.OK)
        {
            _workingDirectoryBox.Text = folderDialog.SelectedPath;
        }
    }

    private void OkButton_Click(object? sender, EventArgs e)
    {
        var kind = SelectedKind();

        if (kind.SupportsWindowPlacement() && _includeLayoutCheck.Checked && _rememberedPlacement is null)
        {
            var display = LayoutGeometry.PickStartingDisplay(_displays);
            if (display is null)
            {
                MessageBox.Show(this,
                    "No connected display is available, so a window rectangle cannot be created. " +
                    "Connect a display and refresh the display list, or uncheck \"Include in layout\" and try again.",
                    "Include in layout", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _rememberedPlacement = LayoutGeometry.CreateStartingPlacement(display);
        }

        Commit();
        DialogResult = DialogResult.OK;
    }

    private void Commit()
    {
        var kind = SelectedKind();
        var supportsPlacement = kind.SupportsWindowPlacement();

        _working.Name = _nameBox.Text.Trim();
        _working.Kind = kind;
        _working.Enabled = _enabledCheck.Checked;
        _working.Target = kind == ActionKind.Comment ? "" : _targetBox.Text.Trim();
        _working.Arguments = kind.SupportsArguments() ? _argumentsBox.Text : "";
        _working.WorkingDirectory = kind.SupportsWorkingDirectory() ? _workingDirectoryBox.Text.Trim() : "";
        _working.IfRunning = kind.SupportsIfRunning() ? SelectedIfRunning() : ExistingWindowBehavior.LaunchNew;
        _working.RunHidden = kind.SupportsHidden() && _runHiddenCheck.Checked;
        _working.ConfirmBeforeRun = kind != ActionKind.Comment && _confirmCheck.Checked;
        _working.Notes = _notesBox.Text;
        _working.Placement = supportsPlacement && _includeLayoutCheck.Checked
            ? (_rememberedPlacement is null ? null : CopyPlacement(_rememberedPlacement))
            : null;
    }

    private static WindowPlacement CopyPlacement(WindowPlacement p) => new()
    {
        DisplayId = p.DisplayId,
        X = p.X,
        Y = p.Y,
        Width = p.Width,
        Height = p.Height,
        State = p.State
    };

    private static EnvironmentAction CloneAction(EnvironmentAction action) => new()
    {
        Id = action.Id,
        Name = action.Name,
        Kind = action.Kind,
        Target = action.Target,
        Arguments = action.Arguments,
        WorkingDirectory = action.WorkingDirectory,
        Enabled = action.Enabled,
        IfRunning = action.IfRunning,
        Placement = action.Placement is null ? null : CopyPlacement(action.Placement),
        RunHidden = action.RunHidden,
        ConfirmBeforeRun = action.ConfirmBeforeRun,
        Notes = action.Notes
    };
}
