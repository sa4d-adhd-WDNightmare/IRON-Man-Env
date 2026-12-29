using System.Globalization;
using IronManEnv.Core;

namespace IronManEnv.UI;

/// <summary>Converts between the "one phrase per line" text boxes and phrase lists.</summary>
public static class PhraseText
{
    public static List<string> Parse(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) result.Add(trimmed);
        }
        return result;
    }

    public static string Join(IEnumerable<string>? phrases) =>
        phrases is null ? "" : string.Join(Environment.NewLine, phrases);
}

/// <summary>Normalizes the controller's progress reports (fractions 0..1 or percentages 0..100).</summary>
public static class ProgressMath
{
    public static int ToPercent(double reported)
    {
        if (!double.IsFinite(reported)) return 0;
        var scaled = reported <= 1.0 ? reported * 100.0 : reported;
        return (int)Math.Round(Math.Clamp(scaled, 0.0, 100.0), MidpointRounding.AwayFromZero);
    }
}

/// <summary>Human-readable labels used by lists, combos, and hints. Values stay in sync with Core enums.</summary>
public static class ActionKindText
{
    public static string Label(ActionKind kind) => kind switch
    {
        ActionKind.Application => "Application",
        ActionKind.File => "File",
        ActionKind.Folder => "Folder",
        ActionKind.Url => "URL",
        ActionKind.PowerShellScript => "PowerShell script",
        ActionKind.BatchScript => "Batch script",
        ActionKind.Command => "Command",
        ActionKind.Comment => "Comment",
        _ => kind.ToString()
    };

    public static string ExistingWindowLabel(ExistingWindowBehavior behavior) => behavior switch
    {
        ExistingWindowBehavior.LaunchNew => "LaunchNew — start a new instance",
        ExistingWindowBehavior.ReuseExisting => "ReuseExisting — use the window that is already open",
        _ => behavior.ToString()
    };

    public static string ExistingWindowDescription(ExistingWindowBehavior behavior) => behavior switch
    {
        ExistingWindowBehavior.LaunchNew => "Start a new instance even if one is already running.",
        ExistingWindowBehavior.ReuseExisting => "Do not start another instance; bring the existing window into its saved placement.",
        _ => behavior.ToString()
    };

    public static string MissingDisplayDescription(MissingDisplayBehavior behavior) => behavior switch
    {
        MissingDisplayBehavior.CancelIfMissing => "If any display used by a saved placement is disconnected, cancel the whole launch.",
        MissingDisplayBehavior.LaunchAvailable => "Launch on the connected displays and skip only the actions whose display is missing.",
        _ => behavior.ToString()
    };

    public static string TargetHint(ActionKind kind) => kind switch
    {
        ActionKind.Application => "Executable to launch, for example notepad.exe or a full path to an .exe (a .lnk shortcut also works).",
        ActionKind.File => "File to open with its associated application.",
        ActionKind.Folder => "Folder to open in File Explorer.",
        ActionKind.Url => "An http:// or https:// address to open in the default browser.",
        ActionKind.PowerShellScript => "Full path to a .ps1 script. The script runs through PowerShell.",
        ActionKind.BatchScript => "Full path to a .bat or .cmd script.",
        ActionKind.Command => "Runs in Windows PowerShell 5.1 (powershell.exe -Command). Put the complete PowerShell command in Target — Arguments is not used for Command actions.",
        ActionKind.Comment => "Comment only — it is kept in the layout but never runs.",
        _ => ""
    };

    public static string PlacementStatus(EnvironmentAction action, IReadOnlyList<DisplayInfo>? displays)
    {
        if (action.Placement is null) return action.Kind == ActionKind.Application ? "Not in layout" : "—";

        var placement = action.Placement;
        if (string.IsNullOrWhiteSpace(placement.DisplayId)) return "⚠ no display selected";
        var display = LayoutGeometry.FindDisplayById(displays, placement.DisplayId);
        if (display is null) return "⚠ display not connected";

        var index = -1;
        if (displays is not null)
        {
            for (var i = 0; i < displays.Count; i++)
            {
                if (ReferenceEquals(displays[i], display)) { index = i; break; }
            }
        }

        var title = LayoutGeometry.GetDisplayTitle(display, index);
        var state = placement.State switch
        {
            PlacementState.Maximized => " · max",
            PlacementState.Minimized => " · min",
            _ => ""
        };
        return string.Create(CultureInfo.InvariantCulture,
            $"{title} · {placement.Width * 100:0}×{placement.Height * 100:0}%{state}");
    }
}
