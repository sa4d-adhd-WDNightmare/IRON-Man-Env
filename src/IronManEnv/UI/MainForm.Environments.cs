using System.Drawing;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

public partial class MainForm
{
    // Environments list
    private ListBox _envList = null!;
    private Button _addEnvButton = null!;
    private Button _duplicateEnvButton = null!;
    private Button _deleteEnvButton = null!;
    private Panel _envEditorHost = null!;
    private Label _envEmptyLabel = null!;
    private TabControl _envTabs = null!;
    private TabPage _envGeneralTab = null!;
    private TabPage _envActionsTab = null!;
    private TabPage _envLayoutTab = null!;
    private TableLayoutPanel _envSplit = null!;
    private TableLayoutPanel _envLeftPane = null!;

    // General tab
    private TextBox _envNameBox = null!;
    private TextBox _envPhrasesBox = null!;
    private CheckBox _clapEnableCheck = null!;
    private NumericUpDown _clapCountNumeric = null!;
    private ComboBox _missingDisplayCombo = null!;
    private TextBox _envNotesBox = null!;

    // Actions tab
    private ListView _actionList = null!;
    private Button _actionAddButton = null!;
    private Button _actionEditButton = null!;
    private Button _actionRemoveButton = null!;
    private Button _actionUpButton = null!;
    private Button _actionDownButton = null!;

    // Layout tab
    private LayoutCanvas _layoutCanvas = null!;
    private ComboBox _layoutEnvironmentCombo = null!;
    private ComboBox _layoutWindowCombo = null!;
    private ComboBox _displayCombo = null!;
    private ComboBox _placementStateCombo = null!;
    private NumericUpDown _numLayoutX = null!;
    private NumericUpDown _numLayoutY = null!;
    private NumericUpDown _numLayoutW = null!;
    private NumericUpDown _numLayoutH = null!;
    private Button _layoutIncludeButton = null!;
    private Label _layoutHintLabel = null!;
    private Label _layoutWarningsLabel = null!;

    // ------------------------------------------------------------------ page construction

    private TabPage BuildEnvironmentsPage()
    {
        var page = new TabPage("Environments")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(8, 8, 8, 6)
        };

