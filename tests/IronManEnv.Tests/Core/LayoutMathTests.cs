using IronManEnv.Core;
using Xunit;
using static IronManEnv.Tests.Core.CoreTestData;

namespace IronManEnv.Tests.Core;

public class LayoutMathTests
{
    private static readonly DisplayInfo Landscape = Display("DISPLAY1", 0, 0, 1920, 1080);

    private static readonly DisplayInfo Portrait = Display("DISPLAY2", 1920, 0, 1080, 1920, primary: false) with
    {
        Label = "Philips 243V portrait",
        IsPortrait = true,
        RotationDegrees = 90
    };

    private static readonly DisplayInfo OffsetLandscape = Display("DISPLAY3", 1920, 100, 1600, 900, primary: false);

    private static readonly DisplayInfo NegativeOrigin = Display("DISPLAY4", -1280, 200, 1280, 1024, primary: false);

    private static WindowPlacement At(double x, double y, double w, double h, string displayId = Display1) =>
        Placement(displayId, x, y, w, h);

    // ================================================================ ToPixels

    [Fact]
    public void ToPixels_Landscape_LeftHalf()
    {
        var rect = LayoutMath.ToPixels(Landscape, At(0, 0, 0.5, 1));

        Assert.Equal(new PixelRect(0, 0, 960, 1080), rect);
    }

    [Fact]
    public void ToPixels_Landscape_CenteredHalfSize()
    {
        var rect = LayoutMath.ToPixels(Landscape, At(0.25, 0.25, 0.5, 0.5));

        Assert.Equal(new PixelRect(480, 270, 960, 540), rect);
    }

    [Fact]
    public void ToPixels_Portrait_AppliesFractionsToPortraitWorkArea()
    {
        var rect = LayoutMath.ToPixels(Portrait, At(0.5, 0.25, 0.5, 0.5, "DISPLAY2"));

        // Display origin (1920, 0) + 50% of 1080 wide, 25% of 1920 tall.
        Assert.Equal(new PixelRect(2460, 480, 540, 960), rect);
    }

    [Fact]
    public void ToPixels_Portrait_FullWorkArea()
    {
        var rect = LayoutMath.ToPixels(Portrait, At(0, 0, 1, 1, "DISPLAY2"));

        Assert.Equal(new PixelRect(1920, 0, 1080, 1920), rect);
    }

    [Fact]
    public void ToPixels_NonZeroOrigin_OffsetsFromDisplayWorkAreaOrigin()
    {
        var rect = LayoutMath.ToPixels(OffsetLandscape, At(0.25, 0.25, 0.5, 0.5, "DISPLAY3"));

        Assert.Equal(new PixelRect(2320, 325, 800, 450), rect);
    }

    [Fact]
    public void ToPixels_NegativeOrigin_OffsetsFromDisplayWorkAreaOrigin()
    {
        var rect = LayoutMath.ToPixels(NegativeOrigin, At(0.25, 0.5, 0.5, 0.25, "DISPLAY4"));

        Assert.Equal(new PixelRect(-960, 712, 640, 256), rect);
    }

    [Theory]
    // display 1366x768: 0.1*1366=136.6 -> 137, 0.1*768=76.8 -> 77, 0.5*1366=683, 0.25*768=192
    [InlineData(0.1, 0.1, 0.5, 0.25, 137, 77, 683, 192)]
    // 0.33*1366=450.78 -> 451, 0.66*768=506.88 -> 507, 0.333*1366=454.878 -> 455, 0.666*768=511.488 -> 511
    [InlineData(0.33, 0.66, 0.333, 0.666, 451, 507, 455, 511)]
    public void ToPixels_RoundsEachEdgeToNearestPixel(
        double x, double y, double w, double h, int expectedX, int expectedY, int expectedW, int expectedH)
    {
        var display = Display("DISPLAY5", 0, 0, 1366, 768);

        var rect = LayoutMath.ToPixels(display, At(x, y, w, h, "DISPLAY5"));

        Assert.Equal(new PixelRect(expectedX, expectedY, expectedW, expectedH), rect);
    }

    [Theory]
    [InlineData(-0.5, -0.5, 0.5, 0.5, 0, 0, 960, 540)]
    [InlineData(1.5, 1.5, 0.5, 0.5, 1920, 1080, 960, 540)]
    [InlineData(0.0, 0.0, 1.5, 2.0, 0, 0, 1920, 1080)]
    [InlineData(-3.0, 4.0, 9.0, -2.0, 0, 1080, 1920, 1)]
    public void ToPixels_ClampsFractionsToValidRange(
        double x, double y, double w, double h, int expectedX, int expectedY, int expectedW, int expectedH)
    {
        var rect = LayoutMath.ToPixels(Landscape, At(x, y, w, h));

        Assert.Equal(new PixelRect(expectedX, expectedY, expectedW, expectedH), rect);
    }

