using System.Drawing;
using IronManEnv.Core;
using IronManEnv.UI;
using Xunit;

namespace IronManEnv.Tests.UI;

public sealed class LayoutGeometryTests
{
    // A plausible four-monitor setup: a laptop, a landscape Acer, a portrait-flipped Philips
    // to the left (negative X), and an Asus below/right. Pixel coordinates are virtual-desktop px.
    private static readonly DisplayInfo[] FourDisplays =
    {
        new() { Id = "laptop", Label = "Laptop", X = 0, Y = 0, Width = 1920, Height = 1080, IsPrimary = true },
        new() { Id = "acer", Label = "Acer", X = 1920, Y = 0, Width = 2560, Height = 1440 },
        new() { Id = "philips", Label = "Philips", X = -1080, Y = 0, Width = 1080, Height = 1920, IsPortrait = true, RotationDegrees = 270 },
        new() { Id = "asus", Label = "Asus", X = 1920, Y = 1440, Width = 2560, Height = 1440 }
    };

    private static DisplayInfo Laptop => FourDisplays[0];
    private static DisplayInfo Acer => FourDisplays[1];

    [Fact]
    public void Fit_map_keeps_real_arrangement_and_stays_inside_the_padded_canvas()
    {
        var displays = new[] { Laptop, Acer };
        var canvas = new SizeF(1000, 600);
        const float padding = 16f;

        Assert.True(LayoutGeometry.TryCreateMap(displays, canvas, padding, out var map));
        Assert.True(map.Scale > 0);

        var laptop = map.ToCanvas(Laptop);
        var acer = map.ToCanvas(Acer);

        foreach (var rect in new[] { laptop, acer })
        {
            Assert.InRange(rect.Left, padding - 0.01f, canvas.Width - padding + 0.01f);
            Assert.InRange(rect.Top, padding - 0.01f, canvas.Height - padding + 0.01f);
            Assert.True(rect.Right <= canvas.Width - padding + 0.01f, $"right={rect.Right}");
            Assert.True(rect.Bottom <= canvas.Height - padding + 0.01f, $"bottom={rect.Bottom}");
        }

        // Uniform scaling: widths and heights use the same factor.
        Assert.Equal(1920.0 * map.Scale, laptop.Width, 2);
        Assert.Equal(1080.0 * map.Scale, laptop.Height, 2);
        Assert.Equal(2560.0 * map.Scale, acer.Width, 2);
        Assert.Equal(1440.0 * map.Scale, acer.Height, 2);

        // The Acer sits exactly to the right of the laptop, as it does on the real desktop.
        Assert.Equal(laptop.Right, acer.Left, 2);
        Assert.Equal(laptop.Top, acer.Top, 2);
        Assert.True(acer.Width > laptop.Width);

        // The fit is limited by width here: the scale matches the usable width.
        Assert.Equal((1000f - padding * 2f) / 4480.0, map.Scale, 2);
    }

    [Fact]
    public void Fit_map_uses_negative_virtual_coordinates_for_a_monitor_left_of_primary()
    {
        var bounds = LayoutGeometry.GetVirtualBounds(FourDisplays);

        Assert.Equal(-1080, bounds.X);
        Assert.Equal(0, bounds.Y);
        // -1080 (Philips) .. 4480 (right edge of Acer/Asus) = 5560 virtual pixels.
        Assert.Equal(1080 + 1920 + 2560, bounds.Width);
        Assert.Equal(1440 + 1440, bounds.Height);

        Assert.True(LayoutGeometry.TryCreateMap(FourDisplays, new SizeF(900, 700), 12f, out var map));
        var philips = map.ToCanvas(FourDisplays[2]);
        var laptop = map.ToCanvas(FourDisplays[0]);

        Assert.True(philips.Left >= 12 - 0.01f, "The left-hand monitor must still be inside the canvas.");
        // Philips spans virtual x -1080..0, so its right edge touches the laptop's left edge (x=0).
        Assert.True(philips.Right <= laptop.Left + 0.01f, "The negative-X portrait monitor must be drawn to the left of the primary.");
        Assert.Equal(laptop.Left, philips.Right, 2);
        Assert.True(philips.Height > philips.Width, "The portrait monitor must stay taller than it is wide.");
        Assert.Equal(philips.Right, laptop.Left, 2);
    }

