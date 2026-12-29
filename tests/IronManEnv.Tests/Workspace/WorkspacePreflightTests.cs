using IronManEnv.Core;
using IronManEnv.Workspace;
using Xunit;
using static IronManEnv.Tests.Workspace.WorkspaceTestData;

namespace IronManEnv.Tests.Workspace;

public sealed class WorkspacePreflightTests
{
    private const string MissingId = @"\\.\DISPLAY9";

    [Fact]
    public void FindMissingDisplays_reports_only_enabled_positioned_applications_with_unknown_displays()
    {
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Placed on missing", placement: Placement(MissingId)),
            App("Placed on main", placement: Placement(Main.Id)),
            App("Disabled on missing", placement: Placement(MissingId), enabled: false),
            App("No placement"),
            FileAction("File with placement", @"C:\whatever.txt", Placement(MissingId)),
            FolderAction("Folder with placement", @"C:\whatever"),
            Comment("Comment with placement", Placement(MissingId)));

        var missing = WorkspacePreflight.FindMissingDisplays(environment, TwoDisplays);

        var issue = Assert.Single(missing);
        Assert.Equal("Placed on missing", issue.ActionName);
        Assert.Equal(MissingId, issue.DisplayId);
        Assert.False(string.IsNullOrWhiteSpace(issue.ActionId));
    }

    [Fact]
    public void FindMissingDisplays_treats_a_missing_DisplayId_as_missing()
    {
        var environment = Env(
            MissingDisplayBehavior.LaunchAvailable,
            App("Unassigned window", placement: Placement("")));

        var issue = Assert.Single(WorkspacePreflight.FindMissingDisplays(environment, TwoDisplays));

        Assert.Equal("Unassigned window", issue.ActionName);
        Assert.Equal("", issue.DisplayId);
        Assert.Equal("(no display selected)", WorkspacePreflight.DisplayText(issue.DisplayId));
    }

    [Fact]
    public void FindMissingDisplays_matches_display_ids_case_insensitively()
    {
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Portrait window", placement: Placement(@"\\.\display6")));

        Assert.Empty(WorkspacePreflight.FindMissingDisplays(environment, TwoDisplays));
    }

    [Fact]
    public void FindMissingDisplays_preserves_action_order_and_tolerates_nulls()
    {
        Assert.Empty(WorkspacePreflight.FindMissingDisplays(null, TwoDisplays));

        var environment = Env(
            MissingDisplayBehavior.LaunchAvailable,
            App("First", placement: Placement(@"\\.\DISPLAY8")),
            App("Second", placement: Placement(@"\\.\DISPLAY9")));

        // With no live displays at all, every positioned Application is missing, in list order.
        var missing = WorkspacePreflight.FindMissingDisplays(environment, displays: null);
        Assert.Equal(new[] { "First", "Second" }, missing.Select(m => m.ActionName).ToArray());
    }

    [Fact]
    public void FindMissingDisplays_does_not_require_displays_for_unpositioned_actions()
    {
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Unpositioned app", "alpha.exe"),
            Script("Unpositioned script", @"C:\scripts\a.ps1"),
            Command("Unpositioned command", "Get-Date"));

        Assert.Empty(WorkspacePreflight.FindMissingDisplays(environment, Array.Empty<DisplayInfo>()));
    }

    [Fact]
    public void CheckCancelIfMissing_returns_failure_naming_action_and_display()
    {
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Chrome", placement: Placement(MissingId)),
            App("Code", placement: Placement(@"\\.\DISPLAY8")));

        WorkspaceRunResult? result = WorkspacePreflight.CheckCancelIfMissing(environment, TwoDisplays);

        Assert.NotNull(result);
        Assert.False(result!.Success);
        Assert.NotEmpty(result.ErrorList);
        Assert.Contains(result.ErrorList, e => e.Contains("Chrome") && e.Contains(MissingId));
        Assert.Contains(result.ErrorList, e => e.Contains("Code") && e.Contains(@"\\.\DISPLAY8"));
        Assert.Contains("Nothing was launched", result.Summary);
        Assert.Contains(MissingId, result.Summary);
        Assert.Contains("Chrome", result.Summary);
    }

    [Fact]
    public void CheckCancelIfMissing_returns_null_for_launch_available_or_when_nothing_is_missing()
    {
        var missingButLaunchAvailable = Env(
            MissingDisplayBehavior.LaunchAvailable,
            App("Chrome", placement: Placement(MissingId)));
        Assert.Null(WorkspacePreflight.CheckCancelIfMissing(missingButLaunchAvailable, TwoDisplays));

        var allPresent = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Chrome", placement: Placement(Main.Id)),
            App("Portrait app", placement: Placement(Portrait.Id)));
        Assert.Null(WorkspacePreflight.CheckCancelIfMissing(allPresent, TwoDisplays));
    }

    [Fact]
    public void FindDisplay_resolves_by_id_and_returns_null_when_unknown()
    {
        Assert.Same(Portrait, WorkspacePreflight.FindDisplay(TwoDisplays, Portrait.Id));
        Assert.Same(Main, WorkspacePreflight.FindDisplay(TwoDisplays, @"\\.\display1"));
        Assert.Null(WorkspacePreflight.FindDisplay(TwoDisplays, @"\\.\DISPLAY9"));
        Assert.Null(WorkspacePreflight.FindDisplay(TwoDisplays, null));
        Assert.Null(WorkspacePreflight.FindDisplay(null, Main.Id));
    }
}
