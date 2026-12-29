using System.Drawing;
using System.Windows.Forms;

namespace IronManEnv.UI;

/// <summary>Colours and tiny factory helpers shared by the window and its dialogs.</summary>
internal static class UiTheme
{
    // Header (dark banner over a light, native-looking editing surface).
    public static readonly Color HeaderBackground = Color.FromArgb(17, 24, 39);
    public static readonly Color HeaderText = Color.FromArgb(243, 244, 246);
    public static readonly Color HeaderMuted = Color.FromArgb(156, 163, 175);
    public static readonly Color ChipBackground = Color.FromArgb(31, 41, 55);
    public static readonly Color ChipIdle = Color.FromArgb(203, 213, 225);
    public static readonly Color ChipGood = Color.FromArgb(134, 239, 172);
    public static readonly Color ChipWarn = Color.FromArgb(253, 224, 71);
    public static readonly Color ChipBad = Color.FromArgb(252, 165, 165);

    // Editing surface.
    public static readonly Color PageBackground = Color.FromArgb(244, 246, 249);
    public static readonly Color Text = Color.FromArgb(15, 23, 42);
    public static readonly Color MutedText = Color.FromArgb(71, 85, 105);
    public static readonly Color HintText = Color.FromArgb(100, 116, 139);
    public static readonly Color DangerText = Color.FromArgb(185, 28, 28);
    public static readonly Color WarningText = Color.FromArgb(180, 83, 9);
    public static readonly Color SuccessText = Color.FromArgb(21, 128, 61);
    public static readonly Color ErrorBackground = Color.FromArgb(254, 242, 242);
    public static readonly Color SaveBarBackground = Color.FromArgb(241, 245, 249);

    // Canvas.
    public static readonly Color CanvasBackground = Color.FromArgb(15, 23, 42);
    public static readonly Color DisplayFill = Color.FromArgb(30, 41, 59);
    public static readonly Color DisplayBorder = Color.FromArgb(100, 116, 139);
    public static readonly Color DisplayPrimary = Color.FromArgb(245, 158, 11);
    public static readonly Color CanvasText = Color.FromArgb(241, 245, 249);
    public static readonly Color CanvasMuted = Color.FromArgb(148, 163, 184);
    public static readonly Color WindowFill = Color.FromArgb(150, 37, 99, 235);
    public static readonly Color WindowFillSelected = Color.FromArgb(200, 59, 130, 246);
    public static readonly Color WindowFillDisabled = Color.FromArgb(80, 71, 85, 105);
    public static readonly Color WindowBorder = Color.FromArgb(147, 197, 253);
    public static readonly Color WindowBorderSelected = Color.FromArgb(250, 204, 21);
    public static readonly Color HandleFill = Color.FromArgb(250, 204, 21);
    public static readonly Color HandleBorder = Color.FromArgb(66, 32, 6);

    public static Label Heading(string text, float size = 11.5f) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        Font = new Font("Segoe UI", size, FontStyle.Bold),
        ForeColor = Text,
        Margin = new Padding(0, 2, 0, 6)
    };

    public static Label Hint(string text, Color? color = null) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        ForeColor = color ?? HintText,
        Margin = new Padding(0, 1, 0, 5)
    };

    public static Label FieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        ForeColor = Text,
        Margin = new Padding(0, 5, 10, 3)
    };
}