    [Fact]
    public void Fit_map_returns_false_for_missing_degenerate_or_too_small_inputs()
    {
        Assert.False(LayoutGeometry.TryCreateMap(null, new SizeF(800, 600), 10, out _));
        Assert.False(LayoutGeometry.TryCreateMap(Array.Empty<DisplayInfo>(), new SizeF(800, 600), 10, out _));

        var zeroSized = new[] { new DisplayInfo { Id = "bad", X = 0, Y = 0, Width = 0, Height = 1080 } };
        Assert.False(LayoutGeometry.TryCreateMap(zeroSized, new SizeF(800, 600), 10, out _));

        Assert.False(LayoutGeometry.TryCreateMap(new[] { Laptop }, new SizeF(20, 20), 16, out _));
        Assert.False(LayoutGeometry.TryCreateMap(new[] { Laptop }, new SizeF(0, 0), 0, out _));
    }

    [Fact]
    public void Unusable_displays_are_ignored_for_bounds_and_usable_list()
    {
        var mixed = new[]
        {
            new DisplayInfo { Id = "bad", Width = 0, Height = 600 },
            new DisplayInfo { Id = "bad2", Width = -100, Height = 100, X = 5000, Y = 5000 },
            Laptop
        };

        var usable = LayoutGeometry.GetUsableDisplays(mixed);
        Assert.Single(usable);
        Assert.Same(Laptop, usable[0]);
        Assert.Equal(new PixelRect(0, 0, 1920, 1080), LayoutGeometry.GetVirtualBounds(mixed));
    }

    [Fact]
    public void Canvas_map_roundtrips_between_virtual_pixels_and_canvas_points()
    {
        Assert.True(LayoutGeometry.TryCreateMap(FourDisplays, new SizeF(1200, 800), 16f, out var map));

        const int virtualX = 2500;
        const int virtualY = 1400;
        var canvasX = (float)(map.OffsetX + (virtualX - map.VirtualLeft) * map.Scale);
        var canvasY = (float)(map.OffsetY + (virtualY - map.VirtualTop) * map.Scale);

        var roundTripped = map.ToVirtual(canvasX, canvasY);
        Assert.Equal(virtualX, roundTripped.X, 1);
        Assert.Equal(virtualY, roundTripped.Y, 1);
    }

    [Fact]
    public void FindDisplayAt_uses_real_geometry_including_negative_coordinates_and_boundaries()
    {
        Assert.Same(FourDisplays[2], LayoutGeometry.FindDisplayAt(FourDisplays, -500, 100));
        Assert.Same(FourDisplays[0], LayoutGeometry.FindDisplayAt(FourDisplays, 0, 0));
        Assert.Same(FourDisplays[1], LayoutGeometry.FindDisplayAt(FourDisplays, 1920, 0));
        Assert.Same(FourDisplays[3], LayoutGeometry.FindDisplayAt(FourDisplays, 2000, 1500));

        // Exclusive right/bottom edges so contiguous displays do not both match.
        Assert.Same(FourDisplays[0], LayoutGeometry.FindDisplayAt(FourDisplays, 1919.9, 0));
        Assert.Null(LayoutGeometry.FindDisplayAt(FourDisplays, 1920 + 2560, 0));
        Assert.Null(LayoutGeometry.FindDisplayAt(FourDisplays, 500, 5000));
        Assert.Null(LayoutGeometry.FindDisplayAt(Array.Empty<DisplayInfo>(), 0, 0));
    }

    [Fact]
    public void FindDisplayById_ignores_unusable_displays()
    {
        Assert.Same(Acer, LayoutGeometry.FindDisplayById(FourDisplays, "acer"));
        Assert.Null(LayoutGeometry.FindDisplayById(FourDisplays, "missing"));
        Assert.Null(LayoutGeometry.FindDisplayById(FourDisplays, null));

        var unusable = new DisplayInfo { Id = "ghost", Width = 0, Height = 1000 };
        Assert.Null(LayoutGeometry.FindDisplayById(new[] { unusable }, "ghost"));
    }