    [Fact]
    public void ToPixels_ClampedNegativeFraction_StillRespectsDisplayOrigin()
    {
        var rect = LayoutMath.ToPixels(OffsetLandscape, At(-0.4, -0.3, 0.5, 0.5, "DISPLAY3"));

        Assert.Equal(new PixelRect(1920, 100, 800, 450), rect);
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0, 0.0, 0, 0, 1, 1)]
    [InlineData(-0.1, -0.1, -0.1, -0.1, 0, 0, 1, 1)]
    [InlineData(1.0, 1.0, 0.0, 0.0, 1920, 1080, 1, 1)]
    public void ToPixels_NeverReturnsAZeroSizedRect(
        double x, double y, double w, double h, int expectedX, int expectedY, int expectedW, int expectedH)
    {
        var rect = LayoutMath.ToPixels(Landscape, At(x, y, w, h));

        Assert.True(rect.Width >= 1, $"Width should be at least 1px but was {rect.Width}");
        Assert.True(rect.Height >= 1, $"Height should be at least 1px but was {rect.Height}");
        Assert.Equal(new PixelRect(expectedX, expectedY, expectedW, expectedH), rect);
    }

    [Fact]
    public void ToPixels_TinyFractionRoundsToZero_IsClampedToAMinimumOfOnePixel()
    {
        var rect = LayoutMath.ToPixels(Landscape, At(0, 0, 0.0001, 0.0001));

        Assert.Equal(new PixelRect(0, 0, 1, 1), rect);
    }

    // ================================================================ FromPixels

    [Fact]
    public void FromPixels_Landscape_NormalizesAgainstWorkArea()
    {
        var placement = LayoutMath.FromPixels(Landscape, new PixelRect(480, 270, 960, 540));

        Assert.Equal("DISPLAY1", placement.DisplayId);
        Assert.Equal(0.25, placement.X);
        Assert.Equal(0.25, placement.Y);
        Assert.Equal(0.5, placement.Width);
        Assert.Equal(0.5, placement.Height);
        Assert.Equal(PlacementState.Normal, placement.State);
    }

    [Fact]
    public void FromPixels_PreservesRequestedState()
    {
        var placement = LayoutMath.FromPixels(Portrait, new PixelRect(1920, 0, 1080, 1920), PlacementState.Maximized);

        Assert.Equal(PlacementState.Maximized, placement.State);
        Assert.Equal("DISPLAY2", placement.DisplayId);
    }

    [Fact]
    public void FromPixels_Portrait_UsesPortraitWorkArea()
    {
        var placement = LayoutMath.FromPixels(Portrait, new PixelRect(2460, 480, 540, 960));

        Assert.Equal("DISPLAY2", placement.DisplayId);
        Assert.Equal(0.5, placement.X);
        Assert.Equal(0.25, placement.Y);
        Assert.Equal(0.5, placement.Width);
        Assert.Equal(0.5, placement.Height);
    }

    [Fact]
    public void FromPixels_Portrait_FullWorkArea()
    {
        var placement = LayoutMath.FromPixels(Portrait, new PixelRect(1920, 0, 1080, 1920));

        Assert.Equal(0.0, placement.X);
        Assert.Equal(0.0, placement.Y);
        Assert.Equal(1.0, placement.Width);
        Assert.Equal(1.0, placement.Height);
    }

    [Fact]
    public void FromPixels_NonZeroOrigin_SubtractsDisplayOrigin()
    {
        var placement = LayoutMath.FromPixels(OffsetLandscape, new PixelRect(2320, 325, 800, 450));

        Assert.Equal("DISPLAY3", placement.DisplayId);
        Assert.Equal(0.25, placement.X, 12);
        Assert.Equal(0.25, placement.Y, 12);
        Assert.Equal(0.5, placement.Width, 12);
        Assert.Equal(0.5, placement.Height, 12);
    }

    [Fact]
    public void FromPixels_NegativeOrigin_SubtractsDisplayOrigin()
    {
        var placement = LayoutMath.FromPixels(NegativeOrigin, new PixelRect(-960, 712, 640, 256));

        Assert.Equal("DISPLAY4", placement.DisplayId);
        Assert.Equal(0.25, placement.X, 12);
        Assert.Equal(0.5, placement.Y, 12);
        Assert.Equal(0.5, placement.Width, 12);
        Assert.Equal(0.25, placement.Height, 12);
    }

    [Fact]
    public void FromPixels_RectLeftOrAboveDisplay_ClampsPositionToZero()
    {
        var display = Display("DISPLAY6", 0, 0, 1000, 1000);

        var placement = LayoutMath.FromPixels(display, new PixelRect(-200, -100, 400, 300));

        Assert.Equal(0.0, placement.X);
        Assert.Equal(0.0, placement.Y);
        Assert.Equal(0.4, placement.Width, 12);
        Assert.Equal(0.3, placement.Height, 12);
    }

    [Fact]
    public void FromPixels_RectLargerThanDisplay_ClampsSizeToOne()
    {
        var display = Display("DISPLAY6", 0, 0, 1000, 1000);

        var placement = LayoutMath.FromPixels(display, new PixelRect(0, 0, 5000, 3000));

        Assert.Equal(0.0, placement.X);
        Assert.Equal(0.0, placement.Y);
        Assert.Equal(1.0, placement.Width);
        Assert.Equal(1.0, placement.Height);
    }

    [Fact]
    public void FromPixels_RectOverhangingRightAndBottom_ShiftsOriginToFitTheFullSize()
    {
        var display = Display("DISPLAY6", 0, 0, 1000, 1000);

        var placement = LayoutMath.FromPixels(display, new PixelRect(500, 500, 900, 900));

        // Size is preserved at 90% and the origin is pulled back so X + Width / Y + Height stay inside.
        Assert.Equal(0.9, placement.Width, 12);
        Assert.Equal(0.9, placement.Height, 12);
        Assert.Equal(0.1, placement.X, 12);
        Assert.Equal(0.1, placement.Y, 12);
        Assert.True(placement.X + placement.Width <= 1.0 + 1e-12);
        Assert.True(placement.Y + placement.Height <= 1.0 + 1e-12);
    }

    [Fact]
    public void FromPixels_ZeroOrNegativeSize_ClampsToMinimumFraction()
    {
        var display = Display("DISPLAY6", 0, 0, 1000, 1000);

        var zero = LayoutMath.FromPixels(display, new PixelRect(500, 500, 0, 0));
        var negative = LayoutMath.FromPixels(display, new PixelRect(500, 500, -10, -10));

        Assert.Equal(0.02, zero.Width, 12);
        Assert.Equal(0.02, zero.Height, 12);
        Assert.Equal(0.02, negative.Width, 12);
        Assert.Equal(0.02, negative.Height, 12);
    }

    [Fact]
    public void FromPixels_RectNearRightAndBottomEdge_SlidesBackSoItStaysInside()
    {
        var display = Display("DISPLAY6", 0, 0, 1000, 1000);

        var placement = LayoutMath.FromPixels(display, new PixelRect(980, 980, 100, 100));

        // 10% wide rect starting at 98%: origin is pulled back to 90% so it ends exactly at the edge.
        Assert.Equal(0.9, placement.X, 12);
        Assert.Equal(0.9, placement.Y, 12);
        Assert.Equal(0.1, placement.Width, 12);
        Assert.Equal(0.1, placement.Height, 12);
        Assert.Equal(1.0, placement.X + placement.Width, 12);
        Assert.Equal(1.0, placement.Y + placement.Height, 12);
    }

    [Fact]
    public void FromPixels_DisplayWithZeroWorkArea_ReturnsSafeDefaultPlacement()
    {
        var broken = Display("DISPLAY0", 0, 0, 0, 0);

        var placement = LayoutMath.FromPixels(broken, new PixelRect(100, 100, 200, 200), PlacementState.Minimized);

        Assert.Equal("DISPLAY0", placement.DisplayId);
        Assert.Equal(PlacementState.Minimized, placement.State);
        Assert.Equal(0.0, placement.X);
        Assert.Equal(0.0, placement.Y);
        Assert.Equal(0.5, placement.Width);
        Assert.Equal(1.0, placement.Height);
    }

    // ================================================================ Round trips

    [Theory]
    [InlineData(0, 0, 1920, 1080, 480, 270, 960, 540)]           // landscape, origin 0
    [InlineData(1920, 0, 1080, 1920, 2460, 480, 540, 960)]       // portrait at the right of the primary display
    [InlineData(1920, 100, 1600, 900, 2320, 325, 800, 450)]      // landscape with a positive offset origin
    [InlineData(-1280, 200, 1280, 1024, -960, 712, 640, 256)]    // display to the left of the primary (negative X)
    public void FromPixels_ThenToPixels_RestoresTheOriginalPixelRect(
        int originX, int originY, int width, int height,
        int rectX, int rectY, int rectWidth, int rectHeight)
    {
        var display = Display("DISPLAY7", originX, originY, width, height, primary: false);
        var rect = new PixelRect(rectX, rectY, rectWidth, rectHeight);

        var placement = LayoutMath.FromPixels(display, rect);
        var roundTripped = LayoutMath.ToPixels(display, placement);

        Assert.Equal(display.Id, placement.DisplayId);
        Assert.Equal(rect, roundTripped);
    }

    [Fact]
    public void ToPixels_ThenFromPixels_RecoversTheNormalizedFractions()
    {
        var original = At(0.125, 0.3, 0.5, 0.6);

        var rect = LayoutMath.ToPixels(Landscape, original);
        var back = LayoutMath.FromPixels(Landscape, rect);

        Assert.Equal(original.X, back.X, 12);
        Assert.Equal(original.Y, back.Y, 12);
        Assert.Equal(original.Width, back.Width, 12);
        Assert.Equal(original.Height, back.Height, 12);
        Assert.Equal(Landscape.Id, back.DisplayId);
    }
}
