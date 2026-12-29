using System.Drawing;
using IronManEnv.Core;

namespace IronManEnv.UI;

/// <summary>
/// Maps the virtual desktop (physical pixel coordinates from <see cref="DisplayInfo"/>) onto the
/// layout canvas. The transform is uniform so monitor arrangement and relative sizes stay real.
/// </summary>
public readonly record struct CanvasMap(double Scale, double OffsetX, double OffsetY, int VirtualLeft, int VirtualTop)
{
    public RectangleF ToCanvas(DisplayInfo display) =>
        new((float)(OffsetX + (display.X - VirtualLeft) * Scale),
            (float)(OffsetY + (display.Y - VirtualTop) * Scale),
            (float)(display.Width * Scale),
            (float)(display.Height * Scale));

    public RectangleF ToCanvas(PixelRect rect) =>
        new((float)(OffsetX + (rect.X - VirtualLeft) * Scale),
            (float)(OffsetY + (rect.Y - VirtualTop) * Scale),
            (float)(rect.Width * Scale),
            (float)(rect.Height * Scale));

    public RectangleF ToCanvas(DisplayInfo display, WindowPlacement placement) =>
        ToCanvas(LayoutGeometry.GetPlacementPixelRect(display, placement));

    public PointF ToVirtual(float canvasX, float canvasY) =>
        new((float)(VirtualLeft + (canvasX - OffsetX) / Scale),
            (float)(VirtualTop + (canvasY - OffsetY) / Scale));
}

/// <summary>
/// Pure geometry for the visual layout editor. Everything here is UI-independent and unit tested:
/// fit-to-canvas mapping, dropping windows onto other displays, edge clamping, and starting rects.
/// </summary>
public static class LayoutGeometry
{
    /// <summary>Smallest window extent (fraction of the display) the visual editor will produce.</summary>
    public const double MinWindowFraction = 0.03;

    public static bool IsUsable(DisplayInfo? display) =>
        display is not null && display.Width > 0 && display.Height > 0;

    public static List<DisplayInfo> GetUsableDisplays(IReadOnlyList<DisplayInfo>? displays)
    {
        var result = new List<DisplayInfo>();
        if (displays is null) return result;
        foreach (var display in displays)
        {
            if (IsUsable(display)) result.Add(display);
        }
        return result;
    }