    [Fact]
    public void PickStartingDisplay_prefers_a_usable_primary_then_the_first_usable_display()
    {
        var noPrimary = new[]
        {
            new DisplayInfo { Id = "bad", Width = 0, Height = 0 },
            new DisplayInfo { Id = "first", Width = 800, Height = 600 },
            new DisplayInfo { Id = "second", Width = 800, Height = 600 }
        };

        Assert.Same(noPrimary[1], LayoutGeometry.PickStartingDisplay(noPrimary));

        var withPrimary = new[]
        {
            new DisplayInfo { Id = "first", Width = 800, Height = 600 },
            new DisplayInfo { Id = "main", Width = 800, Height = 600, IsPrimary = true }
        };
        Assert.Same(withPrimary[1], LayoutGeometry.PickStartingDisplay(withPrimary));

        Assert.Null(LayoutGeometry.PickStartingDisplay(Array.Empty<DisplayInfo>()));
        Assert.Null(LayoutGeometry.PickStartingDisplay(null));
    }

    [Fact]
    public void MoveWithDrag_keeps_grab_offset_moves_to_the_display_under_the_pointer_and_stays_inside_it()
    {
        var displays = new[] { Laptop, Acer };
        var original = new WindowPlacement
        {
            DisplayId = "laptop", X = 0.25, Y = 0.25, Width = 0.5, Height = 0.5, State = PlacementState.Maximized
        };

        // 960x540 px window at (480, 270); grabbed 100px right and 50px down from its top-left.
        var result = LayoutGeometry.MoveWithDrag(Laptop, displays, original, 2120, 300, 100, 50);

        Assert.Equal("acer", result.DisplayId);
        Assert.Equal((2120 - 100 - 1920) / 2560.0, result.X, 6);
        Assert.Equal((300 - 50) / 1440.0, result.Y, 6);
        Assert.Equal(960 / 2560.0, result.Width, 6);
        Assert.Equal(540 / 1440.0, result.Height, 6);
        Assert.Equal(PlacementState.Maximized, result.State);

        var pixel = LayoutMath.ToPixels(Acer, result);
        Assert.True(pixel.X >= Acer.X && pixel.Y >= Acer.Y);
        Assert.True(pixel.X + pixel.Width <= Acer.X + Acer.Width);
        Assert.True(pixel.Y + pixel.Height <= Acer.Y + Acer.Height);

        // Original is untouched.
        Assert.Equal("laptop", original.DisplayId);
        Assert.Equal(480, LayoutMath.ToPixels(Laptop, original).X);
    }

    [Fact]
    public void MoveWithDrag_clamps_to_the_left_and_top_edges_when_dragged_past_them()
    {
        var displays = new[] { Laptop, Acer };
        var original = new WindowPlacement { DisplayId = "laptop", X = 0.25, Y = 0.25, Width = 0.5, Height = 0.5 };

        var result = LayoutGeometry.MoveWithDrag(Laptop, displays, original, 30, 20, 100, 80);

        Assert.Equal("laptop", result.DisplayId);
        Assert.Equal(0.0, result.X);
        Assert.Equal(0.0, result.Y);
        Assert.Equal(960 / 1920.0, result.Width, 6);
        Assert.Equal(540 / 1080.0, result.Height, 6);
    }

    [Fact]
    public void MoveWithDrag_keeps_the_original_display_when_the_pointer_is_outside_every_display()
    {
        var displays = new[] { Laptop, Acer };
        var original = new WindowPlacement { DisplayId = "laptop", X = 0.25, Y = 0.25, Width = 0.5, Height = 0.5 };

        var result = LayoutGeometry.MoveWithDrag(Laptop, displays, original, 50_000, 50_000, 10, 10);

        Assert.Equal("laptop", result.DisplayId);
        Assert.True(result.X + result.Width <= 1.0 + 1e-9);
        Assert.True(result.Y + result.Height <= 1.0 + 1e-9);
        Assert.True(result.X >= 0 && result.Y >= 0);
    }

    [Fact]
    public void MoveWithDrag_shrinks_a_window_that_is_larger_than_its_target_display()
    {
        var displays = new[] { Laptop, Acer };
        var original = new WindowPlacement { DisplayId = "acer", X = 0.05, Y = 0.05, Width = 0.9, Height = 0.9 };

        var result = LayoutGeometry.MoveWithDrag(Acer, displays, original, 500, 300, 100, 100);

        Assert.Equal("laptop", result.DisplayId);
        Assert.Equal(1.0, result.Width, 6);
        Assert.Equal(1.0, result.Height, 6);
        Assert.Equal(0.0, result.X, 6);
        Assert.Equal(0.0, result.Y, 6);
    }

