namespace IronManEnv.Core;

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

public static class LayoutMath
{
    public static PixelRect ToPixels(DisplayInfo display, WindowPlacement placement)
    {
        var x = display.X + (int)Math.Round(Math.Clamp(placement.X, 0, 1) * display.Width);
        var y = display.Y + (int)Math.Round(Math.Clamp(placement.Y, 0, 1) * display.Height);
        var width = (int)Math.Round(Math.Clamp(placement.Width, 0, 1) * display.Width);
        var height = (int)Math.Round(Math.Clamp(placement.Height, 0, 1) * display.Height);
        return new PixelRect(x, y, Math.Max(1, width), Math.Max(1, height));
    }

    public static WindowPlacement FromPixels(DisplayInfo display, PixelRect rect, PlacementState state = PlacementState.Normal)
    {
        if (display.Width <= 0 || display.Height <= 0) return new WindowPlacement { DisplayId = display.Id, State = state };
        var x = Math.Clamp((rect.X - display.X) / (double)display.Width, 0, 1);
        var y = Math.Clamp((rect.Y - display.Y) / (double)display.Height, 0, 1);
        var w = Math.Clamp(rect.Width / (double)display.Width, 0.02, 1);
        var h = Math.Clamp(rect.Height / (double)display.Height, 0.02, 1);
        // Clamp the origin after the size is known so X + Width and Y + Height
        // always stay inside the display, even for zero/negative/oversized rects.
        x = Math.Clamp(x, 0, 1 - w);
        y = Math.Clamp(y, 0, 1 - h);
        return new WindowPlacement { DisplayId = display.Id, X = x, Y = y, Width = w, Height = h, State = state };
    }
}
