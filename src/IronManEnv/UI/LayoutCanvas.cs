using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using IronManEnv.Core;

namespace IronManEnv.UI;

public sealed class LayoutPlacementChangedEventArgs : EventArgs
{
    public LayoutPlacementChangedEventArgs(string actionId, WindowPlacement placement)
    {
        ActionId = actionId;
        Placement = placement;
    }

    public string ActionId { get; }

    /// <summary>The placement instance that now lives on the action (already clamped inside its display).</summary>
    public WindowPlacement Placement { get; }
}

/// <summary>
/// Custom-drawn, double-buffered visual layout editor. Displays are laid out by their real virtual
/// desktop coordinates scaled to fit; enabled Application actions with placements are draggable
/// rectangles. All edits mutate the draft <see cref="EnvironmentAction.Placement"/> objects and are
/// reported through <see cref="PlacementChanged"/>.
/// </summary>
public sealed class LayoutCanvas : Control
{
    private const int CanvasPadding = 16;
    private const float HandleSize = 9f;

    private enum DragMode
    {
        None,
        Move,
        Resize
    }

    private sealed class CanvasWindow
    {
        public required EnvironmentAction Action { get; init; }
        public required DisplayInfo Display { get; init; }
        public required RectangleF Rect { get; init; }
        public required WindowPlacement Placement { get; init; }
    }

    private IReadOnlyList<DisplayInfo> _displays = Array.Empty<DisplayInfo>();
    private IReadOnlyList<EnvironmentAction> _actions = Array.Empty<EnvironmentAction>();
    private string? _selectedActionId;

    private DragMode _dragMode;
    private string? _dragActionId;
    private DisplayInfo? _dragDisplay;
    private WindowPlacement? _dragOriginalPlacement;
    private PointF _dragStartCanvas;
    private int _grabOffsetX;
    private int _grabOffsetY;

    private Font? _smallFont;
    private Font? _titleFont;
    private Font? _windowFont;

    public LayoutCanvas()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        UpdateStyles();