    [Fact]
    public void ResizeWithDrag_keeps_top_left_and_clamps_at_the_bottom_right_and_minimum_size()
    {
        var original = new WindowPlacement
        {
            DisplayId = "laptop", X = 0.25, Y = 0.25, Width = 0.5, Height = 0.5, State = PlacementState.Normal
        };

        var enlarged = LayoutGeometry.ResizeWithDrag(Laptop, original, 5_000, 5_000);
        Assert.Equal("laptop", enlarged.DisplayId);
        Assert.Equal(0.25, enlarged.X, 6);
        Assert.Equal(0.25, enlarged.Y, 6);
        Assert.Equal(0.75, enlarged.Width, 6);   // 1920 - 480 px
        Assert.Equal(0.75, enlarged.Height, 6);  // 1080 - 270 px
        Assert.Equal(PlacementState.Normal, enlarged.State);

        var shrunk = LayoutGeometry.ResizeWithDrag(Laptop, original, -5_000, -5_000);
        Assert.Equal(0.25, shrunk.X, 6);
        Assert.Equal(0.25, shrunk.Y, 6);
        Assert.Equal(Math.Ceiling(1920 * LayoutGeometry.MinWindowFraction) / 1920.0, shrunk.Width, 6);
        Assert.Equal(Math.Ceiling(1080 * LayoutGeometry.MinWindowFraction) / 1080.0, shrunk.Height, 6);

        // Original not mutated by either drag.
        Assert.Equal(0.5, original.Width);
        Assert.Equal(0.5, original.Height);
    }

    [Fact]
    public void ResizeWithDrag_repairs_a_window_already_at_the_far_edge_without_leaving_the_display()
    {
        var displays = new[] { Laptop };
        var farEdge = new WindowPlacement { DisplayId = "laptop", X = 0.99, Y = 0.99, Width = 0.01, Height = 0.01 };

        var result = LayoutGeometry.ResizeWithDrag(Laptop, farEdge, 500, 500);

        Assert.Equal("laptop", result.DisplayId);
        Assert.InRange(result.X, 0.0, 1.0);
        Assert.InRange(result.Y, 0.0, 1.0);
        Assert.True(result.Width > 0 && result.Height > 0);
        Assert.True(result.X + result.Width <= 1.0 + 1e-9, $"X+W={result.X + result.Width}");
        Assert.True(result.Y + result.Height <= 1.0 + 1e-9, $"Y+H={result.Y + result.Height}");

        var pixel = LayoutGeometry.GetPlacementPixelRect(Laptop, result);
        Assert.True(pixel.X >= Laptop.X && pixel.X + pixel.Width <= Laptop.X + Laptop.Width);
        Assert.True(pixel.Y >= Laptop.Y && pixel.Y + pixel.Height <= Laptop.Y + Laptop.Height);
    }

    [Fact]
    public void NormalizePlacement_clamps_fractions_into_a_valid_rect_and_keeps_identity()
    {
        var state = PlacementState.Minimized;
        var normalized = LayoutGeometry.NormalizePlacement(new WindowPlacement
        {
            DisplayId = "acer", X = 0.95, Y = -0.2, Width = 0.5, Height = 0.0, State = state
        });

        Assert.Equal("acer", normalized.DisplayId);
        Assert.Equal(0.5, normalized.Width, 9);
        Assert.Equal(LayoutGeometry.MinWindowFraction, normalized.Height, 9);
        Assert.Equal(0.5, normalized.X, 9);
        Assert.Equal(0.0, normalized.Y, 9);
        Assert.Equal(state, normalized.State);
        Assert.True(normalized.X + normalized.Width <= 1.0 + 1e-9);
        Assert.True(normalized.Y + normalized.Height <= 1.0 + 1e-9);

        var oversized = LayoutGeometry.NormalizePlacement(new WindowPlacement { Width = 4.2, Height = -3, X = -1, Y = 2 });
        Assert.Equal(1.0, oversized.Width);
        Assert.Equal(LayoutGeometry.MinWindowFraction, oversized.Height, 9);
        Assert.Equal(0.0, oversized.X);
        Assert.InRange(oversized.Y, 0.0, 1.0 - LayoutGeometry.MinWindowFraction);
    }

