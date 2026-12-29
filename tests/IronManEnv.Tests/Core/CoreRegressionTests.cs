using IronManEnv.Core;
using Xunit;
using static IronManEnv.Tests.Core.CoreTestData;

namespace IronManEnv.Tests.Core;

/// <summary>
/// Regression tests for Core defects found during QA and fixed by the lead while the suite was
/// being written. They failed against the original scaffold and guard the fixes.
/// </summary>
public class CoreRegressionTests
{
    // ---- DEF-1: LayoutMath.FromPixels used to throw ArgumentException when a rect started less
    //      than 2% from the right/bottom edge (or beyond it) because Math.Clamp got min 0.02 > max 1-x.
    //      Fix: clamp size to 0.02..1 first, then clamp the origin to 0..(1 - size).
    [Theory]
    [InlineData(1900, 100, 500, 400)]   // starts ~1% before the right edge
    [InlineData(2000, 100, 500, 400)]   // starts past the right edge
    [InlineData(3000, 100, 500, 400)]   // starts far past the right edge
    [InlineData(1920, 100, 500, 400)]   // starts exactly on the right edge
    [InlineData(100, 1070, 500, 400)]   // starts ~1% before the bottom edge
    [InlineData(100, 1100, 500, 400)]   // starts past the bottom edge
    public void FromPixels_RectTouchingOrBeyondRightOrBottomEdge_ClampsWithoutThrowing(int x, int y, int w, int h)
    {
        var display = Display("DISPLAY6", 0, 0, 1920, 1080);

        var placement = LayoutMath.FromPixels(display, new PixelRect(x, y, w, h));

        Assert.NotNull(placement);
        Assert.InRange(placement.X, 0.0, 1.0);
        Assert.InRange(placement.Y, 0.0, 1.0);
        Assert.InRange(placement.Width, 0.02, 1.0);
        Assert.InRange(placement.Height, 0.02, 1.0);
        Assert.True(placement.X + placement.Width <= 1.0 + 1e-9, $"X+Width = {placement.X + placement.Width}");
        Assert.True(placement.Y + placement.Height <= 1.0 + 1e-9, $"Y+Height = {placement.Y + placement.Height}");
    }

    [Fact]
    public void FromPixels_RectFullyRightOfDisplay_RemainsUsableAndInsideItsDisplay()
    {
        var display = Display("DISPLAY6", 0, 0, 1920, 1080);

        var placement = LayoutMath.FromPixels(display, new PixelRect(5000, 5000, 400, 300));

        // Width 400/1920 and height 300/1080 are kept; the origin is pulled back to the bottom-right corner.
        Assert.Equal(1.0, placement.X + placement.Width, 12);
        Assert.Equal(1.0, placement.Y + placement.Height, 12);
        Assert.Equal(1.0 - 400.0 / 1920, placement.X, 12);
        Assert.Equal(1.0 - 300.0 / 1080, placement.Y, 12);
    }

    // ---- DEF-2: TriggerValidator used to `continue` for Comment actions before checking Placement.
    [Fact]
    public void CommentActionWithPlacement_IsRejected()
    {
        var settings = ValidSettings();
        var comment = settings.Environments[0].Actions.Single(a => a.Kind == ActionKind.Comment);
        comment.Placement = Placement(Display1, 0, 0, 0.5, 0.5);

        var errors = TriggerValidator.Validate(settings);

        Assert.Contains(errors, e => e.Contains("window placement is only valid for Application actions"));
    }

    // ---- DEF-3: NaN used to pass the range checks for ClapSensitivity and placement fractions.
    [Fact]
    public void NaNClapSensitivity_IsRejected()
    {
        var settings = ValidSettings();
        settings.Trigger.ClapSensitivity = double.NaN;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("Clap sensitivity", errors[0]);
    }

    [Fact]
    public void InfinityClapSensitivity_IsRejected()
    {
        var settings = ValidSettings();
        settings.Trigger.ClapSensitivity = double.PositiveInfinity;

        Assert.Single(TriggerValidator.Validate(settings));
    }

    [Theory]
    [InlineData(double.NaN, 0.0, 0.5, 0.5)]
    [InlineData(0.0, double.NaN, 0.5, 0.5)]
    [InlineData(0.0, 0.0, double.NaN, 0.5)]
    [InlineData(0.0, 0.0, 0.5, double.NaN)]
    [InlineData(0.0, 0.0, double.PositiveInfinity, 0.5)]
    public void NonFinitePlacementFraction_IsRejected(double x, double y, double w, double h)
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions[0].Placement = Placement(Display1, x, y, w, h);

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("window placement must stay inside its display", errors[0]);
    }

    // ---- DEF-4: Validator used to throw NullReferenceException on null phrase lists from hand-edited JSON.
    [Fact]
    public void NullEnvironmentVoicePhrasesList_IsReportedNotThrown()
    {
        var settings = ValidSettings();
        settings.Environments[0].VoicePhrases = null!;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("voice phrase list is missing", errors[0]);
    }

    [Fact]
    public void NullQuickTargetVoicePhrasesList_IsReportedNotThrown()
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].VoicePhrases = null!;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("voice phrase list is missing", errors[0]);
    }

    [Fact]
    public void NullListEntries_AreReportedInsteadOfThrowing()
    {
        var settings = ValidSettings();
        settings.QuickTargets.Add(null!);
        settings.Environments.Add(null!);
        settings.Environments[1].Actions.Add(null!);

        var errors = TriggerValidator.Validate(settings);

        Assert.Contains(errors, e => e.Contains("Quick targets contain an empty entry."));
        Assert.Contains(errors, e => e.Contains("Environments contain an empty entry."));
        Assert.Contains(errors, e => e.Contains("actions contain an empty entry."));
        Assert.Equal(3, errors.Count);
    }

    // ---- DEF-5: MatchClapCount used to return the first environment when two shared a clap count.
    //      The validator blocks duplicates for saved settings; this guards the matcher itself.
    [Fact]
    public void MatchClapCount_DuplicateCounts_IsAmbiguous()
    {
        var matcher = new CommandMatcher();
        var settings = new AppSettings
        {
            Environments = new List<EnvironmentProfile>
            {
                Env("env-a", "A", 2),
                Env("env-b", "B", 2)
            }
        };

        Assert.Null(matcher.MatchClapCount(2, settings));
    }

    // ---- DEF-6: MatchSpeech used to match an embedded phrase without a word boundary at its start
    //      ("reopen chrome" matched the phrase "open chrome"). See also the passing theory
    //      MatchSpeech_PhraseInsideALongerWord_DoesNotMatch in CommandMatcherTests.
    [Fact]
    public void MatchSpeech_MidWordPrefix_DoesNotMatch()
    {
        var settings = new AppSettings { QuickTargets = new List<QuickTarget> { Quick("q-chrome", "Chrome", "open chrome") } };

        Assert.Null(new CommandMatcher().MatchSpeech("reopen chrome", settings));
        Assert.NotNull(new CommandMatcher().MatchSpeech("please open chrome now", settings));
    }
}
