using IronManEnv.Core;

namespace IronManEnv.Workspace;

/// <summary>An enabled, positioned Application action whose display is not connected right now.</summary>
public sealed record MissingDisplayIssue(string ActionId, string ActionName, string DisplayId);

/// <summary>
/// Pure display-resolution helpers shared by the runner and its tests. Nothing here launches or moves
/// anything: it only compares an environment's requested placements with the live display list.
/// </summary>
public static class WorkspacePreflight
{
    /// <summary>
    /// Returns one issue for every enabled <see cref="ActionKind.Application"/> action that has a
    /// <see cref="EnvironmentAction.Placement"/> naming a display that is not in <paramref name="displays"/>.
    /// Actions that are disabled, are not Applications, or have no placement are ignored. The list
    /// preserves the action order.
    /// </summary>
    public static IReadOnlyList<MissingDisplayIssue> FindMissingDisplays(
        EnvironmentProfile? environment,
        IReadOnlyList<DisplayInfo>? displays)
    {
        var missing = new List<MissingDisplayIssue>();
        if (environment?.Actions is null) return missing;

        var liveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (displays is not null)
        {
            foreach (DisplayInfo display in displays)
            {
                if (display is not null && !string.IsNullOrWhiteSpace(display.Id)) liveIds.Add(display.Id.Trim());
            }
        }

        foreach (EnvironmentAction action in environment.Actions)
        {
            if (action is null || !action.Enabled) continue;
            if (action.Kind != ActionKind.Application) continue;
            WindowPlacement? placement = action.Placement;
            if (placement is null) continue;

            string displayId = (placement.DisplayId ?? string.Empty).Trim();
            if (displayId.Length == 0 || !liveIds.Contains(displayId))
            {
                missing.Add(new MissingDisplayIssue(action.Id, ActionLabel(action), displayId));
            }
        }
        return missing;
    }

    /// <summary>Finds a live display by its stable id, case-insensitively. Returns null when it is absent.</summary>
    public static DisplayInfo? FindDisplay(IReadOnlyList<DisplayInfo>? displays, string? displayId)
    {
        if (displays is null || string.IsNullOrWhiteSpace(displayId)) return null;
        string wanted = displayId.Trim();
        foreach (DisplayInfo display in displays)
        {
            if (display is not null && string.Equals(display.Id, wanted, StringComparison.OrdinalIgnoreCase)) return display;
        }
        return null;
    }

    /// <summary>Human readable display id for messages ("(no display selected)" when empty).</summary>
    public static string DisplayText(string? displayId)
        => string.IsNullOrWhiteSpace(displayId) ? "(no display selected)" : displayId.Trim();

    /// <summary>
    /// When the environment is set to <see cref="MissingDisplayBehavior.CancelIfMissing"/> and at least one
    /// required display is missing, returns the failure result the runner should return before launching
    /// anything. Otherwise returns null.
    /// </summary>
    public static WorkspaceRunResult? CheckCancelIfMissing(EnvironmentProfile environment, IReadOnlyList<DisplayInfo>? displays)
    {
        if (environment is null) return null;
        if (environment.MissingDisplayBehavior != MissingDisplayBehavior.CancelIfMissing) return null;
        IReadOnlyList<MissingDisplayIssue> missing = FindMissingDisplays(environment, displays);
        if (missing.Count == 0) return null;
        return BuildCancelResult(EnvironmentLabel(environment), missing);
    }

    internal static WorkspaceRunResult BuildCancelResult(string environmentName, IReadOnlyList<MissingDisplayIssue> missing)
    {
        var errors = new List<string>(missing.Count);
        var groups = new List<string>();
        foreach (var group in missing.GroupBy(
                     issue => issue.DisplayId ?? string.Empty,
                     StringComparer.OrdinalIgnoreCase))
        {
            var names = group.Select(issue => $"'{issue.ActionName}'").Distinct(StringComparer.OrdinalIgnoreCase);
            groups.Add($"'{DisplayText(group.Key)}' needed by {string.Join(", ", names)}");
            foreach (MissingDisplayIssue issue in group)
            {
                errors.Add($"Action '{issue.ActionName}' requires display '{DisplayText(issue.DisplayId)}', which is not connected.");
            }
        }

        string summary =
            $"Environment '{environmentName}' was not started because {missing.Count} positioned action(s) require a missing display: " +
            string.Join("; ", groups) + ". Nothing was launched.";
        return new WorkspaceRunResult(false, summary, errors);
    }

    internal static string ActionLabel(EnvironmentAction action)
        => string.IsNullOrWhiteSpace(action.Name) ? "(unnamed action)" : action.Name.Trim();

    internal static string EnvironmentLabel(EnvironmentProfile environment)
        => string.IsNullOrWhiteSpace(environment.Name) ? "(unnamed environment)" : environment.Name.Trim();
}