    [Fact]
    public void Starting_placement_is_a_valid_rectangle_on_the_given_display()
    {
        var placement = LayoutGeometry.CreateStartingPlacement(Acer);

        Assert.Equal("acer", placement.DisplayId);
        Assert.Equal(PlacementState.Normal, placement.State);
        Assert.True(placement.Width > 0 && placement.Height > 0);
        Assert.True(placement.X >= 0 && placement.Y >= 0);
        Assert.True(placement.X + placement.Width <= 1.0 + 1e-9);
        Assert.True(placement.Y + placement.Height <= 1.0 + 1e-9);
        Assert.Equal(0.5, placement.Width);
        Assert.Equal(0.6, placement.Height);
    }

    [Fact]
    public void GetPlacementPixelRect_clamps_invalid_fractions_for_drawing_without_rewriting_them()
    {
        var invalid = new WindowPlacement { DisplayId = "laptop", X = 0.9, Y = 0.9, Width = 0.5, Height = 0.5 };

        var pixel = LayoutGeometry.GetPlacementPixelRect(Laptop, invalid);

        Assert.True(pixel.X >= 0 && pixel.Y >= 0);
        Assert.True(pixel.X + pixel.Width <= Laptop.Width, $"right={pixel.X + pixel.Width}");
        Assert.True(pixel.Y + pixel.Height <= Laptop.Height, $"bottom={pixel.Y + pixel.Height}");
        Assert.True(pixel.Width >= 1 && pixel.Height >= 1);

        // Clamping is for rendering only; the stored placement is untouched for validation/user data.
        Assert.Equal(0.9, invalid.X);
        Assert.Equal(0.9, invalid.Y);
        Assert.Equal(0.5, invalid.Width);
        Assert.Equal(0.5, invalid.Height);
    }

    [Fact]
    public void Display_title_falls_back_through_label_monitor_device_and_index()
    {
        Assert.Equal("Acer", LayoutGeometry.GetDisplayTitle(new DisplayInfo { Label = " Acer ", MonitorName = "M", DeviceName = "D" }, 0));
        Assert.Equal("Monitor M", LayoutGeometry.GetDisplayTitle(new DisplayInfo { Label = "  ", MonitorName = "Monitor M", DeviceName = "D" }, 0));
        Assert.Equal("Device D", LayoutGeometry.GetDisplayTitle(new DisplayInfo { MonitorName = "", DeviceName = "Device D" }, 0));
        Assert.Equal("Display 3", LayoutGeometry.GetDisplayTitle(new DisplayInfo(), 2));
    }

    [Fact]
    public void Display_markers_show_primary_portrait_and_rotation_only_when_applicable()
    {
        Assert.Equal("PRIMARY", LayoutGeometry.GetDisplayMarkers(new DisplayInfo { IsPrimary = true }));
        Assert.Equal("PRIMARY · PORTRAIT · ROT 270°",
            LayoutGeometry.GetDisplayMarkers(new DisplayInfo { IsPrimary = true, IsPortrait = true, RotationDegrees = 270 }));
        Assert.Equal("ROT 90°", LayoutGeometry.GetDisplayMarkers(new DisplayInfo { RotationDegrees = 90 }));
        Assert.Equal("", LayoutGeometry.GetDisplayMarkers(new DisplayInfo { IsPrimary = false, IsPortrait = false, RotationDegrees = 0 }));
    }

    [Fact]
    public void Flipped_portrait_monitor_keeps_its_marker_and_shape_in_the_map()
    {
        Assert.True(LayoutGeometry.TryCreateMap(FourDisplays, new SizeF(1100, 760), 16f, out var map));
        var philips = FourDisplays[2];
        var rect = map.ToCanvas(philips);

        Assert.Contains("PORTRAIT", LayoutGeometry.GetDisplayMarkers(philips));
        Assert.Contains("ROT 270°", LayoutGeometry.GetDisplayMarkers(philips));
        Assert.True(rect.Height > rect.Width);
        Assert.Equal(philips.Width * map.Scale, rect.Width, 2);
        Assert.Equal(philips.Height * map.Scale, rect.Height, 2);
    }
}
