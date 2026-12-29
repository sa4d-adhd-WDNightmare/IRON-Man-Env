using System.Drawing;
using System.Windows.Forms;

namespace IronManEnv.UI;

/// <summary>
/// Small helpers for building label/field grids programmatically. The label column sizes itself,
/// the field column takes the remaining width, and the optional third column holds a button.
/// </summary>
internal static class GridLayout
{
    public static TableLayoutPanel CreateFormGrid(bool withButtonColumn = true)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = withButtonColumn ? 3 : 2,
            RowCount = 0,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 6, 0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        if (withButtonColumn) grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return grid;
    }

    public static int AddRow(TableLayoutPanel grid, string labelText, Control field, Control? button = null, float? height = null)
    {
        var row = grid.RowCount;
        grid.RowCount = row + 1;
        grid.RowStyles.Add(height.HasValue
            ? new RowStyle(SizeType.Absolute, height.Value)
            : new RowStyle(SizeType.AutoSize));

        var label = UiTheme.FieldLabel(labelText);
        label.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        label.Margin = new Padding(0, 7, 10, 3);
        grid.Controls.Add(label, 0, row);

        var anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        if (height.HasValue) anchor |= AnchorStyles.Bottom;
        field.Anchor = anchor;
        field.Margin = new Padding(3, 2, 3, 4);
        grid.Controls.Add(field, 1, row);

        if (button is not null && grid.ColumnCount >= 3)
        {
            button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            button.Margin = new Padding(6, 1, 0, 4);
            if (button is Button b)
            {
                b.AutoSize = true;
                b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                b.MinimumSize = new Size(72, 27);
            }
            grid.Controls.Add(button, 2, row);
        }
        else
        {
            grid.SetColumnSpan(field, grid.ColumnCount - 1);
        }

        return row;
    }

    public static int AddHeading(TableLayoutPanel grid, string text, float size = 10.5f)
    {
        var row = grid.RowCount;
        grid.RowCount = row + 1;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var label = UiTheme.Heading(text, size);
        label.Margin = new Padding(0, 10, 0, 2);
        label.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        grid.Controls.Add(label, 0, row);
        grid.SetColumnSpan(label, grid.ColumnCount);
        return row;
    }

    public static int AddNote(TableLayoutPanel grid, string text, Color? color = null, float topMargin = 1f)
    {
        var row = grid.RowCount;
        grid.RowCount = row + 1;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var label = UiTheme.Hint(text, color);
        label.AutoSize = true;
        label.Dock = DockStyle.Fill;
        label.Margin = new Padding(0, (int)Math.Round(topMargin), 0, 4);
        grid.Controls.Add(label, 0, row);
        grid.SetColumnSpan(label, grid.ColumnCount);
        return row;
    }

    /// <summary>Adds a control (check box, flow panel, dynamic wrapping label…) across all columns.</summary>
    public static int AddWide(TableLayoutPanel grid, Control control, float topMargin = 4f, float bottomMargin = 4f)
    {
        var row = grid.RowCount;
        grid.RowCount = row + 1;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        control.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        control.Margin = new Padding(0, (int)Math.Round(topMargin), 0, (int)Math.Round(bottomMargin));
        grid.Controls.Add(control, 0, row);
        grid.SetColumnSpan(control, grid.ColumnCount);
        return row;
    }

    public static int AddWrappingLabel(TableLayoutPanel grid, Label label, float topMargin = 1f, float bottomMargin = 4f)
    {
        label.AutoSize = true;
        label.Dock = DockStyle.Fill;
        return AddWide(grid, label, topMargin, bottomMargin);
    }

    public static Label MakeWrappingLabel(string text = "") => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        ForeColor = UiTheme.HintText,
        BackColor = Color.Transparent
    };
}
