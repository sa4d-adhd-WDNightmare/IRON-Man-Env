using System.Drawing;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

public partial class MainForm
{
    private ListBox _quickTargetsList = null!;
    private Button _quickAddButton = null!;
    private Button _quickDuplicateButton = null!;
    private Button _quickDeleteButton = null!;
    private Panel _quickEditorHost = null!;
    private Label _quickEmptyLabel = null!;
    private Panel _quickEditorScroll = null!;
    private TextBox _quickNameBox = null!;
    private TextBox _quickPathBox = null!;
    private Button _quickBrowsePathButton = null!;
    private TextBox _quickArgumentsBox = null!;
    private TextBox _quickWorkingDirectoryBox = null!;
    private TextBox _quickPhrasesBox = null!;

    private TabPage BuildQuickTargetsPage()
    {
        var page = new TabPage("Quick Targets")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(8, 8, 8, 6)
        };

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = UiTheme.PageBackground
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250F));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // --- left: list + Add / Duplicate / Delete
        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0, 0, 8, 0),
            BackColor = UiTheme.PageBackground
        };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        left.Controls.Add(UiTheme.Heading("Quick Targets"), 0, 0);

        _quickTargetsList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            UseTabStops = false,
            AccessibleName = "Quick targets",
            AccessibleDescription = "Each quick target opens one program directly by voice.",
            Margin = new Padding(0, 0, 0, 6)
        };
        _quickTargetsList.SelectedIndexChanged += QuickTargetsList_SelectedIndexChanged;
        left.Controls.Add(_quickTargetsList, 0, 1);

        var listButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 6, 0, 0),
            Padding = Padding.Empty,
            BackColor = UiTheme.PageBackground
        };

        _quickAddButton = MakeSmallButton("Add", "Add a new quick target");
        _quickDuplicateButton = MakeSmallButton("Duplicate", "Duplicate the selected quick target");
        _quickDeleteButton = MakeSmallButton("Delete", "Delete the selected quick target");
        _quickAddButton.Click += (_, _) => AddQuickTarget();
        _quickDuplicateButton.Click += (_, _) => DuplicateSelectedQuickTarget();
        _quickDeleteButton.Click += (_, _) => DeleteSelectedQuickTarget();
        listButtons.Controls.Add(_quickAddButton);
        listButtons.Controls.Add(_quickDuplicateButton);
        listButtons.Controls.Add(_quickDeleteButton);
        left.Controls.Add(listButtons, 0, 2);

        var leftHint = GridLayout.MakeWrappingLabel(
            "A quick target opens one program directly by voice — no environment or layout is involved. Edit its fields on the right.");
        leftHint.Dock = DockStyle.Fill;
        leftHint.Margin = new Padding(0, 6, 0, 0);
        left.Controls.Add(leftHint, 0, 3);

        // --- right: inline editor
        _quickEditorHost = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 0, 0, 0),
            BackColor = UiTheme.PageBackground
        };

        _quickEmptyLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "No quick target selected.\r\n\r\nClick Add to create one. A quick target opens a single program directly by voice.",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiTheme.HintText,
            UseMnemonic = false,
            BackColor = Color.Transparent,
            Visible = false,
            Padding = new Padding(20)
        };

        _quickEditorScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = UiTheme.PageBackground
        };
        var grid = GridLayout.CreateFormGrid();

        _quickNameBox = new TextBox
        {
            PlaceholderText = "e.g. Calculator",
            AccessibleName = "Quick target name"
        };
        _quickNameBox.TextChanged += QuickNameBox_TextChanged;

        _quickPathBox = new TextBox
        {
            PlaceholderText = @"Full path to a program, e.g. C:\Windows\System32\calc.exe",
            AccessibleName = "Program path"
        };
        _quickPathBox.TextChanged += QuickPathBox_TextChanged;

        _quickBrowsePathButton = MakeSmallButton("Browse…", "Browse for the program");
        _quickBrowsePathButton.Click += (_, _) => BrowseQuickTargetProgram();

        _quickArgumentsBox = new TextBox { PlaceholderText = "Optional arguments", AccessibleName = "Program arguments" };
        _quickArgumentsBox.TextChanged += QuickArgumentsBox_TextChanged;

        _quickWorkingDirectoryBox = new TextBox
        {
            PlaceholderText = "Optional working folder (defaults to the program's folder)",
            AccessibleName = "Quick target working directory"
        };
        _quickWorkingDirectoryBox.TextChanged += QuickWorkingDirectoryBox_TextChanged;

        _quickPhrasesBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            WordWrap = true,
            Height = 112,
            AccessibleName = "Quick target voice phrases, one per line"
        };
        _quickPhrasesBox.TextChanged += QuickPhrasesBox_TextChanged;

        GridLayout.AddHeading(grid, "Quick target", 10.5f);
        GridLayout.AddRow(grid, "Name", _quickNameBox);
        GridLayout.AddRow(grid, "Program path", _quickPathBox, _quickBrowsePathButton);
        GridLayout.AddNote(grid, "The program is opened directly; arguments and the working folder are optional.");
        GridLayout.AddRow(grid, "Arguments", _quickArgumentsBox);
        GridLayout.AddRow(grid, "Working folder", _quickWorkingDirectoryBox);
        GridLayout.AddRow(grid, "Voice phrases", _quickPhrasesBox, height: 114F);
        GridLayout.AddNote(grid,
            "One phrase per line. English and Arabic are supported; capitalization, punctuation, and diacritics are ignored when matching.");
        GridLayout.AddNote(grid,
            "Changes stay in this draft until you click Save. Use Discard changes to reload the saved settings.",
            topMargin: 6f);

        _quickEditorScroll.Controls.Add(grid);
        _quickEditorHost.Controls.Add(_quickEditorScroll);
        _quickEditorHost.Controls.Add(_quickEmptyLabel);
        _quickEmptyLabel.BringToFront();

        split.Controls.Add(left, 0, 0);
        split.Controls.Add(_quickEditorHost, 1, 0);
        page.Controls.Add(split);
        return page;
    }

    // ------------------------------------------------------------------ refresh

    private void RefreshQuickTargetList()
    {
        WithoutEvents(() =>
        {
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
    }

    private void RefreshQuickTargetEditor()
    {
        var target = SelectedQuickTarget;
        WithoutEvents(() =>
        {
            _quickEditorScroll.Visible = target is not null;
            _quickEmptyLabel.Visible = target is null;

            if (target is null)
            {
                _quickNameBox.Text = "";
                _quickPathBox.Text = "";
                _quickArgumentsBox.Text = "";
                _quickWorkingDirectoryBox.Text = "";
                _quickPhrasesBox.Text = "";
                return;
            }

            _quickNameBox.Text = target.Name ?? "";
            _quickPathBox.Text = target.TargetPath ?? "";
            _quickArgumentsBox.Text = target.Arguments ?? "";
            _quickWorkingDirectoryBox.Text = target.WorkingDirectory ?? "";
            _quickPhrasesBox.Text = PhraseText.Join(target.VoicePhrases);
        });

        var hasTarget = target is not null;
        _quickAddButton.Enabled = true;
        _quickDuplicateButton.Enabled = hasTarget;
        _quickDeleteButton.Enabled = hasTarget;
    }

    // ------------------------------------------------------------------ handlers

    private void QuickTargetsList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var id = (_quickTargetsList.SelectedItem as QuickTargetListItem)?.Value.Id;
        if (string.Equals(id, _selectedQuickId, StringComparison.Ordinal)) return;

        _selectedQuickId = id;
        RefreshQuickTargetEditor();
    }

    private void QuickNameBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var target = SelectedQuickTarget;
        if (target is null) return;

        target.Name = _quickNameBox.Text;
        _quickTargetsList.Invalidate();
        MarkDirty();
    }

    private void QuickPathBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var target = SelectedQuickTarget;
        if (target is null) return;

        target.TargetPath = _quickPathBox.Text;
        MarkDirty();
    }

    private void QuickArgumentsBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var target = SelectedQuickTarget;
        if (target is null) return;

        target.Arguments = _quickArgumentsBox.Text;
        MarkDirty();
    }

    private void QuickWorkingDirectoryBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var target = SelectedQuickTarget;
        if (target is null) return;

        target.WorkingDirectory = _quickWorkingDirectoryBox.Text;
        MarkDirty();
    }

    private void QuickPhrasesBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var target = SelectedQuickTarget;
        if (target is null) return;

        target.VoicePhrases = PhraseText.Parse(_quickPhrasesBox.Text);
        MarkDirty();
    }

    private void BrowseQuickTargetProgram()
    {
        if (SelectedQuickTarget is null) return;

        using var dialog = new OpenFileDialog
        {
            Title = "Choose the program to open",
            Filter = "Programs (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true
        };

        var current = _quickPathBox.Text.Trim().Trim('"');
        if (current.Length > 0)
        {
            if (File.Exists(current))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(current) ?? "";
                dialog.FileName = Path.GetFileName(current);
            }
            else if (Directory.Exists(current))
            {
                dialog.InitialDirectory = current;
            }
        }

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _quickPathBox.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(_quickNameBox.Text))
        {
            var suggested = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (!string.IsNullOrWhiteSpace(suggested)) _quickNameBox.Text = suggested;
        }
        if (string.IsNullOrWhiteSpace(_quickWorkingDirectoryBox.Text))
        {
            var directory = Path.GetDirectoryName(dialog.FileName);
            if (!string.IsNullOrWhiteSpace(directory)) _quickWorkingDirectoryBox.Text = directory;
        }
    }

    // ------------------------------------------------------------------ add / duplicate / delete

    private void AddQuickTarget()
    {
        var target = new QuickTarget { Name = MakeUniqueQuickTargetName("New quick target") };
        _draft.QuickTargets.Add(target);
        _selectedQuickId = target.Id;

        RefreshQuickTargetList();
        RefreshQuickTargetEditor();
        MarkDirty();

        _quickNameBox.Focus();
        _quickNameBox.SelectAll();
    }

    private void DuplicateSelectedQuickTarget()
    {
        var source = SelectedQuickTarget;
        if (source is null) return;

        var trimmed = source.Name?.Trim() ?? "";
        var baseName = (trimmed.Length == 0 ? "Quick target" : trimmed) + " copy";
        var clone = new QuickTarget
        {
            Id = NewId(),
            Name = MakeUniqueQuickTargetName(baseName),
            TargetPath = source.TargetPath,
            Arguments = source.Arguments,
            WorkingDirectory = source.WorkingDirectory,
            VoicePhrases = new List<string>(source.VoicePhrases ?? new List<string>())
        };
        _draft.QuickTargets.Add(clone);
        _selectedQuickId = clone.Id;

        RefreshQuickTargetList();
        RefreshQuickTargetEditor();
        MarkDirty();
    }

    private void DeleteSelectedQuickTarget()
    {
        var target = SelectedQuickTarget;
        if (target is null) return;

        var targetId = target.Id;
        var label = string.IsNullOrWhiteSpace(target.Name) ? "(unnamed quick target)" : target.Name.Trim();
        var answer = RunModal(() => MessageBox.Show(this,
            $"Delete the quick target \"{label}\" from this draft?\r\n\r\nClick Save to apply the deletion; Discard changes undoes it.",
            "Delete quick target", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2));
        if (answer != DialogResult.Yes || IsDisposed) return;

        // Re-resolve after the modal in case a deferred external reload replaced the draft.
        var index = _draft.QuickTargets.FindIndex(q => string.Equals(q.Id, targetId, StringComparison.Ordinal));
        if (index < 0) return;

        _draft.QuickTargets.RemoveAt(index);
        _selectedQuickId = _draft.QuickTargets.Count == 0
            ? null
            : _draft.QuickTargets[Math.Min(index, _draft.QuickTargets.Count - 1)].Id;

        RefreshQuickTargetList();
        RefreshQuickTargetEditor();
        MarkDirty();
    }

    private string MakeUniqueQuickTargetName(string baseName)
    {
        var name = baseName;
        var suffix = 2;
        while (_draft.QuickTargets.Any(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{baseName} {suffix++}";
        }
        return name;
    }
}