        // While the Layout tab is active the left list is hidden so the canvas gets the full
        // page width; the Layout inspector has its own environment chooser.
        _envSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = UiTheme.PageBackground
        };
        var split = _envSplit;
        _envSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250F));
        _envSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _envSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // --- left: environment list + Add / Duplicate / Delete
        _envLeftPane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0, 0, 8, 0),
            BackColor = UiTheme.PageBackground
        };
        var left = _envLeftPane;
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        left.Controls.Add(UiTheme.Heading("Environments"), 0, 0);

        _envList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            SelectionMode = SelectionMode.One,
            UseTabStops = false,
            AccessibleName = "Environments",
            AccessibleDescription = "Each environment has its own triggers, actions, and window layout.",
            Margin = new Padding(0, 0, 0, 6)
        };
        _envList.SelectedIndexChanged += EnvironmentList_SelectedIndexChanged;
        left.Controls.Add(_envList, 0, 1);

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

        _addEnvButton = MakeSmallButton("Add", "Add a new, empty environment");
        _duplicateEnvButton = MakeSmallButton("Duplicate", "Duplicate the selected environment");
        _deleteEnvButton = MakeSmallButton("Delete", "Delete the selected environment");
        _addEnvButton.Click += (_, _) => AddEnvironment();
        _duplicateEnvButton.Click += (_, _) => DuplicateSelectedEnvironment();
        _deleteEnvButton.Click += (_, _) => DeleteSelectedEnvironment();
        listButtons.Controls.Add(_addEnvButton);
        listButtons.Controls.Add(_duplicateEnvButton);
        listButtons.Controls.Add(_deleteEnvButton);
        left.Controls.Add(listButtons, 0, 2);

        var hint = GridLayout.MakeWrappingLabel(
            "Voice phrases and clap counts are matched only while listening. Use Add for as many environments as you need.");
        hint.Dock = DockStyle.Fill;
        hint.Margin = new Padding(0, 6, 0, 0);
        left.Controls.Add(hint, 0, 3);

        // --- right: placeholder or the environment's tabs
        _envEditorHost = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 0, 0, 0),
            BackColor = UiTheme.PageBackground
        };

        _envEmptyLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "No environment selected.\r\n\r\nClick Add to create your own environment, then give it voice phrases or clap counts, actions, and a layout.",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiTheme.HintText,
            UseMnemonic = false,
            BackColor = Color.Transparent,
            Visible = false,
            Padding = new Padding(20)
        };

        _envTabs = new TabControl { Dock = DockStyle.Fill };
        _envGeneralTab = BuildEnvironmentGeneralTab();
        _envActionsTab = BuildEnvironmentActionsTab();
        _envLayoutTab = BuildEnvironmentLayoutTab();
        _envTabs.TabPages.Add(_envGeneralTab);
        _envTabs.TabPages.Add(_envActionsTab);
        _envTabs.TabPages.Add(_envLayoutTab);
        _envTabs.SelectedIndexChanged += EnvironmentTabs_SelectedIndexChanged;

        _envEditorHost.Controls.Add(_envEmptyLabel);
        _envEditorHost.Controls.Add(_envTabs);
        _envEmptyLabel.BringToFront();

        split.Controls.Add(left, 0, 0);
        split.Controls.Add(_envEditorHost, 1, 0);
        page.Controls.Add(split);
        return page;
    }

    private TabPage BuildEnvironmentGeneralTab()
    {
        var tab = new TabPage("Environment")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(10, 8, 10, 8)
        };

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.PageBackground };
        var grid = GridLayout.CreateFormGrid(withButtonColumn: false);

        _envNameBox = new TextBox
        {
            PlaceholderText = "e.g. Work, Study, Trading desk",
            AccessibleName = "Environment name"
        };
        _envNameBox.TextChanged += EnvNameBox_TextChanged;

        _envPhrasesBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            WordWrap = true,
            Height = 100,
            AccessibleName = "Voice phrases, one per line"
        };
        _envPhrasesBox.TextChanged += EnvPhrasesBox_TextChanged;

        var clapRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Margin = Padding.Empty
        };
        _clapEnableCheck = new CheckBox
        {
            Text = "Enable clap trigger",
            AutoSize = true,
            UseMnemonic = false,
            Margin = new Padding(0, 5, 12, 0),
            AccessibleName = "Enable clap trigger"
        };
        _clapCountNumeric = new NumericUpDown
        {
            Minimum = TriggerValidator.MinClapCount,
            Maximum = TriggerValidator.MaxClapCount,
            Value = 2,
            Width = 62,
            TextAlign = HorizontalAlignment.Center,
            Margin = new Padding(0, 1, 6, 0),
            AccessibleName = "Clap count"
        };
        var clapUnit = new Label
        {
            Text = "claps",
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = UiTheme.Text,
            Margin = new Padding(0, 6, 0, 0)
        };
        clapRow.Controls.Add(_clapEnableCheck);
        clapRow.Controls.Add(_clapCountNumeric);
        clapRow.Controls.Add(clapUnit);
        _clapEnableCheck.CheckedChanged += ClapEnable_CheckedChanged;
        _clapCountNumeric.ValueChanged += ClapCount_ValueChanged;

        _missingDisplayCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Missing display behavior",
            IntegralHeight = false
        };
        foreach (var behavior in Enum.GetValues<MissingDisplayBehavior>())
        {
            _missingDisplayCombo.Items.Add(behavior);
        }
        _missingDisplayCombo.SelectedIndexChanged += MissingDisplayCombo_SelectedIndexChanged;

        _envNotesBox = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            WordWrap = true,
            Height = 80,
            AccessibleName = "Environment notes"
        };
        _envNotesBox.TextChanged += EnvNotesBox_TextChanged;

        GridLayout.AddRow(grid, "Name", _envNameBox);
        GridLayout.AddRow(grid, "Voice phrases", _envPhrasesBox, height: 100F);
        GridLayout.AddNote(grid,
            "One phrase per line. English and Arabic are supported; capitalization, punctuation, and diacritics are ignored when matching.");
        GridLayout.AddWide(grid, clapRow, 8f, 2f);
        GridLayout.AddNote(grid,
            "Clap detection applies while listening. Each clap count from 1 to 20 can belong to only one environment.");
        GridLayout.AddRow(grid, "Missing displays", _missingDisplayCombo);
        GridLayout.AddNote(grid,
            "CancelIfMissing — cancel the launch if any saved display is disconnected.\r\n" +
            "LaunchAvailable — launch what is available and skip only actions whose display is missing.");
        GridLayout.AddRow(grid, "Notes", _envNotesBox, height: 82F);

        scroll.Controls.Add(grid);
        tab.Controls.Add(scroll);
        return tab;
    }

    private TabPage BuildEnvironmentActionsTab()
    {
        var tab = new TabPage("Actions")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(10, 8, 10, 8)
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        for (var i = 0; i < 5; i++) toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));

        _actionAddButton = MakeSmallButton("Add", "Add an action");
        _actionEditButton = MakeSmallButton("Edit", "Edit the selected action");
        _actionRemoveButton = MakeSmallButton("Remove", "Remove the selected action");
        _actionUpButton = MakeSmallButton("Up", "Move the selected action up (draws later actions on top)");
        _actionDownButton = MakeSmallButton("Down", "Move the selected action down");
        _actionAddButton.Dock = DockStyle.Fill;
        _actionEditButton.Dock = DockStyle.Fill;
        _actionRemoveButton.Dock = DockStyle.Fill;
        _actionUpButton.Dock = DockStyle.Fill;
        _actionDownButton.Dock = DockStyle.Fill;

        _actionAddButton.Click += (_, _) => AddAction();
        _actionEditButton.Click += (_, _) => EditSelectedAction();
        _actionRemoveButton.Click += (_, _) => RemoveSelectedAction();
        _actionUpButton.Click += (_, _) => MoveSelectedAction(-1);
        _actionDownButton.Click += (_, _) => MoveSelectedAction(1);

        toolbar.Controls.Add(_actionAddButton, 0, 0);
        toolbar.Controls.Add(_actionEditButton, 1, 0);
        toolbar.Controls.Add(_actionRemoveButton, 2, 0);
        toolbar.Controls.Add(_actionUpButton, 3, 0);
        toolbar.Controls.Add(_actionDownButton, 4, 0);

        _actionList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            UseCompatibleStateImageBehavior = false,
            ShowItemToolTips = true,
            AccessibleName = "Actions in this environment",
            Margin = new Padding(0, 0, 0, 4)
        };
        _actionList.Columns.Add("Name", 160);
        _actionList.Columns.Add("Kind", 122);
        _actionList.Columns.Add("Target", 260);
        _actionList.Columns.Add("Placement", 160);
        _actionList.Columns.Add("Enabled", 60);
        _actionList.SelectedIndexChanged += ActionList_SelectedIndexChanged;
        _actionList.MouseDoubleClick += ActionList_MouseDoubleClick;

        var hint = GridLayout.MakeWrappingLabel(
            "Double-click an action to edit it. Up/Down change the order (later actions are drawn on top in the layout). " +
            "Only enabled Application actions with a placement are drawn on the Layout tab.");
        hint.Dock = DockStyle.Fill;
        hint.Margin = new Padding(0, 4, 0, 0);

        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(_actionList, 0, 1);
        root.Controls.Add(hint, 0, 2);

        tab.Controls.Add(root);
        return tab;
    }

    private TabPage BuildEnvironmentLayoutTab()
    {
        var tab = new TabPage("Layout")
        {
            BackColor = UiTheme.PageBackground,
            UseVisualStyleBackColor = false,
            Padding = new Padding(10, 8, 10, 8)
        };

        // The visual editor gets the whole width: canvas on top, compact inspector underneath.
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // --- canvas + hint + dynamic warnings
        var canvasHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };
        canvasHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        canvasHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        canvasHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        canvasHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var canvasHint = GridLayout.MakeWrappingLabel(
            "Drag a window to move it — drop it on another display to move it there. Drag its bottom-right handle to resize. " +
            "Every window is clamped inside its display's work area.");
        canvasHint.Dock = DockStyle.Fill;
        canvasHint.Margin = new Padding(0, 0, 0, 5);

        _layoutCanvas = new LayoutCanvas
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            // Keep this small: a large MinimumSize makes the canvas overflow its host row when
            // the window is short, clipping the bottom of the drawing.
            MinimumSize = new Size(120, 80)
        };
        _layoutCanvas.SelectedActionChanged += LayoutCanvas_SelectedActionChanged;
        _layoutCanvas.PlacementChanged += LayoutCanvas_PlacementChanged;

        _layoutWarningsLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            ForeColor = UiTheme.WarningText,
            BackColor = Color.Transparent,
            Visible = false,
            Margin = new Padding(0, 5, 0, 0)
        };

        canvasHost.Controls.Add(canvasHint, 0, 0);
        canvasHost.Controls.Add(_layoutCanvas, 0, 1);
        canvasHost.Controls.Add(_layoutWarningsLabel, 0, 2);

        // --- bottom inspector: keyboard-accessible fields that wrap when the window is narrow
        var inspector = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(8, 5, 8, 6),
            BackColor = UiTheme.SaveBarBackground
        };
        inspector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        inspector.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inspector.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var fields = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };

        _layoutEnvironmentCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            IntegralHeight = false,
            AccessibleName = "Environment shown in the layout"
        };
        _layoutEnvironmentCombo.SelectedIndexChanged += LayoutEnvironmentCombo_SelectedIndexChanged;
        fields.Controls.Add(MakeInlineField("Environment", _layoutEnvironmentCombo, 190));

        _layoutWindowCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            IntegralHeight = false,
            AccessibleName = "Window in the layout"
        };
        _layoutWindowCombo.SelectedIndexChanged += LayoutWindowCombo_SelectedIndexChanged;
        fields.Controls.Add(MakeInlineField("Window", _layoutWindowCombo, 220));

        _displayCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            IntegralHeight = false,
            AccessibleName = "Target display"
        };
        _displayCombo.SelectedIndexChanged += DisplayCombo_SelectedIndexChanged;
        fields.Controls.Add(MakeInlineField("Display", _displayCombo, 190));

        _placementStateCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            IntegralHeight = false,
            AccessibleName = "Window state"
        };
        foreach (var state in Enum.GetValues<PlacementState>())
        {
            _placementStateCombo.Items.Add(state);
        }
        _placementStateCombo.SelectedIndexChanged += PlacementStateCombo_SelectedIndexChanged;
        fields.Controls.Add(MakeInlineField("State", _placementStateCombo, 104));

        _numLayoutX = MakePercentNumeric("Window X position, percent of display width", allowZero: true);
        _numLayoutY = MakePercentNumeric("Window Y position, percent of display height", allowZero: true);
        _numLayoutW = MakePercentNumeric("Window width, percent of display width", allowZero: false);
        _numLayoutH = MakePercentNumeric("Window height, percent of display height", allowZero: false);
        _numLayoutX.ValueChanged += LayoutNumeric_ValueChanged;
        _numLayoutY.ValueChanged += LayoutNumeric_ValueChanged;
        _numLayoutW.ValueChanged += LayoutNumeric_ValueChanged;
        _numLayoutH.ValueChanged += LayoutNumeric_ValueChanged;
        fields.Controls.Add(MakeInlineField("X %", _numLayoutX, 78));
        fields.Controls.Add(MakeInlineField("Y %", _numLayoutY, 78));
        fields.Controls.Add(MakeInlineField("Width %", _numLayoutW, 78));
        fields.Controls.Add(MakeInlineField("Height %", _numLayoutH, 78));

        _layoutIncludeButton = new Button
        {
            Text = "Add to layout",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(132, 30),
            UseVisualStyleBackColor = true,
            AccessibleName = "Add or remove this window from the layout",
            Margin = new Padding(0, 2, 0, 2)
        };
        _layoutIncludeButton.Click += LayoutIncludeButton_Click;
        fields.Controls.Add(_layoutIncludeButton);

        _layoutHintLabel = GridLayout.MakeWrappingLabel();
        _layoutHintLabel.ForeColor = UiTheme.MutedText;
        _layoutHintLabel.BackColor = Color.Transparent;
        _layoutHintLabel.Dock = DockStyle.Fill;
        _layoutHintLabel.Margin = new Padding(0, 4, 0, 0);

        inspector.Controls.Add(fields, 0, 0);
        inspector.Controls.Add(_layoutHintLabel, 0, 1);

        root.Controls.Add(canvasHost, 0, 0);
        root.Controls.Add(inspector, 0, 1);
        tab.Controls.Add(root);
        return tab;
    }

    /// <summary>A label + control pair that flows and wraps inside the bottom layout inspector.</summary>
    private static FlowLayoutPanel MakeInlineField(string labelText, Control control, int controlWidth)
    {
        var group = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 12, 2),
            Padding = Padding.Empty
        };
        var label = new Label
        {
            Text = labelText,
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = UiTheme.Text,
            Margin = new Padding(0, 6, 4, 0)
        };
        control.Width = controlWidth;
        control.Margin = new Padding(0, 1, 0, 1);
        group.Controls.Add(label);
        group.Controls.Add(control);
        return group;
    }

    private static Button MakeSmallButton(string text, string accessibleName) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        MinimumSize = new Size(56, 28),
        UseVisualStyleBackColor = true,
        AccessibleName = accessibleName,
        Margin = new Padding(2)
    };

    private static NumericUpDown MakePercentNumeric(string accessibleName, bool allowZero)
    {
        var numeric = new NumericUpDown
        {
            DecimalPlaces = 2,
            Increment = 1M,
            Minimum = allowZero ? 0M : (decimal)(LayoutGeometry.MinWindowFraction * 100.0),
            Maximum = 100M,
            TextAlign = HorizontalAlignment.Right,
            Width = 88,
            AccessibleName = accessibleName
        };
        return numeric;
    }

    // ------------------------------------------------------------------ environments list & general fields

    private void RefreshEnvironmentList()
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
        });
    }

    private void RefreshEnvironmentEditor()
    {
        var env = SelectedEnvironment;
        WithoutEvents(() =>
        {
            _envTabs.Visible = env is not null;
            _envEmptyLabel.Visible = env is null;
        });
        UpdateEnvironmentTabLayout();

        LoadEnvironmentFields();
        RefreshActionList();
        RefreshLayoutUi();
        UpdateEnvironmentButtons();
    }

    private void EnvironmentTabs_SelectedIndexChanged(object? sender, EventArgs e) => UpdateEnvironmentTabLayout();

    /// <summary>
    /// Hides the environment list while the Layout tab is active (an environment chooser lives in
    /// the Layout inspector), giving the canvas the full page width.
    /// </summary>
    private void UpdateEnvironmentTabLayout()
    {
        var layoutMode = _envTabs.Visible && ReferenceEquals(_envTabs.SelectedTab, _envLayoutTab);
        if (_envSplit.ColumnStyles.Count > 0)
        {
            _envSplit.ColumnStyles[0].SizeType = SizeType.Absolute;
            _envSplit.ColumnStyles[0].Width = layoutMode ? 0F : 250F;
        }
        _envLeftPane.Visible = !layoutMode;
    }

    private void UpdateEnvironmentButtons()
    {
        var hasEnvironment = SelectedEnvironment is not null;
        _addEnvButton.Enabled = true;
        _duplicateEnvButton.Enabled = hasEnvironment;
        _deleteEnvButton.Enabled = hasEnvironment;
    }

    private void LoadEnvironmentFields()
    {
        WithoutEvents(() =>
        {
            var env = SelectedEnvironment;
            if (env is null)
            {
                _envNameBox.Text = "";
                _envPhrasesBox.Text = "";
                _clapEnableCheck.Checked = false;
                _clapCountNumeric.Value = 2;
                _clapCountNumeric.Enabled = false;
                _missingDisplayCombo.SelectedIndex = -1;
                _envNotesBox.Text = "";
                return;
            }

            _envNameBox.Text = env.Name ?? "";
            _envPhrasesBox.Text = PhraseText.Join(env.VoicePhrases);
            _clapEnableCheck.Checked = env.ClapCount.HasValue;
            var count = env.ClapCount ?? 2;
            _clapCountNumeric.Value = Math.Clamp(count, TriggerValidator.MinClapCount, TriggerValidator.MaxClapCount);
            _clapCountNumeric.Enabled = _clapEnableCheck.Checked;

            var behaviors = Enum.GetValues<MissingDisplayBehavior>();
            var behaviorIndex = Array.IndexOf(behaviors, env.MissingDisplayBehavior);
            _missingDisplayCombo.SelectedIndex = behaviorIndex;
            _envNotesBox.Text = env.Notes ?? "";
        });
    }

    private void EnvironmentList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var id = (_envList.SelectedItem as EnvironmentListItem)?.Value.Id;
        if (id == _selectedEnvId) return;

        _selectedEnvId = id;
        _selectedActionId = SelectedEnvironment?.Actions.FirstOrDefault()?.Id;
        RefreshEnvironmentEditor();
    }

    private void EnvNameBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;

        env.Name = _envNameBox.Text;
        _envList.Invalidate();
        RefreshLayoutWindowCombo();
        _layoutCanvas.Invalidate();
        MarkDirty();
    }

    private void EnvPhrasesBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;

        env.VoicePhrases = PhraseText.Parse(_envPhrasesBox.Text);
        MarkDirty();
    }

    private void ClapEnable_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;

        _clapCountNumeric.Enabled = _clapEnableCheck.Checked;
        env.ClapCount = _clapEnableCheck.Checked ? (int)_clapCountNumeric.Value : null;
        MarkDirty();
    }

    private void ClapCount_ValueChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;
        if (!_clapEnableCheck.Checked) return;

        env.ClapCount = (int)_clapCountNumeric.Value;
        MarkDirty();
    }

    private void MissingDisplayCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;
        if (_missingDisplayCombo.SelectedItem is not MissingDisplayBehavior behavior) return;

        env.MissingDisplayBehavior = behavior;
        MarkDirty();
    }

    private void EnvNotesBox_TextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var env = SelectedEnvironment;
        if (env is null) return;

        env.Notes = _envNotesBox.Text;
        MarkDirty();
    }

    private void AddEnvironment()
    {
        var env = new EnvironmentProfile { Name = MakeUniqueEnvironmentName("New environment") };
        _draft.Environments.Add(env);
        _selectedEnvId = env.Id;
        _selectedActionId = null;

        RefreshEnvironmentList();
        RefreshEnvironmentEditor();
        MarkDirty();

        _envTabs.SelectedTab = _envGeneralTab;
        _envNameBox.Focus();
        _envNameBox.SelectAll();
    }

    private void DuplicateSelectedEnvironment()
    {
        var source = SelectedEnvironment;
        if (source is null) return;

        var trimmed = source.Name?.Trim() ?? "";
        var baseName = (trimmed.Length == 0 ? "Environment" : trimmed) + " copy";
        var clone = CloneEnvironment(source);
        clone.Name = MakeUniqueEnvironmentName(baseName);

        _draft.Environments.Add(clone);
        _selectedEnvId = clone.Id;
        _selectedActionId = clone.Actions.FirstOrDefault()?.Id;

        RefreshEnvironmentList();
        RefreshEnvironmentEditor();
        MarkDirty();
    }

    private void DeleteSelectedEnvironment()
    {
        var env = SelectedEnvironment;
        if (env is null) return;
        var envId = env.Id;
        var label = string.IsNullOrWhiteSpace(env.Name) ? "(unnamed environment)" : env.Name.Trim();

        var answer = RunModal(() => MessageBox.Show(this,
            $"Delete the environment \"{label}\" from this draft?\r\n\r\nIts phrases, clap trigger, actions, and layout will be removed. " +
            "The deletion is applied only when you click Save; Discard changes undoes it.",
            "Delete environment", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2));
        if (answer != DialogResult.Yes || IsDisposed) return;

        // Re-resolve after the modal: a deferred external reload may have replaced the draft.
        var index = _draft.Environments.FindIndex(e => string.Equals(e.Id, envId, StringComparison.Ordinal));
        if (index < 0) return;

        _draft.Environments.RemoveAt(index);
        _selectedEnvId = _draft.Environments.Count == 0
            ? null
            : _draft.Environments[Math.Min(index, _draft.Environments.Count - 1)].Id;
        _selectedActionId = SelectedEnvironment?.Actions.FirstOrDefault()?.Id;

        RefreshEnvironmentList();
        RefreshEnvironmentEditor();
        MarkDirty();
    }

    private string MakeUniqueEnvironmentName(string baseName)
    {
        var name = baseName;
        var suffix = 2;
        while (_draft.Environments.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{baseName} {suffix++}";
        }
        return name;
    }

    private static EnvironmentProfile CloneEnvironment(EnvironmentProfile source)
    {
        var clone = new EnvironmentProfile
        {
            Id = NewId(),
            Name = source.Name,
            ClapCount = source.ClapCount,
            MissingDisplayBehavior = source.MissingDisplayBehavior,
            Notes = source.Notes,
            VoicePhrases = new List<string>(source.VoicePhrases ?? new List<string>())
        };
        foreach (var action in source.Actions ?? new List<EnvironmentAction>())
        {
            clone.Actions.Add(new EnvironmentAction
            {
                Id = NewId(),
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
            });
        }
        return clone;
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static WindowPlacement CopyPlacement(WindowPlacement p) => new()
    {
        DisplayId = p.DisplayId,
        X = p.X,
        Y = p.Y,
        Width = p.Width,
        Height = p.Height,
        State = p.State
    };

    // ------------------------------------------------------------------ actions tab

    private void RefreshActionList()
    {
        WithoutEvents(() =>
        {
            var env = SelectedEnvironment;
            var displays = GetDisplaysSnapshot();

            _actionList.BeginUpdate();
            try
            {
                _actionList.Items.Clear();
                if (env is not null)
                {
                    foreach (var action in env.Actions)
                    {
                        var item = new ListViewItem(string.IsNullOrWhiteSpace(action.Name) ? "(unnamed action)" : action.Name)
                        {
                            Tag = action.Id
                        };
                        item.SubItems.Add(ActionKindText.Label(action.Kind));
                        item.SubItems.Add(string.IsNullOrWhiteSpace(action.Target) ? "—" : action.Target);
                        item.SubItems.Add(ActionKindText.PlacementStatus(action, displays));
                        item.SubItems.Add(action.Enabled ? "Yes" : "No");
                        if (!string.IsNullOrWhiteSpace(action.Target)) item.ToolTipText = action.Target;
                        _actionList.Items.Add(item);
                    }
                }

                SelectActionInListViewCore(_selectedActionId);
            }
            finally
            {
                _actionList.EndUpdate();
            }
        });
        UpdateActionButtons();
    }

    private void SelectActionInListViewCore(string? actionId)
    {
        ListViewItem? wanted = null;
        foreach (ListViewItem item in _actionList.Items)
        {
            var selected = actionId is not null && string.Equals(item.Tag as string, actionId, StringComparison.Ordinal);
            item.Selected = selected;
            if (selected) wanted = item;
        }
        wanted?.EnsureVisible();
    }

    private void SelectActionInListView(string? actionId) => WithoutEvents(() => SelectActionInListViewCore(actionId));

    private void UpdateActionButtons()
    {
        var env = SelectedEnvironment;
        var action = SelectedAction;
        var index = env is not null && action is not null ? env.Actions.IndexOf(action) : -1;

        _actionAddButton.Enabled = env is not null;
        _actionEditButton.Enabled = action is not null;
        _actionRemoveButton.Enabled = action is not null;
        _actionUpButton.Enabled = index > 0;
        _actionDownButton.Enabled = index >= 0 && env is not null && index < env.Actions.Count - 1;
    }

    private void ActionList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var id = _actionList.SelectedItems.Count > 0 ? _actionList.SelectedItems[0].Tag as string : null;
        if (string.Equals(id, _selectedActionId, StringComparison.Ordinal)) return;

        _selectedActionId = id;
        SyncLayoutToSelectedAction(updateCanvasSelection: true);
        UpdateActionButtons();
    }

    private void ActionList_MouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_actionList.HitTest(e.Location).Item is null) return;
        EditSelectedAction();
    }

    private void AddAction()
    {
        if (SelectedEnvironment is null) return;

        var seed = new EnvironmentAction { Name = "", Kind = ActionKind.Application, Enabled = true };
        var edited = RunModal(() => ActionDialog.Edit(this, seed, GetDisplaysSnapshot()));
        if (edited is null || IsDisposed) return;

        var env = SelectedEnvironment;
        if (env is null) return;
        if (env.Actions.Any(a => string.Equals(a.Id, edited.Id, StringComparison.Ordinal)))
        {
            edited.Id = NewId();
        }

        env.Actions.Add(edited);
        _selectedActionId = edited.Id;
        RefreshActionList();
        RefreshLayoutUi();
        MarkDirty();
    }

    private void EditSelectedAction()
    {
        var action = SelectedAction;
        if (action is null) return;
        var actionId = action.Id;

        var edited = RunModal(() => ActionDialog.Edit(this, action, GetDisplaysSnapshot()));
        if (edited is null || IsDisposed) return;

        // Re-resolve after the modal: a deferred external reload may have replaced the draft.
        var env = SelectedEnvironment;
        if (env is null) return;
        var index = env.Actions.FindIndex(a => string.Equals(a.Id, actionId, StringComparison.Ordinal));
        if (index < 0) return;

        env.Actions[index] = edited;
        _selectedActionId = edited.Id;
        RefreshActionList();
        RefreshLayoutUi();
        MarkDirty();
    }

    private void RemoveSelectedAction()
    {
        var env = SelectedEnvironment;
        var action = SelectedAction;
        if (env is null || action is null) return;

        var index = env.Actions.IndexOf(action);
        if (index < 0) return;

        env.Actions.RemoveAt(index);
        _selectedActionId = env.Actions.Count == 0 ? null : env.Actions[Math.Min(index, env.Actions.Count - 1)].Id;

        RefreshActionList();
        RefreshLayoutUi();
        MarkDirty();
    }

    private void MoveSelectedAction(int delta)
    {
        var env = SelectedEnvironment;
        var action = SelectedAction;
        if (env is null || action is null) return;

        var index = env.Actions.IndexOf(action);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= env.Actions.Count) return;

        env.Actions.RemoveAt(index);
        env.Actions.Insert(target, action);
        _selectedActionId = action.Id;

        RefreshActionList();
        RefreshLayoutUi();
        MarkDirty();
    }

    // ------------------------------------------------------------------ layout tab: population

    private sealed class LayoutWindowItem
    {
        public LayoutWindowItem(EnvironmentAction value)
        {
            Value = value;
            var name = string.IsNullOrWhiteSpace(value.Name) ? "(unnamed window)" : value.Name;
            // The canvas and inspector fields show the placement details; keep the chooser compact.
            var suffix = value.Placement is null ? " — not in layout" : "";
            if (!value.Enabled) suffix += " — disabled";
            Text = name + suffix;
        }

        public EnvironmentAction Value { get; }
        private string Text { get; }
        public override string ToString() => Text;
    }

    private sealed class DisplayChoice
    {
        public DisplayChoice(DisplayInfo? display, string text)
        {
            Display = display;
            Text = text;
        }

        public DisplayInfo? Display { get; }
        private string Text { get; }
        public override string ToString() => Text;
    }

    private void RefreshLayoutUi()
    {
        WithoutEvents(() =>
        {
            var env = SelectedEnvironment;
            var displays = GetDisplaysSnapshot();

            _layoutCanvas.Displays = displays;
            _layoutCanvas.Actions = env?.Actions ?? (IReadOnlyList<EnvironmentAction>)Array.Empty<EnvironmentAction>();
            _layoutCanvas.SelectedActionId = SelectedAction is { Kind: ActionKind.Application } ? _selectedActionId : null;

            RefreshLayoutEnvironmentComboCore();
            RefreshLayoutWindowComboCore();
            RefreshPlacementFieldsCore();
            RefreshLayoutWarningsCore();
        });
    }

    private void RefreshLayoutEnvironmentComboCore()
    {
        _layoutEnvironmentCombo.BeginUpdate();
        try
        {
            _layoutEnvironmentCombo.Items.Clear();
            foreach (var env in _draft.Environments) _layoutEnvironmentCombo.Items.Add(new EnvironmentListItem(env));
            _layoutEnvironmentCombo.SelectedIndex = _draft.Environments.FindIndex(e => e.Id == _selectedEnvId);
        }
        finally
        {
            _layoutEnvironmentCombo.EndUpdate();
        }
    }

    private void LayoutEnvironmentCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        if (_layoutEnvironmentCombo.SelectedItem is not EnvironmentListItem item) return;
        var env = item.Value;
        if (string.Equals(env.Id, _selectedEnvId, StringComparison.Ordinal)) return;

        _selectedEnvId = env.Id;
        _selectedActionId = env.Actions.FirstOrDefault()?.Id;

        // Keep the (hidden) environment list in sync; its handler is suppressed.
        WithoutEvents(() =>
        {
            _envList.SelectedIndex = _draft.Environments.FindIndex(x =>
                string.Equals(x.Id, _selectedEnvId, StringComparison.Ordinal));
        });
        RefreshEnvironmentEditor();
    }

    /// <summary>Rebuilds only the window combo (e.g. when an action's name changes as the user types).</summary>
    private void RefreshLayoutWindowCombo()
    {
        WithoutEvents(RefreshLayoutWindowComboCore);
    }

    private void RefreshLayoutWindowComboCore()
    {
        var env = SelectedEnvironment;

        _layoutWindowCombo.BeginUpdate();
        try
        {
            _layoutWindowCombo.Items.Clear();
            if (env is not null)
            {
                foreach (var action in env.Actions)
                {
                    if (action.Kind == ActionKind.Application)
                    {
                        _layoutWindowCombo.Items.Add(new LayoutWindowItem(action));
                    }
                }
            }
            _layoutWindowCombo.SelectedIndex = FindLayoutWindowComboIndex(_selectedActionId);
        }
        finally
        {
            _layoutWindowCombo.EndUpdate();
        }
    }

    private int FindLayoutWindowComboIndex(string? actionId)
    {
        if (actionId is null) return -1;
        for (var i = 0; i < _layoutWindowCombo.Items.Count; i++)
        {
            if (_layoutWindowCombo.Items[i] is LayoutWindowItem item &&
                string.Equals(item.Value.Id, actionId, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private static string DescribeDisplay(DisplayInfo display, int index)
    {
        var title = LayoutGeometry.GetDisplayTitle(display, index);
        // Markers are drawn on the canvas captions; keeping the combo short avoids truncation.
        return $"{title} — {display.Width} × {display.Height}";
    }

    private void RefreshPlacementFieldsCore()
    {
        var action = SelectedAction;
        var displays = GetDisplaysSnapshot();
        var placement = action?.Placement;
        var hasPlacement = placement is not null;

        DisplayInfo? placementDisplay = null;
        if (hasPlacement)
        {
            placementDisplay = LayoutGeometry.FindDisplayById(displays, placement!.DisplayId);
        }

        // Display combo: connected displays plus a warning entry for a missing/no display.
        _displayCombo.BeginUpdate();
        try
        {
            _displayCombo.Items.Clear();
            if (hasPlacement)
            {
                if (placementDisplay is null)
                {
                    _displayCombo.Items.Add(new DisplayChoice(null,
                        string.IsNullOrWhiteSpace(placement!.DisplayId)
                            ? "(no display selected)"
                            : $"⚠ Missing display — {placement.DisplayId}"));
                }

                for (var i = 0; i < displays.Length; i++)
                {
                    var display = displays[i];
                    if (!LayoutGeometry.IsUsable(display)) continue;
                    var choice = new DisplayChoice(display, DescribeDisplay(display, i));
                    _displayCombo.Items.Add(choice);
                    if (ReferenceEquals(display, placementDisplay)) _displayCombo.SelectedItem = choice;
                }

                if (placementDisplay is null && _displayCombo.Items.Count > 0) _displayCombo.SelectedIndex = 0;
            }
            else
            {
                _displayCombo.SelectedIndex = -1;
            }
        }
        finally
        {
            _displayCombo.EndUpdate();
        }

        var hasDisplay = hasPlacement && placementDisplay is not null;
        var hasUsableDisplay = displays.Any(LayoutGeometry.IsUsable);
        var isApplication = action is not null && action.Kind == ActionKind.Application;

        _displayCombo.Enabled = hasPlacement && hasUsableDisplay;
        _numLayoutX.Enabled = hasDisplay;
        _numLayoutY.Enabled = hasDisplay;
        _numLayoutW.Enabled = hasDisplay;
        _numLayoutH.Enabled = hasDisplay;
        _placementStateCombo.Enabled = hasPlacement;

        if (hasPlacement)
        {
            var p = placement!;
            _numLayoutX.Value = ToPercentValue(_numLayoutX, p.X);
            _numLayoutY.Value = ToPercentValue(_numLayoutY, p.Y);
            _numLayoutW.Value = ToPercentValue(_numLayoutW, p.Width);
            _numLayoutH.Value = ToPercentValue(_numLayoutH, p.Height);
            _placementStateCombo.SelectedItem = Enum.IsDefined(p.State) ? p.State : null;
            if (!Enum.IsDefined(p.State)) _placementStateCombo.SelectedIndex = -1;
        }
        else
        {
            _numLayoutX.Value = 0M;
            _numLayoutY.Value = 0M;
            _numLayoutW.Value = _numLayoutW.Minimum;
            _numLayoutH.Value = _numLayoutH.Minimum;
            _placementStateCombo.SelectedIndex = -1;
        }

        if (!isApplication)
        {
            _layoutIncludeButton.Text = "Add to layout";
            _layoutIncludeButton.Enabled = false;
        }
        else if (hasPlacement)
        {
            _layoutIncludeButton.Text = "Remove from layout";
            _layoutIncludeButton.Enabled = true;
        }
        else
        {
            _layoutIncludeButton.Text = "Add to layout";
            _layoutIncludeButton.Enabled = action!.Enabled && hasUsableDisplay;
        }

        _layoutHintLabel.Text = ComposeLayoutHint(action, placementDisplay, hasUsableDisplay);
    }

    private static string ComposeLayoutHint(EnvironmentAction? action, DisplayInfo? placementDisplay, bool hasUsableDisplay)
    {
        if (action is null)
        {
            return "Select an Application window in the Window list to view and edit its placement. X/Y/Width/Height are percentages of the target display's work area.";
        }
        if (action.Kind != ActionKind.Application)
        {
            return "Only Application actions can have a window placement. Choose an Application window in the list, or add one on the Actions tab.";
        }
        if (action.Placement is null)
        {
            if (!hasUsableDisplay)
            {
                return "No connected display is available. Connect a display and click Refresh displays on the Settings tab before adding this window to the layout.";
            }
            return action.Enabled
                ? "This window is not in the layout. Click Add to layout to create a starting rectangle on the primary/first display — then move or resize it here."
                : "This window is disabled, so it is not drawn and cannot be added to the layout. Enable it on the Actions tab first.";
        }
        if (placementDisplay is null)
        {
            return string.IsNullOrWhiteSpace(action.Placement.DisplayId)
                ? "This placement has no target display. Choose a connected display in the Display list so the rectangle can be shown and edited."
                : "The saved display for this window is not connected. Choose a connected display in the Display list to repair the placement, or remove it from the layout.";
        }
        return "Drag the window on the canvas or edit the fields; both describe the same placement. X/Y/Width/Height are percentages of the target display's work area, and the rectangle is always kept inside it.";
    }

    private static decimal ToPercentValue(NumericUpDown numeric, double fraction)
    {
        if (!double.IsFinite(fraction)) fraction = 0;
        var percent = Math.Round(Math.Clamp(fraction, 0.0, 1.0) * 100.0, 2, MidpointRounding.AwayFromZero);
        var value = (decimal)percent;
        return Math.Clamp(value, numeric.Minimum, numeric.Maximum);
    }

    private void RefreshLayoutWarnings()
    {
        WithoutEvents(RefreshLayoutWarningsCore);
    }

    private void RefreshLayoutWarningsCore()
    {
        var env = SelectedEnvironment;
        if (env is null)
        {
            _layoutWarningsLabel.Text = "";
            _layoutWarningsLabel.Visible = false;
            return;
        }

        var displays = GetDisplaysSnapshot();
        var missing = new List<EnvironmentAction>();
        foreach (var action in env.Actions)
        {
            if (action.Placement is { } placement &&
                LayoutGeometry.FindDisplayById(displays, placement.DisplayId) is null)
            {
                missing.Add(action);
            }
        }

        string? message = null;
        if (!displays.Any(LayoutGeometry.IsUsable))
        {
            message = "No displays detected. Connect a display, then click Refresh displays on the Settings tab." +
                      (missing.Count > 0 ? $" {missing.Count} saved placement(s) cannot be shown." : "");
        }
        else if (missing.Count > 0)
        {
            var names = string.Join(", ", missing.Take(3).Select(a =>
                string.IsNullOrWhiteSpace(a.Name) ? "(unnamed window)" : a.Name.Trim()));
            var more = missing.Count > 3 ? $", +{missing.Count - 3} more" : "";
            message = (missing.Count == 1 ? "1 placement is" : $"{missing.Count} placements are") +
                      $" on a display that is not connected: {names}{more}. " +
                      "Choose a connected display for it on the right, or remove it from the layout.";
        }

        _layoutWarningsLabel.Text = message ?? "";
        _layoutWarningsLabel.Visible = message is not null;
    }

    // ------------------------------------------------------------------ layout tab: interaction

    private void SyncLayoutToSelectedAction(bool updateCanvasSelection)
    {
        WithoutEvents(() =>
        {
            if (updateCanvasSelection)
            {
                _layoutCanvas.SelectedActionId = SelectedAction is { Kind: ActionKind.Application } ? _selectedActionId : null;
            }
            _layoutWindowCombo.SelectedIndex = FindLayoutWindowComboIndex(_selectedActionId);
            RefreshPlacementFieldsCore();
            RefreshLayoutWarningsCore();
        });
    }

    private void LayoutWindowCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        if (_layoutWindowCombo.SelectedItem is not LayoutWindowItem item) return;

        var id = item.Value.Id;
        if (string.Equals(id, _selectedActionId, StringComparison.Ordinal)) return;

        _selectedActionId = id;
        WithoutEvents(() =>
        {
            SelectActionInListViewCore(id);
            _layoutCanvas.SelectedActionId = SelectedAction is { Kind: ActionKind.Application } ? id : null;
            RefreshPlacementFieldsCore();
            RefreshLayoutWarningsCore();
        });
        UpdateActionButtons();
    }

    private void LayoutCanvas_SelectedActionChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var id = _layoutCanvas.SelectedActionId;
        if (string.Equals(id, _selectedActionId, StringComparison.Ordinal)) return;

        _selectedActionId = id;
        WithoutEvents(() =>
        {
            SelectActionInListViewCore(id);
            _layoutWindowCombo.SelectedIndex = FindLayoutWindowComboIndex(id);
            RefreshPlacementFieldsCore();
            RefreshLayoutWarningsCore();
        });
        UpdateActionButtons();
    }

    private void LayoutCanvas_PlacementChanged(object? sender, LayoutPlacementChangedEventArgs e)
    {
        if (_loading) return;
        if (!string.Equals(e.ActionId, _selectedActionId, StringComparison.Ordinal)) return;

        WithoutEvents(() =>
        {
            RefreshPlacementFieldsCore();
            UpdateActionPlacementRowCore(e.ActionId);
        });
        MarkDirty();
    }

    private void DisplayCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var action = SelectedAction;
        var placement = action?.Placement;
        if (action is null || placement is null) return;
        if (_displayCombo.SelectedItem is not DisplayChoice { Display: { } display } choice) return;
        if (string.Equals(placement.DisplayId, display.Id, StringComparison.Ordinal)) return;

        placement.DisplayId = display.Id;
        RefreshLayoutUi();
        RefreshActionList();
        MarkDirty();
    }

    private void PlacementStateCombo_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var action = SelectedAction;
        var placement = action?.Placement;
        if (action is null || placement is null) return;
        if (_placementStateCombo.SelectedItem is not PlacementState state) return;
        if (placement.State == state) return;

        placement.State = state;
        _layoutCanvas.Invalidate();
        WithoutEvents(() => UpdateActionPlacementRowCore(action.Id));
        MarkDirty();
    }

    private void LayoutNumeric_ValueChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        var action = SelectedAction;
        var placement = action?.Placement;
        if (action is null || placement is null) return;

        var displays = GetDisplaysSnapshot();
        if (LayoutGeometry.FindDisplayById(displays, placement.DisplayId) is null) return;

        var numeric = sender as NumericUpDown;
        if (numeric is null) return;
        var fraction = (double)numeric.Value / 100.0;

        // Edit only the field the user touched so the other stored fractions stay exact.
        if (ReferenceEquals(numeric, _numLayoutX))
        {
            placement.X = Math.Clamp(fraction, 0.0, Math.Max(0.0, 1.0 - placement.Width));
        }
        else if (ReferenceEquals(numeric, _numLayoutY))
        {
            placement.Y = Math.Clamp(fraction, 0.0, Math.Max(0.0, 1.0 - placement.Height));
        }
        else if (ReferenceEquals(numeric, _numLayoutW))
        {
            var max = 1.0 - placement.X;
            if (max < LayoutGeometry.MinWindowFraction)
            {
                // Repair an invalid/crowded X so a usable minimum width fits.
                placement.X = 1.0 - LayoutGeometry.MinWindowFraction;
                max = LayoutGeometry.MinWindowFraction;
            }
            placement.Width = Math.Clamp(fraction, LayoutGeometry.MinWindowFraction, max);
        }
        else if (ReferenceEquals(numeric, _numLayoutH))
        {
            var max = 1.0 - placement.Y;
            if (max < LayoutGeometry.MinWindowFraction)
            {
                placement.Y = 1.0 - LayoutGeometry.MinWindowFraction;
                max = LayoutGeometry.MinWindowFraction;
            }
            placement.Height = Math.Clamp(fraction, LayoutGeometry.MinWindowFraction, max);
        }
        else
        {
            return;
        }

        WithoutEvents(() =>
        {
            // Pull all four fields back into agreement (clamped values update immediately).
            _numLayoutX.Value = ToPercentValue(_numLayoutX, placement.X);
            _numLayoutY.Value = ToPercentValue(_numLayoutY, placement.Y);
            _numLayoutW.Value = ToPercentValue(_numLayoutW, placement.Width);
            _numLayoutH.Value = ToPercentValue(_numLayoutH, placement.Height);
            UpdateActionPlacementRowCore(action.Id);
        });
        _layoutCanvas.Invalidate();
        MarkDirty();
    }

    private void UpdateActionPlacementRowCore(string actionId)
    {
        var env = SelectedEnvironment;
        if (env is null) return;
        var action = env.Actions.FirstOrDefault(a => string.Equals(a.Id, actionId, StringComparison.Ordinal));
        if (action is null) return;

        var displays = GetDisplaysSnapshot();
        foreach (ListViewItem item in _actionList.Items)
        {
            if (!string.Equals(item.Tag as string, actionId, StringComparison.Ordinal)) continue;
            if (item.SubItems.Count >= 5)
            {
                item.SubItems[1].Text = ActionKindText.Label(action.Kind);
                item.SubItems[2].Text = string.IsNullOrWhiteSpace(action.Target) ? "—" : action.Target;
                item.SubItems[3].Text = ActionKindText.PlacementStatus(action, displays);
                item.SubItems[4].Text = action.Enabled ? "Yes" : "No";
            }
            item.ToolTipText = string.IsNullOrWhiteSpace(action.Target) ? "" : action.Target;
            break;
        }
    }

    private void LayoutIncludeButton_Click(object? sender, EventArgs e)
    {
        var action = SelectedAction;
        if (action is null || action.Kind != ActionKind.Application) return;

        if (action.Placement is not null)
        {
            action.Placement = null;
        }
        else
        {
            if (!action.Enabled)
            {
                SetStatus("Enable this Application action on the Actions tab before adding it to the layout.", UiTheme.WarningText);
                return;
            }

            var display = LayoutGeometry.PickStartingDisplay(GetDisplaysSnapshot());
            if (display is null)
            {
                SetStatus("No usable display is connected, so a rectangle cannot be created.", UiTheme.WarningText);
                return;
            }

            // User-initiated only: no action ever gets a placement without this click or the dialog's checkbox.
            action.Placement = LayoutGeometry.CreateStartingPlacement(display);
        }

        RefreshLayoutUi();
        RefreshActionList();
        _layoutCanvas.Invalidate();
        MarkDirty();
    }
}