    /// <summary>Union of all usable displays in virtual screen pixels, or an empty rect.</summary>
    public static PixelRect GetVirtualBounds(IReadOnlyList<DisplayInfo>? displays)
    {
        if (displays is null || displays.Count == 0) return new PixelRect(0, 0, 0, 0);

        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;
        foreach (var display in displays)
        {
            if (!IsUsable(display)) continue;
            left = Math.Min(left, display.X);
            top = Math.Min(top, display.Y);
            right = Math.Max(right, display.X + display.Width);
            bottom = Math.Max(bottom, display.Y + display.Height);
        }

        if (left == int.MaxValue) return new PixelRect(0, 0, 0, 0);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Builds a uniform fit-to-canvas map (centered, with the given padding). Returns false when
    /// there are no usable displays or no room to draw.
    /// </summary>
    public static bool TryCreateMap(IReadOnlyList<DisplayInfo>? displays, SizeF canvasSize, float padding, out CanvasMap map)
    {
        map = default;
        if (padding < 0) padding = 0;
        var bounds = GetVirtualBounds(displays);
        if (bounds.Width <= 0 || bounds.Height <= 0) return false;

        var usableWidth = canvasSize.Width - padding * 2f;
        var usableHeight = canvasSize.Height - padding * 2f;
        if (usableWidth <= 0 || usableHeight <= 0) return false;

        var scale = Math.Min(usableWidth / bounds.Width, usableHeight / bounds.Height);
        if (!double.IsFinite(scale) || scale <= 0) return false;

        var offsetX = padding + (usableWidth - bounds.Width * scale) / 2.0;
        var offsetY = padding + (usableHeight - bounds.Height * scale) / 2.0;
        map = new CanvasMap(scale, offsetX, offsetY, bounds.X, bounds.Y);
        return true;
    }

    public static DisplayInfo? FindDisplayById(IReadOnlyList<DisplayInfo>? displays, string? id)
    {
        if (displays is null || string.IsNullOrEmpty(id)) return null;
        foreach (var display in displays)
        {
            if (IsUsable(display) && string.Equals(display.Id, id, StringComparison.Ordinal)) return display;
        }
        return null;
    }

    /// <summary>Returns the display whose work area contains the virtual-pixel point.</summary>
    public static DisplayInfo? FindDisplayAt(IReadOnlyList<DisplayInfo>? displays, double virtualX, double virtualY)
    {
        if (displays is null) return null;
        foreach (var display in displays)
        {
            if (!IsUsable(display)) continue;
            if (virtualX >= display.X && virtualX < display.X + display.Width &&
                virtualY >= display.Y && virtualY < display.Y + display.Height)
            {
                return display;
            }
        }
        return null;
    }

    /// <summary>The primary usable display if one is connected, otherwise the first usable display.</summary>
    public static DisplayInfo? PickStartingDisplay(IReadOnlyList<DisplayInfo>? displays)
    {
        if (displays is null) return null;
        foreach (var display in displays)
        {
            if (IsUsable(display) && display.IsPrimary) return display;
        }
        foreach (var display in displays)
        {
            if (IsUsable(display)) return display;
        }
        return null;
    }

    public static PixelRect ClampToDisplay(DisplayInfo display, PixelRect rect)
    {
        var displayWidth = Math.Max(1, display.Width);
        var displayHeight = Math.Max(1, display.Height);
        var width = Math.Clamp(rect.Width, 1, displayWidth);
        var height = Math.Clamp(rect.Height, 1, displayHeight);
        var x = Math.Clamp(rect.X, display.X, display.X + displayWidth - width);
        var y = Math.Clamp(rect.Y, display.Y, display.Y + displayHeight - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>
    /// Pixel rect for a placement, always kept inside the display. Invalid loaded data is only
    /// clamped for drawing; the stored placement is not rewritten.
    /// </summary>
    public static PixelRect GetPlacementPixelRect(DisplayInfo display, WindowPlacement placement) =>
        ClampToDisplay(display, LayoutMath.ToPixels(display, placement));

    /// <summary>Normalizes fractions into a valid in-display rect (used before numeric edits).</summary>
    public static WindowPlacement NormalizePlacement(WindowPlacement placement)
    {
        var width = double.IsFinite(placement.Width) ? Math.Clamp(placement.Width, MinWindowFraction, 1.0) : 0.5;
        var height = double.IsFinite(placement.Height) ? Math.Clamp(placement.Height, MinWindowFraction, 1.0) : 0.5;
        var x = double.IsFinite(placement.X) ? Math.Clamp(placement.X, 0.0, 1.0 - width) : 0.0;
        var y = double.IsFinite(placement.Y) ? Math.Clamp(placement.Y, 0.0, 1.0 - height) : 0.0;

        return new WindowPlacement
        {
            DisplayId = placement.DisplayId ?? "",
            X = x,
            Y = y,
            Width = width,
            Height = height,
            State = placement.State
        };
    }

    public static WindowPlacement CreateStartingPlacement(DisplayInfo display) => new()
    {
        DisplayId = display.Id,
        X = 0.25,
        Y = 0.2,
        Width = 0.5,
        Height = 0.6,
        State = PlacementState.Normal
    };

    /// <summary>
    /// Result of dragging a window: keeps the grab point under the pointer, moves to whichever
    /// display the pointer is over (if any), and clamps the rectangle inside that work area.
    /// </summary>
    public static WindowPlacement MoveWithDrag(
        DisplayInfo originalDisplay,
        IReadOnlyList<DisplayInfo>? displays,
        WindowPlacement original,
        int pointerVirtualX,
        int pointerVirtualY,
        int grabOffsetX,
        int grabOffsetY)
    {
        if (!IsUsable(originalDisplay)) return NormalizePlacement(original);

        var target = FindDisplayAt(displays, pointerVirtualX, pointerVirtualY) ?? originalDisplay;
        if (!IsUsable(target)) target = originalDisplay;

        var startRect = GetPlacementPixelRect(originalDisplay, original);
        var width = Math.Clamp(startRect.Width, 1, target.Width);
        var height = Math.Clamp(startRect.Height, 1, target.Height);
        var left = Math.Clamp(pointerVirtualX - grabOffsetX, target.X, target.X + target.Width - width);
        var top = Math.Clamp(pointerVirtualY - grabOffsetY, target.Y, target.Y + target.Height - height);

        return new WindowPlacement
        {
            DisplayId = target.Id,
            X = (left - target.X) / (double)target.Width,
            Y = (top - target.Y) / (double)target.Height,
            Width = width / (double)target.Width,
            Height = height / (double)target.Height,
            State = original.State
        };
    }

    /// <summary>
    /// Result of dragging the bottom-right handle: top-left stays put, the size clamps between
    /// <see cref="MinWindowFraction"/> and the display's right/bottom edges. Never leaves the display.
    /// </summary>
    public static WindowPlacement ResizeWithDrag(DisplayInfo display, WindowPlacement original, int deltaVirtualX, int deltaVirtualY)
    {
        if (!IsUsable(display)) return NormalizePlacement(original);

        var rect = GetPlacementPixelRect(display, original);
        var minWidth = Math.Min(display.Width, Math.Max(1, (int)Math.Ceiling(display.Width * MinWindowFraction)));
        var minHeight = Math.Min(display.Height, Math.Max(1, (int)Math.Ceiling(display.Height * MinWindowFraction)));
        var maxWidth = Math.Max(1, display.X + display.Width - rect.X);
        var maxHeight = Math.Max(1, display.Y + display.Height - rect.Y);

        var width = Math.Clamp(rect.Width + deltaVirtualX, Math.Min(minWidth, maxWidth), maxWidth);
        var height = Math.Clamp(rect.Height + deltaVirtualY, Math.Min(minHeight, maxHeight), maxHeight);

        return new WindowPlacement
        {
            DisplayId = display.Id,
            X = (rect.X - display.X) / (double)display.Width,
            Y = (rect.Y - display.Y) / (double)display.Height,
            Width = width / (double)display.Width,
            Height = height / (double)display.Height,
            State = original.State
        };
    }

    /// <summary>Friendly display name: Label, then monitor name, then device name, then index.</summary>
    public static string GetDisplayTitle(DisplayInfo display, int index = 0)
    {
        if (!string.IsNullOrWhiteSpace(display.Label)) return display.Label.Trim();
        if (!string.IsNullOrWhiteSpace(display.MonitorName)) return display.MonitorName.Trim();
        if (!string.IsNullOrWhiteSpace(display.DeviceName)) return display.DeviceName.Trim();
        return $"Display {index + 1}";
    }

    /// <summary>PRIMARY / PORTRAIT / rotation markers for the visual display tile.</summary>
    public static string GetDisplayMarkers(DisplayInfo display)
    {
        var parts = new List<string>();
        if (display.IsPrimary) parts.Add("PRIMARY");
        if (display.IsPortrait) parts.Add("PORTRAIT");
        if (display.RotationDegrees != 0) parts.Add($"ROT {display.RotationDegrees}°");
        return string.Join(" · ", parts);
    }
}
