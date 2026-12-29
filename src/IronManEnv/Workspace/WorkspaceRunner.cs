using System.Diagnostics;
using System.Text;
using IronManEnv.Core;

namespace IronManEnv.Workspace;

/// <summary>
/// Launches the enabled actions of an environment in order, applies multi-monitor window placements to
/// Application windows and launches quick targets. Never throws: every failure ends up in the
/// <see cref="WorkspaceRunResult"/> (a failing action does not stop the following ones).
/// </summary>
public sealed class WorkspaceRunner : IWorkspaceRunner
{
    internal static readonly TimeSpan DefaultWindowWaitTimeout = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlySet<IntPtr> NoWindows = new HashSet<IntPtr>();

    private readonly IWorkspacePlatform _platform;
    private readonly TimeSpan _windowWaitTimeout;

    /// <summary>Creates a runner backed by the real Windows platform.</summary>
    public WorkspaceRunner() : this(new WindowsWorkspacePlatform(), DefaultWindowWaitTimeout)
    {
    }

    /// <summary>Creates a runner with a substitute platform (tests) and an optional window-wait budget.</summary>
    internal WorkspaceRunner(IWorkspacePlatform platform, TimeSpan? windowWaitTimeout = null)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _windowWaitTimeout = windowWaitTimeout ?? DefaultWindowWaitTimeout;
        if (_windowWaitTimeout < TimeSpan.Zero) _windowWaitTimeout = TimeSpan.Zero;
    }

    /// <inheritdoc />
    public async Task<WorkspaceRunResult> RunEnvironmentAsync(
        EnvironmentProfile environment,
        AppSettings settings,
        IReadOnlyList<DisplayInfo> displays,
        Func<EnvironmentAction, Task<bool>>? confirmAction = null,
        CancellationToken ct = default)
    {
        try
        {
            if (environment is null)
                return WorkspaceRunResult.Fail("No environment was supplied.", "The environment is missing.");

            if (ct.IsCancellationRequested)
                return WorkspaceRunResult.Fail("The environment run was cancelled before it started.", "The run was cancelled.");

            string environmentName = WorkspacePreflight.EnvironmentLabel(environment);
            IReadOnlyList<DisplayInfo> liveDisplays = displays ?? Array.Empty<DisplayInfo>();

            var enabled = new List<EnvironmentAction>();
            if (environment.Actions is not null)
            {
                foreach (EnvironmentAction action in environment.Actions)
                {
                    if (action is not null && action.Enabled) enabled.Add(action);
                }
            }

            // Preflight: when any enabled, positioned Application needs a display that is not connected,
            // either fail before launching ANYTHING (CancelIfMissing) or remember it to skip just that
            // window action (LaunchAvailable).
            IReadOnlyList<MissingDisplayIssue> missing = WorkspacePreflight.FindMissingDisplays(environment, liveDisplays);
            var missingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MissingDisplayIssue issue in missing) missingIds.Add(issue.DisplayId ?? string.Empty);

            if (missing.Count > 0 && environment.MissingDisplayBehavior == MissingDisplayBehavior.CancelIfMissing)
                return WorkspacePreflight.BuildCancelResult(environmentName, missing);

            int total = 0;
            foreach (EnvironmentAction action in enabled)
            {
                if (action.Kind != ActionKind.Comment) total++;
            }
            int completed = 0;
            var errors = new List<string>();
            var warnings = new List<string>();
            bool cancelled = false;

            foreach (EnvironmentAction action in enabled)
            {
                if (ct.IsCancellationRequested) { cancelled = true; break; }
                if (action.Kind == ActionKind.Comment) continue; // comments are no-ops

                string label = WorkspacePreflight.ActionLabel(action);

                // Resolve the placement target before doing anything for Application actions.
                DisplayInfo? display = null;
                WindowPlacement? placement = action.Placement;
                if (action.Kind == ActionKind.Application && placement is not null)
                {
                    string placementDisplayId = (placement.DisplayId ?? string.Empty).Trim();
                    if (placementDisplayId.Length > 0 && !missingIds.Contains(placementDisplayId))
                        display = WorkspacePreflight.FindDisplay(liveDisplays, placementDisplayId);

                    if (display is null)
                    {
                        // LaunchAvailable mode (CancelIfMissing already returned above): skip only this
                        // positioned window action; everything else keeps running.
                        warnings.Add(
                            $"Action '{label}' was skipped because display '{WorkspacePreflight.DisplayText(placement.DisplayId)}' is not connected.");
                        continue;
                    }
                }

                if (action.ConfirmBeforeRun && confirmAction is not null)
                {
                    bool confirmed;
                    try
                    {
                        confirmed = await confirmAction(action).ConfigureAwait(true);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Action '{label}' was not run because its confirmation failed: {ex.Message}");
                        break;
                    }

                    if (!confirmed)
                    {
                        return BuildResult(
                            environmentName, completed, total, errors, warnings,
                            $"Stopped before '{label}': confirmation was declined.",
                            forceFailure: true);
                    }
                }

                try
                {
                    ActionOutcome outcome = await RunActionAsync(action, label, display, warnings, errors, ct).ConfigureAwait(true);
                    if (outcome == ActionOutcome.Completed) completed++;
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    errors.Add($"Action '{label}' failed unexpectedly: {ex.Message}");
                }
            }

            if (cancelled) errors.Add("The run was cancelled.");

            if (total == 0 && errors.Count == 0 && warnings.Count == 0 && !cancelled)
                return WorkspaceRunResult.Ok($"Environment '{environmentName}' has no enabled actions to run.");

            string? note = cancelled ? $"Run cancelled after {completed} of {total} action(s)." : null;
            return BuildResult(environmentName, completed, total, errors, warnings, note);
        }
        catch (Exception ex)
        {
            return WorkspaceRunResult.Fail($"The environment run failed unexpectedly: {ex.Message}", ex.Message);
        }
    }

    /// <inheritdoc />
    public Task<WorkspaceRunResult> RunQuickTargetAsync(QuickTarget target, CancellationToken ct = default)
    {
        try
        {
            if (ct.IsCancellationRequested)
                return Task.FromResult(WorkspaceRunResult.Fail("The quick target was cancelled.", "Cancelled."));

            if (target is null)
                return Task.FromResult(WorkspaceRunResult.Fail("No quick target was supplied.", "The quick target is missing."));

            string label = string.IsNullOrWhiteSpace(target.Name) ? "(unnamed quick target)" : target.Name.Trim();
            string file = CommandLineBuilder.ExpandPath(target.TargetPath);
            if (file.Length == 0)
            {
                return Task.FromResult(WorkspaceRunResult.Fail(
                    $"Quick target '{label}' has no program path.",
                    $"Quick target '{label}': the program path is empty."));
            }

            // Never let the shell show its own "Windows cannot find ..." dialog for a plainly missing path.
            if (IsMissingFullyQualifiedPath(file))
            {
                return Task.FromResult(WorkspaceRunResult.Fail(
                    $"Could not launch quick target '{label}': the program was not found at '{file}'.",
                    $"Quick target '{label}': program not found: '{file}'."));
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = file,
                Arguments = CommandLineBuilder.Expand(target.Arguments),
                UseShellExecute = true,
            };
            string workingDirectory = CommandLineBuilder.ExpandPath(target.WorkingDirectory);
            if (workingDirectory.Length > 0) startInfo.WorkingDirectory = workingDirectory;

            try
            {
                IProcessHandle? handle = _platform.Start(startInfo);
                handle?.Dispose();
            }
            catch (Exception ex)
            {
                return Task.FromResult(WorkspaceRunResult.Fail(
                    $"Could not launch quick target '{label}': {ex.Message}",
                    $"Quick target '{label}': {ex.Message}"));
            }

            return Task.FromResult(WorkspaceRunResult.Ok($"Launched quick target '{label}'."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(WorkspaceRunResult.Fail($"Could not launch the quick target: {ex.Message}", ex.Message));
        }
    }

    // ---- Action dispatch -------------------------------------------------------------------------------------------

    private enum ActionOutcome
    {
        Completed,
        Failed,
    }

    private async Task<ActionOutcome> RunActionAsync(
        EnvironmentAction action,
        string label,
        DisplayInfo? display,
        List<string> warnings,
        List<string> errors,
        CancellationToken ct)
    {
        switch (action.Kind)
        {
            case ActionKind.Comment:
                return ActionOutcome.Completed;

            case ActionKind.Application:
                return await RunApplicationAsync(action, label, display, warnings, errors, ct).ConfigureAwait(true);

            case ActionKind.File:
            {
                string target = CommandLineBuilder.ExpandPath(action.Target);
                if (target.Length == 0) { errors.Add($"Action '{label}': no file is configured."); return ActionOutcome.Failed; }
                if (!File.Exists(target)) { errors.Add($"Action '{label}': file not found: '{target}'."); return ActionOutcome.Failed; }
                return StartShell(label, target, "file", errors);
            }

            case ActionKind.Folder:
            {
                string target = CommandLineBuilder.ExpandPath(action.Target);
                if (target.Length == 0) { errors.Add($"Action '{label}': no folder is configured."); return ActionOutcome.Failed; }
                if (!Directory.Exists(target)) { errors.Add($"Action '{label}': folder not found: '{target}'."); return ActionOutcome.Failed; }
                return StartShell(label, target, "folder", errors);
            }

            case ActionKind.Url:
            {
                string target = CommandLineBuilder.Expand(action.Target).Trim();
                if (target.Length == 0 ||
                    !Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    errors.Add($"Action '{label}': '{Shorten(target)}' is not a valid http(s) URL.");
                    return ActionOutcome.Failed;
                }
                return StartShell(label, target, "URL", errors);
            }

            case ActionKind.PowerShellScript:
            {
                string target = CommandLineBuilder.ExpandPath(action.Target);
                if (target.Length == 0) { errors.Add($"Action '{label}': no PowerShell script is configured."); return ActionOutcome.Failed; }
                if (!File.Exists(target)) { errors.Add($"Action '{label}': PowerShell script not found: '{target}'."); return ActionOutcome.Failed; }
                return StartDetached(label, CommandLineBuilder.BuildStartInfo(action), "PowerShell script", errors);
            }

            case ActionKind.BatchScript:
            {
                string target = CommandLineBuilder.ExpandPath(action.Target);
                if (target.Length == 0) { errors.Add($"Action '{label}': no batch script is configured."); return ActionOutcome.Failed; }
                if (!File.Exists(target)) { errors.Add($"Action '{label}': batch script not found: '{target}'."); return ActionOutcome.Failed; }
                return StartDetached(label, CommandLineBuilder.BuildStartInfo(action), "batch script", errors);
            }

            case ActionKind.Command:
            {
                string command = CommandLineBuilder.Expand(action.Target);
                if (string.IsNullOrWhiteSpace(command)) { errors.Add($"Action '{label}': the inline PowerShell command is empty."); return ActionOutcome.Failed; }
                return StartDetached(label, CommandLineBuilder.BuildStartInfo(action), "inline PowerShell command", errors);
            }

            default:
                errors.Add($"Action '{label}': unknown action type '{action.Kind}'.");
                return ActionOutcome.Failed;
        }
    }

    private async Task<ActionOutcome> RunApplicationAsync(
        EnvironmentAction action,
        string label,
        DisplayInfo? display,
        List<string> warnings,
        List<string> errors,
        CancellationToken ct)
    {
        string target = CommandLineBuilder.ExpandPath(action.Target);
        if (target.Length == 0)
        {
            errors.Add($"Action '{label}': no program is configured.");
            return ActionOutcome.Failed;
        }

        WindowPlacement? placement = action.Placement;
        bool wantsPlacement = placement is not null && display is not null;

        // Refuse an obviously missing fully qualified path up-front so ShellExecute can never show its
        // own modal "cannot find" dialog. Bare executable names are resolved by the shell.
        if (IsMissingFullyQualifiedPath(target))
        {
            errors.Add($"Action '{label}': program not found: '{target}'.");
            return ActionOutcome.Failed;
        }

        PixelRect rect = wantsPlacement ? LayoutMath.ToPixels(display!, placement!) : default;

        if (action.IfRunning == ExistingWindowBehavior.ReuseExisting)
        {
            IntPtr existing = IntPtr.Zero;
            try { existing = _platform.FindExistingWindow(target); }
            catch (Exception) { existing = IntPtr.Zero; }

            if (existing != IntPtr.Zero)
            {
                // Reuse: never start a duplicate; just move the existing window to the requested placement.
                if (wantsPlacement)
                {
                    string? problem = await ApplyPlacementAsync(existing, display!, rect, placement!.State, ct).ConfigureAwait(true);
                    if (problem is not null)
                    {
                        errors.Add($"Action '{label}': the existing window could not be positioned: {problem}");
                        return ActionOutcome.Failed;
                    }
                }
                return ActionOutcome.Completed;
            }
        }

        IReadOnlySet<IntPtr> windowsBeforeLaunch = NoWindows;
        if (wantsPlacement)
        {
            try { windowsBeforeLaunch = _platform.SnapshotVisibleWindows() ?? NoWindows; }
            catch (Exception) { windowsBeforeLaunch = NoWindows; }
        }

        IProcessHandle? handle;
        try
        {
            handle = _platform.Start(CommandLineBuilder.BuildStartInfo(action));
        }
        catch (Exception ex)
        {
            errors.Add($"Action '{label}': could not start '{target}': {ex.Message}");
            return ActionOutcome.Failed;
        }

        if (handle is null)
        {
            errors.Add($"Action '{label}': could not start '{target}': no process was returned.");
            return ActionOutcome.Failed;
        }

        using (handle)
        {
            if (!wantsPlacement) return ActionOutcome.Completed; // launched; the window (if any) is left alone

            IntPtr window = IntPtr.Zero;
            try
            {
                window = await _platform
                    .WaitForWindowAsync(handle, target, windowsBeforeLaunch, _windowWaitTimeout, ct)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                warnings.Add($"Action '{label}': '{Path.GetFileName(target)}' started, but its window could not be located: {ex.Message}");
                return ActionOutcome.Completed;
            }

            if (window == IntPtr.Zero)
            {
                warnings.Add(
                    $"Action '{label}': '{Path.GetFileName(target)}' started, but no usable window appeared within " +
                    $"{_windowWaitTimeout.TotalSeconds:0.#} s, so its window was not positioned.");
                return ActionOutcome.Completed;
            }

            string? problem = await ApplyPlacementAsync(window, display!, rect, placement!.State, ct).ConfigureAwait(true);
            if (problem is not null)
            {
                errors.Add($"Action '{label}': the application started, but its window could not be positioned: {problem}");
                return ActionOutcome.Failed;
            }
            return ActionOutcome.Completed;
        }
    }

    private async Task<string?> ApplyPlacementAsync(
        IntPtr window,
        DisplayInfo display,
        PixelRect rect,
        PlacementState state,
        CancellationToken ct)
    {
        try
        {
            bool supportsPlacement = state is PlacementState.Normal or PlacementState.Maximized or PlacementState.Minimized;
            if (!supportsPlacement) return $"unknown window state '{state}'.";
            var request = new WindowPlacementRequest(window, display, rect, state);
            return await _platform.ApplyPlacementAsync(window, request, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private ActionOutcome StartShell(string label, string target, string what, List<string> errors)
    {
        try
        {
            IProcessHandle? handle = _platform.Start(CommandLineBuilder.ForShellTarget(target));
            handle?.Dispose();
            return ActionOutcome.Completed;
        }
        catch (Exception ex)
        {
            errors.Add($"Action '{label}': could not open the {what} '{Shorten(target)}': {ex.Message}");
            return ActionOutcome.Failed;
        }
    }

    private ActionOutcome StartDetached(string label, ProcessStartInfo startInfo, string what, List<string> errors)
    {
        try
        {
            IProcessHandle? handle = _platform.Start(startInfo);
            handle?.Dispose();
            return ActionOutcome.Completed;
        }
        catch (Exception ex)
        {
            errors.Add($"Action '{label}': could not start the {what}: {ex.Message}");
            return ActionOutcome.Failed;
        }
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------

    private static bool IsMissingFullyQualifiedPath(string target)
    {
        try
        {
            if (!Path.IsPathFullyQualified(target)) return false;
            return !File.Exists(target) && !Directory.Exists(target);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Shorten(string value)
        => value.Length <= 120 ? value : value.Substring(0, 117) + "...";

    private static WorkspaceRunResult BuildResult(
        string environmentName,
        int completed,
        int total,
        List<string> errors,
        List<string> warnings,
        string? note = null,
        bool forceFailure = false)
    {
        var sb = new StringBuilder();
        sb.Append($"Environment '{environmentName}': {completed} of {total} action(s) completed");
        if (errors.Count > 0) sb.Append($", {errors.Count} error(s)");
        if (warnings.Count > 0) sb.Append($", {warnings.Count} warning(s)");
        sb.Append('.');
        if (!string.IsNullOrEmpty(note)) sb.Append(' ').Append(note);
        if (warnings.Count > 0) sb.Append(" Warnings: ").Append(string.Join(" | ", warnings));
        if (errors.Count > 0) sb.Append(" Errors: ").Append(string.Join(" | ", errors));

        bool success = errors.Count == 0 && !forceFailure;
        return new WorkspaceRunResult(success, sb.ToString(), errors.ToArray());
    }
}
