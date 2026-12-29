using System.Diagnostics;
using IronManEnv.Core;
using IronManEnv.Workspace;
using Xunit;
using static IronManEnv.Tests.Workspace.WorkspaceTestData;

namespace IronManEnv.Tests.Workspace;

public sealed class WorkspaceRunnerTests
{
    private const string MissingId = @"\\.\DISPLAY9";

    private static readonly DisplayInfo[] Displays = TwoDisplays;

    private static AppSettings Settings() => new();

    private static WorkspaceRunner Runner(FakeWorkspacePlatform platform, TimeSpan? timeout = null)
        => new(platform, timeout ?? TimeSpan.FromSeconds(2));

    // ---- Missing-display preflight -----------------------------------------------------------------------------------

    [Fact]
    public async Task CancelIfMissing_fails_before_launching_anything_and_explains_the_missing_display()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Alpha", "alpha.exe"),
            App("Chrome", "chrome.exe", Placement(MissingId)),
            App("Beta", "beta.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
        Assert.Equal(0, platform.WaitCalls);
        Assert.Empty(platform.Placements);
        Assert.Contains("Nothing was launched", result.Summary);
        Assert.Contains("Chrome", result.Summary);
        Assert.Contains(MissingId, result.Summary);
        Assert.Contains(result.ErrorList, e => e.Contains("Chrome") && e.Contains(MissingId));
    }