        BackColor = UiTheme.CanvasBackground;
        TabStop = false;
        AccessibleName = "Visual layout canvas";
        AccessibleDescription =
            "Connected displays drawn to scale. Application windows are rectangles: drag a window to move it " +
            "(including onto another display), drag its bottom-right corner to resize. The fields on the right edit the same placement with the keyboard.";
        RecreateFonts();
    }

    /// <summary>Live detected displays (snapshot from the controller).</summary>
    public IReadOnlyList<DisplayInfo> Displays
    {
        get => _displays;
        set
        {
            var next = value ?? Array.Empty<DisplayInfo>();
            if (ReferenceEquals(next, _displays)) return;
            _displays = next;
            CancelDrag();
            Invalidate();
        }
    }

    /// <summary>The selected environment's action list. The canvas reads placements live from it.</summary>
    public IReadOnlyList<EnvironmentAction> Actions
    {
        get => _actions;
        set
        {
            var next = value ?? Array.Empty<EnvironmentAction>();
            if (ReferenceEquals(next, _actions)) return;
            _actions = next;
            CancelDrag();
            Invalidate();
        }
    }

    public string? SelectedActionId
    {
        get => _selectedActionId;
        set
        {
            var next = string.IsNullOrEmpty(value) ? null : value;
            if (_selectedActionId == next) return;
            _selectedActionId = next;
            Invalidate();
        }
    }

    /// <summary>Raised while dragging (and on mouse-up) whenever the placement was changed by the user.</summary>
    public event EventHandler<LayoutPlacementChangedEventArgs>? PlacementChanged;

    /// <summary>Raised when the user clicks a window rectangle or empty canvas in the layout.</summary>
    public event EventHandler? SelectedActionChanged;

    private void SelectAction(string? id)
    {
        var next = string.IsNullOrEmpty(id) ? null : id;
        if (_selectedActionId == next) return;
        _selectedActionId = next;
        Invalidate();
        SelectedActionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CancelDrag()
    {
        _dragMode = DragMode.None;
        _dragActionId = null;
        _dragDisplay = null;
        _dragOriginalPlacement = null;
        if (Capture) Capture = false;
    }

    // ---------------------------------------------------------------- painting

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var background = new SolidBrush(BackColor))
        {
            g.FillRectangle(background, ClientRectangle);
        }

        var usable = LayoutGeometry.GetUsableDisplays(_displays);
        if (usable.Count == 0)
        {
            DrawCenteredMessage(g,
                "No displays detected.\r\nConnected monitors appear here. Use Refresh displays on the Settings tab, then reconnect a monitor.");
            return;
        }

        if (!LayoutGeometry.TryCreateMap(usable, ClientSize, CanvasPadding, out var map))
        {
            DrawCenteredMessage(g, "The layout canvas is too small to draw the displays.");
            return;
        }

        for (var i = 0; i < usable.Count; i++)
        {
            DrawDisplayTile(g, map, usable[i]);
        }

        // Build captions first so window name chips can be placed around them.
        var captions = new List<DisplayCaption>();
        for (var i = 0; i < usable.Count; i++)
        {
            var caption = BuildDisplayCaption(g, map.ToCanvas(usable[i]), usable[i], i);
            if (caption is not null) captions.Add(caption);
        }

        var occupied = new List<RectangleF>(captions.Count);
        foreach (var caption in captions) occupied.Add(caption.Plate);

        var windows = GetVisibleWindows(map);
        foreach (var window in windows)
        {
            DrawWindow(g, window, occupied);
        }

        // Captions sit on top of window fills; window name chips were positioned to avoid them.
        foreach (var caption in captions)
        {
            DrawDisplayCaption(g, caption);
        }

        // The selected window's resize handle goes last so neither a caption nor a fill hides it.
        foreach (var window in windows)
        {
            if (string.Equals(window.Action.Id, _selectedActionId, StringComparison.Ordinal))
            {
                DrawResizeHandle(g, window.Rect);
            }
        }

        if (windows.Count == 0)
        {
            DrawHintBadge(g,
                "No windows in this environment's layout. Select an enabled Application action in the Window list and choose Add to layout.");
        }
    }

    private sealed class DisplayCaption
    {
        public RectangleF Plate { get; init; }
        public List<(string Text, Font Font, Color Color, int Height)> Lines { get; } = new();
    }

    private void DrawDisplayTile(Graphics g, CanvasMap map, DisplayInfo display)
    {
        var rect = map.ToCanvas(display);
        var radius = Math.Min(8f, Math.Max(1f, Math.Min(rect.Width, rect.Height) * 0.08f));

        using (var path = RoundedRect(rect, radius))
        using (var fill = new SolidBrush(UiTheme.DisplayFill))
        using (var border = new Pen(display.IsPrimary ? UiTheme.DisplayPrimary : UiTheme.DisplayBorder, display.IsPrimary ? 2f : 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }
    }

    /// <summary>
    /// Builds the bottom-left caption plate (title, work-area resolution, and PRIMARY/PORTRAIT/
    /// rotation markers). Lines that do not fit are dropped, and markers are split onto separate
    /// lines on narrow tiles. Returning the plate lets window name chips avoid covering it.
    /// </summary>
    private DisplayCaption? BuildDisplayCaption(Graphics g, RectangleF rect, DisplayInfo display, int index)
    {
        if (rect.Width < 42f || rect.Height < 26f) return null;

        var titleFont = _titleFont ?? Font;
        var smallFont = _smallFont ?? Font;
        var flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const float padding = 4f;
        var maxTextWidth = (int)Math.Floor(rect.Width - 6f - padding * 2f);
        if (maxTextWidth < 12) return null;

        int MeasureHeight(Font font) =>
            TextRenderer.MeasureText(g, "Ag", font, new Size(maxTextWidth, int.MaxValue), flags).Height;
        int MeasureWidth(string text, Font font) =>
            TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), flags).Width;

        var titleHeight = MeasureHeight(titleFont);
        var smallHeight = MeasureHeight(smallFont);
        var available = rect.Height - 8f;
        var lines = new List<(string Text, Font Font, Color Color, int Height)>();
        var height = 0;

        var title = LayoutGeometry.GetDisplayTitle(display, index);
        var resolution = $"{display.Width} × {display.Height}";

        void TryAddSmall(string text, Color color)
        {
            var gap = lines.Count > 0 ? 1 : 0;
            if (height + gap + smallHeight + 10f > available) return;
            height += gap + smallHeight;
            lines.Add((text, smallFont, color, smallHeight));
        }

        if (titleHeight + 10f <= available)
        {
            // Prefer one compact line such as "Display 2 · 1920 × 1032" so the caption plate
            // stays small. On narrower tiles use a smaller font for that line, then fall back to
            // separate title and resolution lines when even that does not fit.
            var combined = $"{title} · {display.Width}×{display.Height}";
            Font? combinedFont = null;
            var combinedHeight = titleHeight;
            if (MeasureWidth(combined, titleFont) <= maxTextWidth)
            {
                combinedFont = titleFont;
            }
            else if (_windowFont is { } windowFont && MeasureWidth(combined, windowFont) <= maxTextWidth)
            {
                combinedFont = windowFont;
                combinedHeight = MeasureHeight(windowFont);
            }
            else if (MeasureWidth(combined, smallFont) <= maxTextWidth)
            {
                combinedFont = smallFont;
                combinedHeight = smallHeight;
            }

            if (combinedFont is not null)
            {
                lines.Add((combined, combinedFont, UiTheme.CanvasText, combinedHeight));
                height = combinedHeight;
            }
            else
            {
                lines.Add((title, titleFont, UiTheme.CanvasText, titleHeight));
                height = titleHeight;
                TryAddSmall(resolution, UiTheme.CanvasMuted);
            }
        }

        var markers = LayoutGeometry.GetDisplayMarkers(display);
        if (markers.Length > 0)
        {
            var markerColor = display.IsPrimary ? UiTheme.DisplayPrimary : UiTheme.CanvasMuted;
            if (MeasureWidth(markers, smallFont) <= maxTextWidth)
            {
                TryAddSmall(markers, markerColor);
            }
            else
            {
                foreach (var marker in markers.Split(new[] { " · " }, StringSplitOptions.None))
                {
                    TryAddSmall(marker, markerColor);
                }
            }
        }

        if (lines.Count == 0) return null;

        var widest = 0;
        foreach (var line in lines)
        {
            widest = Math.Max(widest, MeasureWidth(line.Text, line.Font));
        }

        var plateWidth = Math.Min(rect.Width - 6f, widest + padding * 2f);
        var plateHeight = height + padding * 2f;
        var plate = new RectangleF(
            rect.Left + 4f,
            Math.Max(rect.Top + 2f, rect.Bottom - 4f - plateHeight),
            Math.Max(20f, plateWidth),
            plateHeight);

        var caption = new DisplayCaption { Plate = plate };
        caption.Lines.AddRange(lines);
        return caption;
    }

    private static void DrawDisplayCaption(Graphics g, DisplayCaption caption)
    {
        var plate = caption.Plate;
        const float padding = 4f;
        using (var path = RoundedRect(plate, 4f))
        using (var fill = new SolidBrush(Color.FromArgb(226, 15, 23, 42)))
        using (var border = new Pen(Color.FromArgb(110, UiTheme.DisplayBorder), 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        var y = plate.Y + padding;
        var flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        foreach (var line in caption.Lines)
        {
            var lineRect = new Rectangle(
                (int)Math.Round(plate.X + padding),
                (int)Math.Round(y),
                Math.Max(4, (int)Math.Round(plate.Width - padding * 2f)),
                line.Height);
            TextRenderer.DrawText(g, line.Text, line.Font, lineRect, line.Color, flags);
            y += line.Height + 1f;
        }
    }

    private void DrawWindow(Graphics g, CanvasWindow window, List<RectangleF> occupied)
    {
        var rect = window.Rect;
        var selected = string.Equals(window.Action.Id, _selectedActionId, StringComparison.Ordinal);

        using (var path = RoundedRect(rect, 4f))
        using (var fill = new SolidBrush(selected ? UiTheme.WindowFillSelected : UiTheme.WindowFill))
        using (var border = new Pen(selected ? UiTheme.WindowBorderSelected : UiTheme.WindowBorder, selected ? 2.2f : 1.2f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        DrawWindowLabel(g, window, rect, occupied);

        // The resize handle is drawn after captions in OnPaint, so it is never hidden.
    }

    private static void DrawResizeHandle(Graphics g, RectangleF rect)
    {
        var handle = GetHandleRect(rect);
        using var handleBrush = new SolidBrush(UiTheme.HandleFill);
        using var handlePen = new Pen(UiTheme.HandleBorder, 1f);
        g.FillRectangle(handleBrush, handle);
        g.DrawRectangle(handlePen, handle.X, handle.Y, handle.Width, handle.Height);
    }

    /// <summary>
    /// Dark name chip inside a window rectangle: bold name plus (when there is room) the size in
    /// percent and a non-normal state marker. The chip prefers the top-left corner and moves to
    /// another corner when that would cover a display caption or an already placed name chip.
    /// </summary>
    private void DrawWindowLabel(Graphics g, CanvasWindow window, RectangleF rect, List<RectangleF> occupied)
    {
        if (rect.Width < 22f || rect.Height < 16f) return;

        var nameFont = _windowFont ?? Font;
        var smallFont = _smallFont ?? Font;
        var flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        var maxChipWidth = (float)Math.Floor(rect.Width - 6f);
        var maxTextWidth = (int)Math.Floor(maxChipWidth - 10f);
        if (maxTextWidth < 8) return;

        int LineHeight(Font font) =>
            TextRenderer.MeasureText(g, "Ag", font, new Size(maxTextWidth, int.MaxValue), flags).Height;
        int TextWidth(string text, Font font) =>
            TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), flags).Width;

        var name = string.IsNullOrWhiteSpace(window.Action.Name) ? "(unnamed window)" : window.Action.Name;
        var nameHeight = LineHeight(nameFont);
        if (nameHeight + 6f > rect.Height) return;

        var lines = new List<(string Text, Font Font, Color Color)>
        {
            (name, nameFont, UiTheme.CanvasText)
        };
        var textHeight = nameHeight;
        var widest = TextWidth(name, nameFont);

        if (rect.Width >= 60f && rect.Height >= 30f)
        {
            var smallHeight = LineHeight(smallFont);
            if (textHeight + 1 + smallHeight + 6f <= rect.Height - 6f)
            {
                var detail = string.Create(CultureInfo.InvariantCulture,
                    $"{window.Placement.Width * 100:0}% × {window.Placement.Height * 100:0}%");
                detail += window.Placement.State switch
                {
                    PlacementState.Maximized => " · maximized",
                    PlacementState.Minimized => " · minimized",
                    _ => ""
                };
                lines.Add((detail, smallFont, UiTheme.CanvasMuted));
                textHeight += 1 + smallHeight;
                widest = Math.Max(widest, TextWidth(detail, smallFont));
            }
        }

        var chipWidth = Math.Max(18f, Math.Min(maxChipWidth, widest + 10f));
        var chipHeight = textHeight + 6f;
        var selected = string.Equals(window.Action.Id, _selectedActionId, StringComparison.Ordinal);

        // First collision-free corner for a chip of the given size (top-left first). The selected
        // window skips the bottom-right corner because its resize handle lives there.
        PointF PickOrigin(float width, float height, out bool free)
        {
            var candidates = new List<PointF>
            {
                new PointF(rect.X + 3f, rect.Y + 3f),
                new PointF(rect.X + 3f, rect.Bottom - 3f - height),
                new PointF(rect.Right - 3f - width, rect.Y + 3f)
            };
            if (!selected) candidates.Add(new PointF(rect.Right - 3f - width, rect.Bottom - 3f - height));

            foreach (var candidate in candidates)
            {
                var test = new RectangleF(candidate.X, candidate.Y, width, height);
                var blocked = false;
                foreach (var other in occupied)
                {
                    if (!test.IntersectsWith(RectangleF.Inflate(other, 2f, 2f))) continue;
                    blocked = true;
                    break;
                }
                if (blocked) continue;
                free = true;
                return candidate;
            }
            free = false;
            return candidates[0];
        }

        var origin = PickOrigin(chipWidth, chipHeight, out var free);
        if (!free && lines.Count > 1)
        {
            // No room for the two-line chip without covering a caption or another name:
            // fall back to the name-only chip and try again.
            lines.RemoveRange(1, lines.Count - 1);
            textHeight = nameHeight;
            chipHeight = nameHeight + 6f;
            chipWidth = Math.Max(18f, Math.Min(maxChipWidth, TextWidth(name, nameFont) + 10f));
            origin = PickOrigin(chipWidth, chipHeight, out _);
        }

        var chip = new RectangleF(origin.X, origin.Y, chipWidth, chipHeight);
        occupied.Add(chip);

        using (var path = RoundedRect(chip, 3.5f))
        using (var fill = new SolidBrush(Color.FromArgb(205, 15, 23, 42)))
        {
            g.FillPath(fill, path);
        }

        var y = chip.Y + 3f;
        foreach (var line in lines)
        {
            var lineHeight = LineHeight(line.Font);
            var lineRect = new Rectangle(
                (int)Math.Round(chip.X + 5f),
                (int)Math.Round(y),
                Math.Max(4, (int)Math.Round(chip.Width - 10f)),
                lineHeight);
            TextRenderer.DrawText(g, line.Text, line.Font, lineRect, line.Color, flags);
            y += lineHeight + 1f;
        }
    }

    private void DrawCenteredMessage(Graphics g, string message)
    {
        var rect = Rectangle.Inflate(ClientRectangle, -24, -24);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        TextRenderer.DrawText(g, message, _smallFont ?? Font, rect, UiTheme.CanvasMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    private void DrawHintBadge(Graphics g, string message)
    {
        var font = _smallFont ?? Font;
        var maxWidth = Math.Max(80, ClientSize.Width - 40);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;
        var size = TextRenderer.MeasureText(g, message, font, new Size(maxWidth - 16, int.MaxValue), flags);
        var width = Math.Min(maxWidth, size.Width + 16);
        var height = size.Height + 10;
        // Top-left, where display captions (bottom-left) cannot collide with the hint.
        var badge = new Rectangle(16, 14, Math.Max(40, width), height);

        using (var path = RoundedRect(badge, 5f))
        using (var brush = new SolidBrush(Color.FromArgb(225, 17, 24, 39)))
        {
            g.FillPath(brush, path);
        }

        var textRect = new Rectangle(badge.X + 8, badge.Y + 5, badge.Width - 16, badge.Height - 10);
        TextRenderer.DrawText(g, message, font, textRect, UiTheme.CanvasMuted, flags);
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Max(1f, radius * 2f);
        if (rect.Width < diameter || rect.Height < diameter)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = diameter;
        path.AddArc(rect.X, rect.Y, arc, arc, 180, 90);
        path.AddArc(rect.Right - arc, rect.Y, arc, arc, 270, 90);
        path.AddArc(rect.Right - arc, rect.Bottom - arc, arc, arc, 0, 90);
        path.AddArc(rect.X, rect.Bottom - arc, arc, arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ---------------------------------------------------------------- hit testing / interaction

    private bool TryGetMap(out CanvasMap map) =>
        LayoutGeometry.TryCreateMap(LayoutGeometry.GetUsableDisplays(_displays), ClientSize, CanvasPadding, out map);

    private List<CanvasWindow> GetVisibleWindows(CanvasMap map)
    {
        var windows = new List<CanvasWindow>();
        foreach (var action in _actions)
        {
            if (action is null || !action.Enabled || action.Kind != ActionKind.Application ||
                action.Placement is not { } placement)
            {
                continue;
            }

            var display = LayoutGeometry.FindDisplayById(_displays, placement.DisplayId);
            if (display is null) continue;

            var rect = map.ToCanvas(display, placement);
            if (rect.Width < 1f || rect.Height < 1f) continue;

            windows.Add(new CanvasWindow { Action = action, Display = display, Rect = rect, Placement = placement });
        }

        // Draw the selected window (and therefore its name chip) last, on top of the others, and
        // let reverse hit-testing pick it first when rectangles overlap.
        var selectedIndex = windows.FindIndex(w => string.Equals(w.Action.Id, _selectedActionId, StringComparison.Ordinal));
        if (selectedIndex >= 0 && selectedIndex != windows.Count - 1)
        {
            var selected = windows[selectedIndex];
            windows.RemoveAt(selectedIndex);
            windows.Add(selected);
        }
        return windows;
    }

    private EnvironmentAction? FindAction(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var action in _actions)
        {
            if (action is not null && string.Equals(action.Id, id, StringComparison.Ordinal)) return action;
        }
        return null;
    }

    private bool HitTest(Point point, out EnvironmentAction? action, out DisplayInfo? display, out RectangleF rect)
    {
        action = null;
        display = null;
        rect = default;
        if (!TryGetMap(out var map)) return false;

        var windows = GetVisibleWindows(map);
        for (var i = windows.Count - 1; i >= 0; i--)
        {
            var window = windows[i];
            if (!window.Rect.Contains(point)) continue;
            action = window.Action;
            display = window.Display;
            rect = window.Rect;
            return true;
        }
        return false;
    }

    private static RectangleF GetHandleRect(RectangleF rect)
    {
        var size = Math.Min(HandleSize, Math.Max(4f, Math.Min(rect.Width, rect.Height) * 0.35f));
        return new RectangleF(rect.Right - size - 1f, rect.Bottom - size - 1f, size + 1f, size + 1f);
    }

    private bool IsOnResizeHandle(RectangleF rect, Point point)
    {
        var handle = GetHandleRect(rect);
        handle.Inflate(4f, 4f);
        return handle.Contains(point);
    }

    private static bool PlacementsEqual(WindowPlacement a, WindowPlacement b) =>
        string.Equals(a.DisplayId, b.DisplayId, StringComparison.Ordinal) &&
        a.X.Equals(b.X) && a.Y.Equals(b.Y) &&
        a.Width.Equals(b.Width) && a.Height.Equals(b.Height) &&
        a.State == b.State;

    private static WindowPlacement CopyPlacement(WindowPlacement p) => new()
    {
        DisplayId = p.DisplayId,
        X = p.X,
        Y = p.Y,
        Width = p.Width,
        Height = p.Height,
        State = p.State
    };

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();

        if (!TryGetMap(out var map)) return;

        if (!HitTest(e.Location, out var action, out var display, out var rect) ||
            action is null || display is null || action.Placement is null)
        {
            CancelDrag();
            SelectAction(null);
            return;
        }

        SelectAction(action.Id);
        CancelDrag();

        _dragActionId = action.Id;
        _dragDisplay = display;
        _dragOriginalPlacement = CopyPlacement(action.Placement);
        _dragStartCanvas = e.Location;

        if (IsOnResizeHandle(rect, e.Location))
        {
            _dragMode = DragMode.Resize;
        }
        else
        {
            _dragMode = DragMode.Move;
            var virtualPoint = map.ToVirtual(e.X, e.Y);
            var pixelRect = LayoutGeometry.GetPlacementPixelRect(display, action.Placement);
            _grabOffsetX = (int)Math.Round(virtualPoint.X - pixelRect.X);
            _grabOffsetY = (int)Math.Round(virtualPoint.Y - pixelRect.Y);
        }

        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragMode == DragMode.None)
        {
            UpdateHoverCursor(e.Location);
            return;
        }

        if (!TryGetMap(out var map) || _dragOriginalPlacement is null || _dragDisplay is null ||
            FindAction(_dragActionId) is not { Placement: not null } action)
        {
            CancelDrag();
            Invalidate();
            return;
        }

        WindowPlacement updated;
        if (_dragMode == DragMode.Move)
        {
            var virtualPoint = map.ToVirtual(e.X, e.Y);
            updated = LayoutGeometry.MoveWithDrag(
                _dragDisplay,
                _displays,
                _dragOriginalPlacement,
                (int)Math.Round(virtualPoint.X),
                (int)Math.Round(virtualPoint.Y),
                _grabOffsetX,
                _grabOffsetY);
        }
        else
        {
            var deltaX = (int)Math.Round((e.X - _dragStartCanvas.X) / map.Scale);
            var deltaY = (int)Math.Round((e.Y - _dragStartCanvas.Y) / map.Scale);
            updated = LayoutGeometry.ResizeWithDrag(_dragDisplay, _dragOriginalPlacement, deltaX, deltaY);
        }

        if (PlacementsEqual(action.Placement!, updated)) return;

        action.Placement = updated;
        Invalidate();
        PlacementChanged?.Invoke(this, new LayoutPlacementChangedEventArgs(action.Id, updated));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || _dragMode == DragMode.None) return;

        CancelDrag();
        UpdateHoverCursor(e.Location);
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _dragActionId = null;
            _dragDisplay = null;
            _dragOriginalPlacement = null;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragMode == DragMode.None) Cursor = Cursors.Default;
    }

    private void UpdateHoverCursor(Point point)
    {
        var cursor = Cursors.Default;
        if (HitTest(point, out var action, out _, out var rect) && action is not null)
        {
            cursor = string.Equals(action.Id, _selectedActionId, StringComparison.Ordinal) &&
                     IsOnResizeHandle(rect, point)
                ? Cursors.SizeNWSE
                : Cursors.SizeAll;
        }
        Cursor = cursor;
    }

    // ---------------------------------------------------------------- fonts / disposal

    private void RecreateFonts()
    {
        _smallFont?.Dispose();
        _titleFont?.Dispose();
        _windowFont?.Dispose();

        var family = Font.FontFamily;
        _smallFont = new Font(family, 8.25f, FontStyle.Regular);
        _titleFont = new Font(family, 10.5f, FontStyle.Bold);
        _windowFont = new Font(family, 9.5f, FontStyle.Bold);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        if (!IsDisposed) RecreateFonts();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dragMode = DragMode.None;
            _smallFont?.Dispose();
            _titleFont?.Dispose();
            _windowFont?.Dispose();
            _smallFont = null;
            _titleFont = null;
            _windowFont = null;
        }
        base.Dispose(disposing);
    }
}