    [Fact]
    public async Task LaunchAvailable_skips_only_the_window_action_with_a_missing_display_and_runs_the_rest()
    {
        var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x1234) };
        var environment = Env(
            MissingDisplayBehavior.LaunchAvailable,
            App("No placement", "alpha.exe"),
            App("Skipped", "chrome.exe", Placement(MissingId)),
            App("Positioned", "beta.exe", Placement(Portrait.Id, 0, 0.5, 1, 0.5)));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(result.ErrorList);
        Assert.Equal(new[] { "alpha.exe", "beta.exe" }, platform.Started.Select(p => p.FileName).ToArray());

        var placement = Assert.Single(platform.Placements);
        Assert.Equal(new IntPtr(0x1234), placement.WindowHandle);
        Assert.Equal(Portrait.Id, placement.Display.Id);
        Assert.Equal(new PixelRect(3840, 936, 1080, 936), placement.Rect);
        Assert.Equal(PlacementState.Normal, placement.State);

        Assert.Contains("Skipped", result.Summary);
        Assert.Contains(MissingId, result.Summary);
        Assert.Contains("warning", result.Summary);
    }

    [Fact]
    public async Task LaunchAvailable_still_runs_an_unpositioned_action_if_every_placed_action_is_skipped()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.LaunchAvailable,
            App("Skipped", "chrome.exe", Placement(MissingId)),
            App("Solid", "solid.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(new[] { "solid.exe" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.Empty(platform.Placements);
    }

    // ---- Placement through LayoutMath --------------------------------------------------------------------------------

    [Fact]
    public async Task Placement_uses_LayoutMath_pixels_on_a_portrait_display_with_a_non_zero_origin()
    {
        var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x77) };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Portrait window", "portrait-app.exe", Placement(Portrait.Id, 0.25, 0.5, 0.5, 0.25)));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        var placement = Assert.Single(platform.Placements);
        Assert.Equal(new IntPtr(0x77), placement.WindowHandle);
        Assert.Equal(new PixelRect(4110, 936, 540, 468), placement.Rect);
        Assert.Equal(PlacementState.Normal, placement.State);
        Assert.Equal(Portrait.Id, placement.Display.Id);
        Assert.Equal("portrait-app.exe", Assert.Single(platform.Started).FileName);
    }

    [Fact]
    public async Task Maximized_and_minimized_states_are_forwarded_with_the_resolved_display()
    {
        foreach (PlacementState state in new[] { PlacementState.Maximized, PlacementState.Minimized })
        {
            var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x88) };
            var environment = Env(
                MissingDisplayBehavior.CancelIfMissing,
                App(state.ToString(), "state-app.exe", Placement(Portrait.Id, 0.25, 0.5, 0.5, 0.25, state)));

            WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

            Assert.True(result.Success, result.Summary);
            var placement = Assert.Single(platform.Placements);
            Assert.Equal(state, placement.State);
            Assert.Equal(Portrait.Id, placement.Display.Id);
            Assert.Equal(new PixelRect(4110, 936, 540, 468), placement.Rect);
        }
    }

    [Fact]
    public async Task Placement_failure_is_an_error_naming_the_action_and_the_window_wait_is_bounded()
    {
        var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x99) };
        platform.OnApplyPlacement = _ => "denied by the test window manager";
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Stubborn window", "stubborn.exe", Placement(Main.Id, 0, 0, 0.5, 1)));

        WorkspaceRunResult result = await Runner(platform, TimeSpan.FromSeconds(3))
            .RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        string error = Assert.Single(result.ErrorList);
        Assert.Contains("Stubborn window", error);
        Assert.Contains("denied by the test window manager", error);
        Assert.Equal(TimeSpan.FromSeconds(3), platform.LastTimeout);
    }

    [Fact]
    public async Task A_launched_app_without_a_window_is_a_warning_not_an_error()
    {
        var platform = new FakeWorkspacePlatform { NewWindow = IntPtr.Zero };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Slow starter", "slow.exe", Placement(Main.Id, 0, 0, 0.5, 1)));

        WorkspaceRunResult result = await Runner(platform, TimeSpan.FromMilliseconds(1500))
            .RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(result.ErrorList);
        Assert.Empty(platform.Placements);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), platform.LastTimeout);
        Assert.Contains("Slow starter", result.Summary);
        Assert.Contains("no usable window", result.Summary);
        Assert.Contains("warning", result.Summary);
    }

    // ---- Existing window reuse ---------------------------------------------------------------------------------------

    [Fact]
    public async Task ReuseExisting_moves_the_existing_window_and_does_not_start_a_duplicate()
    {
        var platform = new FakeWorkspacePlatform
        {
            ExistingWindow = new IntPtr(0x555),
            NewWindow = new IntPtr(0x999),
        };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Editor", "editor.exe", Placement(Main.Id, 0, 0, 0.5, 1), ExistingWindowBehavior.ReuseExisting));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(platform.Started);
        Assert.Equal(1, platform.FindExistingCalls);
        Assert.Equal(0, platform.WaitCalls);
        var placement = Assert.Single(platform.Placements);
        Assert.Equal(new IntPtr(0x555), placement.WindowHandle);
        Assert.Equal(new PixelRect(0, 0, 960, 1040), placement.Rect);
        Assert.Equal(Main.Id, placement.Display.Id);
    }

    [Fact]
    public async Task ReuseExisting_launches_a_new_process_when_no_window_exists()
    {
        var platform = new FakeWorkspacePlatform
        {
            ExistingWindow = IntPtr.Zero,
            NewWindow = new IntPtr(0x777),
        };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Editor", "editor.exe", Placement(Main.Id, 0, 0, 0.5, 1), ExistingWindowBehavior.ReuseExisting));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("editor.exe", Assert.Single(platform.Started).FileName);
        Assert.Equal(1, platform.WaitCalls);
        Assert.Equal(new IntPtr(0x777), Assert.Single(platform.Placements).WindowHandle);
    }

    [Fact]
    public async Task ReuseExisting_without_placement_and_an_existing_window_does_nothing()
    {
        var platform = new FakeWorkspacePlatform { ExistingWindow = new IntPtr(0x555) };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Running app", "running.exe", placement: null, ifRunning: ExistingWindowBehavior.ReuseExisting));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(platform.Started);
        Assert.Empty(platform.Placements);
        Assert.Equal(0, platform.WaitCalls);
    }

    [Fact]
    public async Task ReuseExisting_falls_back_to_launching_when_the_window_search_throws()
    {
        var platform = new FakeWorkspacePlatform
        {
            NewWindow = new IntPtr(0x321),
            FindWindowException = new InvalidOperationException("window enumeration failed"),
        };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Editor", "editor.exe", Placement(Main.Id), ExistingWindowBehavior.ReuseExisting));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Single(platform.Started);
        Assert.Equal(new IntPtr(0x321), Assert.Single(platform.Placements).WindowHandle);
    }

    [Fact]
    public async Task LaunchNew_always_starts_a_new_process_even_when_the_app_is_already_running()
    {
        var platform = new FakeWorkspacePlatform
        {
            ExistingWindow = new IntPtr(0x555),
            NewWindow = new IntPtr(0x777),
        };
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Second instance", "editor.exe", Placement(Main.Id, 0, 0, 0.5, 1), ExistingWindowBehavior.LaunchNew));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(0, platform.FindExistingCalls);
        Assert.Single(platform.Started);
        Assert.Equal(new IntPtr(0x777), Assert.Single(platform.Placements).WindowHandle);
    }

    [Fact]
    public async Task Placement_captures_the_visible_window_snapshot_before_launch_and_passes_it_to_the_wait()
    {
        var oldWindow = new IntPtr(0x111);
        var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x222) };
        platform.VisibleWindows.Add(oldWindow);
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Positioned", "pos.exe", Placement(Main.Id)),
            App("Unpositioned", "free.exe"));

        await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.Equal(1, platform.SnapshotCalls);
        Assert.NotNull(platform.LastSnapshotSeenByWait);
        Assert.Contains(oldWindow, platform.LastSnapshotSeenByWait!);
        Assert.Single(platform.LastSnapshotSeenByWait!);
    }

    // ---- Confirmation, comments and ordering -------------------------------------------------------------------------

    [Fact]
    public async Task Declined_confirmation_stops_the_run_without_launching_the_declined_action_or_the_rest()
    {
        var platform = new FakeWorkspacePlatform();
        int confirmCalls = 0;
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Risky", "risky.exe", confirmBeforeRun: true),
            App("After risky", "after.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(
            environment, Settings(), Displays,
            _ => { confirmCalls++; return Task.FromResult(false); });

        Assert.Equal(1, confirmCalls);
        Assert.Empty(platform.Started);
        Assert.False(result.Success);
        Assert.Empty(result.ErrorList);
        Assert.Contains("declined", result.Summary);
        Assert.Contains("Risky", result.Summary);
    }

    [Fact]
    public async Task Accepted_confirmation_runs_the_action_and_the_following_ones()
    {
        var platform = new FakeWorkspacePlatform();
        int confirmCalls = 0;
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Risky", "risky.exe", confirmBeforeRun: true),
            App("After risky", "after.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(
            environment, Settings(), Displays,
            _ => { confirmCalls++; return Task.FromResult(true); });

        Assert.Equal(1, confirmCalls);
        Assert.Equal(new[] { "risky.exe", "after.exe" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.True(result.Success, result.Summary);
    }

    [Fact]
    public async Task A_throwing_confirmation_callback_is_reported_as_an_error_and_not_an_exception()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Risky", "risky.exe", confirmBeforeRun: true),
            App("After risky", "after.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(
            environment, Settings(), Displays,
            _ => throw new InvalidOperationException("prompt crashed"));

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
        Assert.Contains(result.ErrorList, e => e.Contains("Risky") && e.Contains("prompt crashed"));
    }

    [Fact]
    public async Task Comments_are_no_ops_that_never_ask_for_confirmation_and_never_launch()
    {
        var platform = new FakeWorkspacePlatform();
        int confirmCalls = 0;
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            Comment("Just a note", confirmBeforeRun: true),
            App("Real app", "real.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(
            environment, Settings(), Displays,
            _ => { confirmCalls++; return Task.FromResult(true); });

        // Neither the comment (despite ConfirmBeforeRun) nor the ordinary application asks for confirmation.
        Assert.Equal(0, confirmCalls);
        Assert.Equal(new[] { "real.exe" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.True(result.Success, result.Summary);
        Assert.Contains("1 of 1", result.Summary);
    }

    [Fact]
    public async Task Enabled_actions_run_in_list_order_and_disabled_actions_are_ignored()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("One", "one.exe"),
            App("Disabled", "disabled.exe", enabled: false),
            App("Two", "two.exe"),
            App("Three", "three.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Equal(new[] { "one.exe", "two.exe", "three.exe" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.Contains("3 of 3", result.Summary);
    }

    [Fact]
    public async Task An_environment_without_enabled_actions_succeeds_without_starting_anything()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Disabled", "disabled.exe", enabled: false),
            Comment("Note"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.True(result.Success, result.Summary);
        Assert.Empty(platform.Started);
        Assert.Contains("no enabled actions", result.Summary);
    }

    // ---- Failure isolation / cancellation ---------------------------------------------------------------------------

    [Fact]
    public async Task A_launch_failure_names_the_action_is_collected_in_errors_and_does_not_stop_the_next_action()
    {
        var platform = new FakeWorkspacePlatform();
        platform.OnStart = psi => psi.FileName == "bad.exe"
            ? throw new InvalidOperationException("simulated start failure")
            : new FakeProcessHandle();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            App("Broken", "bad.exe"),
            App("Fine", "good.exe"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        string error = Assert.Single(result.ErrorList);
        Assert.Contains("Broken", error);
        Assert.Contains("simulated start failure", error);
        Assert.Equal(new[] { "bad.exe", "good.exe" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.Contains("1 error", result.Summary);
        Assert.Contains("Broken", result.Summary);
    }

    [Fact]
    public async Task A_cancelled_token_launches_nothing_and_returns_failure()
    {
        var platform = new FakeWorkspacePlatform();
        var environment = Env(MissingDisplayBehavior.CancelIfMissing, App("One", "one.exe"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays, null, cts.Token);

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
        Assert.Contains("cancelled", result.Summary.ToLowerInvariant());
    }

    [Fact]
    public async Task Application_targets_arguments_and_working_directory_are_environment_expanded()
    {
        const string targetVar = "IRONMAN_WS_TEST_RUN_TARGET";
        const string argsVar = "IRONMAN_WS_TEST_RUN_ARGS";
        const string workVar = "IRONMAN_WS_TEST_RUN_WORK";
        string? oldTarget = Environment.GetEnvironmentVariable(targetVar);
        string? oldArgs = Environment.GetEnvironmentVariable(argsVar);
        string? oldWork = Environment.GetEnvironmentVariable(workVar);
        try
        {
            Environment.SetEnvironmentVariable(targetVar, "expanded-app.exe");
            Environment.SetEnvironmentVariable(argsVar, "value with spaces");
            Environment.SetEnvironmentVariable(workVar, @"C:\Expanded Work Dir");
            var action = App("Expanded", $"%{targetVar}%");
            action.Arguments = $"--name \"%{argsVar}%\"";
            action.WorkingDirectory = $"%{workVar}%";
            var environment = Env(MissingDisplayBehavior.CancelIfMissing, action);
            var platform = new FakeWorkspacePlatform();

            WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

            Assert.True(result.Success, result.Summary);
            var psi = Assert.Single(platform.Started);
            Assert.Equal("expanded-app.exe", psi.FileName);
            Assert.Equal("--name \"value with spaces\"", psi.Arguments);
            Assert.Equal(@"C:\Expanded Work Dir", psi.WorkingDirectory);
            Assert.True(psi.UseShellExecute);
        }
        finally
        {
            Environment.SetEnvironmentVariable(targetVar, oldTarget);
            Environment.SetEnvironmentVariable(argsVar, oldArgs);
            Environment.SetEnvironmentVariable(workVar, oldWork);
        }
    }

    [Fact]
    public async Task A_missing_fully_qualified_application_path_is_an_error_and_never_reaches_the_shell()
    {
        var platform = new FakeWorkspacePlatform();
        string missingExe = Path.Combine(Path.GetTempPath(), "ironman-missing-" + Guid.NewGuid().ToString("N"), "not-installed.exe");
        var environment = Env(MissingDisplayBehavior.CancelIfMissing, App("Ghost app", missingExe));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
        Assert.Contains("Ghost app", Assert.Single(result.ErrorList));
    }

    // ---- Scripts / shell kinds ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Script_and_command_actions_start_through_their_interpreters_without_waiting_for_a_window()
    {
        // A folder with spaces exercises the quoting of the script path in the real orchestration path.
        string tempFolder = Path.Combine(Path.GetTempPath(), "ironman tests " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempFolder);
        string scriptPath = Path.Combine(tempFolder, "prep script.ps1");
        File.WriteAllText(scriptPath, "# harmless placeholder: never executed by this test\r\n");
        string batchPath = Path.Combine(tempFolder, "start batch.cmd");
        File.WriteAllText(batchPath, "@echo off\r\n");
        try
        {
            var platform = new FakeWorkspacePlatform { NewWindow = new IntPtr(0x42) };
            var environment = Env(
                MissingDisplayBehavior.CancelIfMissing,
                Script("Prep script", scriptPath, "-Mode fast", runHidden: true),
                Script("Batch script", batchPath, "", runHidden: false, kind: ActionKind.BatchScript),
                Command("Inline command", "Write-Output 'hello'", runHidden: true));

            WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

            Assert.True(result.Success, result.Summary);
            Assert.Equal(3, platform.Started.Count);
            Assert.Equal("powershell.exe", platform.Started[0].FileName);
            Assert.Equal($"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -Mode fast", platform.Started[0].Arguments);
            Assert.True(platform.Started[0].CreateNoWindow);
            Assert.False(platform.Started[0].UseShellExecute);

            Assert.Equal("cmd.exe", platform.Started[1].FileName);
            Assert.Equal($"/d /s /c \"\"{batchPath}\"\"", platform.Started[1].Arguments);
            Assert.False(platform.Started[1].CreateNoWindow);

            Assert.Equal("powershell.exe", platform.Started[2].FileName);
            Assert.Equal("-NoProfile -ExecutionPolicy Bypass -Command \"Write-Output 'hello'\"", platform.Started[2].Arguments);
            Assert.True(platform.Started[2].CreateNoWindow);

            Assert.Equal(0, platform.WaitCalls);
            Assert.Empty(platform.Placements);
        }
        finally
        {
            TryDeleteDirectory(tempFolder);
        }
    }

    [Fact]
    public async Task File_folder_and_url_actions_use_shell_activation_and_missing_targets_fail_gracefully()
    {
        string existingFile = typeof(WorkspaceRunnerTests).Assembly.Location;
        string folder = Path.GetTempPath();
        string missingFile = Path.Combine(folder, "ironman-missing-" + Guid.NewGuid().ToString("N") + ".txt");
        var platform = new FakeWorkspacePlatform();
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            FileAction("Missing file", missingFile),
            FileAction("Existing file", existingFile),
            FolderAction("Temp folder", folder),
            UrlAction("Site", "https://example.com/docs?q=1"),
            UrlAction("Bad URL", "ftp://example.com/file"));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        Assert.Equal(2, result.ErrorList.Count);
        Assert.Contains(result.ErrorList, e => e.Contains("Missing file"));
        Assert.Contains(result.ErrorList, e => e.Contains("Bad URL"));
        Assert.Equal(new[] { existingFile, folder, "https://example.com/docs?q=1" }, platform.Started.Select(p => p.FileName).ToArray());
        Assert.All(platform.Started, psi => Assert.True(psi.UseShellExecute));
        Assert.Empty(platform.Placements);
    }

    [Fact]
    public async Task A_missing_script_file_is_a_clear_error_and_does_not_start_powershell()
    {
        var platform = new FakeWorkspacePlatform();
        string missingScript = Path.Combine(Path.GetTempPath(), "ironman-missing-" + Guid.NewGuid().ToString("N") + ".ps1");
        var environment = Env(
            MissingDisplayBehavior.CancelIfMissing,
            Script("Missing script", missingScript));

        WorkspaceRunResult result = await Runner(platform).RunEnvironmentAsync(environment, Settings(), Displays);

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
        Assert.Contains("Missing script", Assert.Single(result.ErrorList));
        Assert.Contains("not found", result.ErrorList[0].ToLowerInvariant());
    }

    // ---- Quick targets -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task QuickTarget_with_a_harmless_missing_path_returns_a_failure_result_and_does_not_throw()
    {
        var runner = new WorkspaceRunner(); // production platform
        string missingExe = Path.Combine(Path.GetTempPath(), "ironman-missing-" + Guid.NewGuid().ToString("N"), "not-a-real-app.exe");

        WorkspaceRunResult result = await runner.RunQuickTargetAsync(new QuickTarget
        {
            Name = "Ghost",
            TargetPath = missingExe,
        });

        Assert.False(result.Success);
        Assert.NotEmpty(result.ErrorList);
        Assert.Contains("Ghost", result.Summary);
        Assert.Contains("not found", result.ErrorList[0].ToLowerInvariant());
    }

    [Fact]
    public async Task QuickTarget_with_an_empty_path_or_null_target_returns_failure()
    {
        var runner = new WorkspaceRunner();

        WorkspaceRunResult empty = await runner.RunQuickTargetAsync(new QuickTarget { Name = "", TargetPath = "   " });
        Assert.False(empty.Success);
        Assert.NotEmpty(empty.ErrorList);
        Assert.Contains("(unnamed quick target)", empty.Summary);

        WorkspaceRunResult none = await runner.RunQuickTargetAsync(null!);
        Assert.False(none.Success);
        Assert.NotEmpty(none.ErrorList);
    }

    [Fact]
    public async Task QuickTarget_expands_environment_variables_and_passes_arguments_working_directory_and_uses_shell_execute()
    {
        const string pathVar = "IRONMAN_WS_TEST_QUICK_PATH";
        const string argVar = "IRONMAN_WS_TEST_QUICK_ARG";
        const string workVar = "IRONMAN_WS_TEST_QUICK_WORK";
        string? oldPath = Environment.GetEnvironmentVariable(pathVar);
        string? oldArg = Environment.GetEnvironmentVariable(argVar);
        string? oldWork = Environment.GetEnvironmentVariable(workVar);
        try
        {
            Environment.SetEnvironmentVariable(pathVar, "quick-app.exe");
            Environment.SetEnvironmentVariable(argVar, "value");
            Environment.SetEnvironmentVariable(workVar, @"C:\Quick Work Dir");
            var platform = new FakeWorkspacePlatform();
            var target = new QuickTarget
            {
                Name = "Quick",
                TargetPath = $"%{pathVar}%",
                Arguments = $"--arg \"%{argVar}%\"",
                WorkingDirectory = $"%{workVar}%",
            };

            WorkspaceRunResult result = await Runner(platform).RunQuickTargetAsync(target);

            Assert.True(result.Success, result.Summary);
            Assert.Contains("Quick", result.Summary);
            var psi = Assert.Single(platform.Started);
            Assert.Equal("quick-app.exe", psi.FileName);
            Assert.Equal("--arg \"value\"", psi.Arguments);
            Assert.Equal(@"C:\Quick Work Dir", psi.WorkingDirectory);
            Assert.True(psi.UseShellExecute);
            Assert.Empty(platform.Placements);
            Assert.Equal(0, platform.WaitCalls);
        }
        finally
        {
            Environment.SetEnvironmentVariable(pathVar, oldPath);
            Environment.SetEnvironmentVariable(argVar, oldArg);
            Environment.SetEnvironmentVariable(workVar, oldWork);
        }
    }

    [Fact]
    public async Task QuickTarget_start_failure_is_returned_as_a_failure_result()
    {
        var platform = new FakeWorkspacePlatform
        {
            OnStart = _ => throw new InvalidOperationException("simulated quick target failure"),
        };

        WorkspaceRunResult result = await Runner(platform).RunQuickTargetAsync(new QuickTarget
        {
            Name = "Bad quick target",
            TargetPath = "quick-app.exe",
        });

        Assert.False(result.Success);
        string error = Assert.Single(result.ErrorList);
        Assert.Contains("Bad quick target", error);
        Assert.Contains("simulated quick target failure", error);
        Assert.Contains("Bad quick target", result.Summary);
    }

    [Fact]
    public async Task QuickTarget_with_a_cancelled_token_does_not_start_anything()
    {
        var platform = new FakeWorkspacePlatform();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        WorkspaceRunResult result = await Runner(platform).RunQuickTargetAsync(
            new QuickTarget { Name = "Quick", TargetPath = "quick-app.exe" }, cts.Token);

        Assert.False(result.Success);
        Assert.Empty(platform.Started);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception) { /* best effort cleanup */ }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception) { /* best effort cleanup */ }
    }
}
