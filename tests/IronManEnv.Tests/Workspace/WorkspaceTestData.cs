using IronManEnv.Core;

namespace IronManEnv.Tests.Workspace;

/// <summary>Deterministic displays and action factories shared by the workspace tests.</summary>
internal static class WorkspaceTestData
{
    /// <summary>Primary landscape display at the virtual-screen origin (work area 1920×1040).</summary>
    public static readonly DisplayInfo Main = new()
    {
        Id = @"\\.\DISPLAY1",
        DeviceName = @"\\.\DISPLAY1",
        Label = "Display 1 · Primary · Landscape · 1920×1040",
        MonitorName = "Test Panel A",
        X = 0,
        Y = 0,
        Width = 1920,
        Height = 1040,
        IsPrimary = true,
        IsPortrait = false,
        RotationDegrees = 0,
    };

    /// <summary>Second landscape display directly to the right of the primary one.</summary>
    public static readonly DisplayInfo Secondary = new()
    {
        Id = @"\\.\DISPLAY2",
        DeviceName = @"\\.\DISPLAY2",
        Label = "Display 2 · Landscape · 1920×1032",
        MonitorName = "Test Panel B",
        X = 1920,
        Y = 0,
        Width = 1920,
        Height = 1032,
        IsPrimary = false,
        IsPortrait = false,
        RotationDegrees = 0,
    };

    /// <summary>Portrait display (270°, flipped) with a non-zero origin on the virtual screen.</summary>
    public static readonly DisplayInfo Portrait = new()
    {
        Id = @"\\.\DISPLAY6",
        DeviceName = @"\\.\DISPLAY6",
        Label = "Display 4 · Portrait (flipped) · 1080×1872",
        MonitorName = "Philips 24M1N3200V",
        X = 3840,
        Y = 0,
        Width = 1080,
        Height = 1872,
        IsPrimary = false,
        IsPortrait = true,
        RotationDegrees = 270,
    };

    public static DisplayInfo[] TwoDisplays => [Main, Portrait];

    public static DisplayInfo[] ThreeDisplays => [Main, Secondary, Portrait];

    public static EnvironmentProfile Env(MissingDisplayBehavior behavior, params EnvironmentAction[] actions) => new()
    {
        Name = "Test environment",
        MissingDisplayBehavior = behavior,
        Actions = actions.ToList(),
    };

    public static WindowPlacement Placement(
        string displayId,
        double x = 0,
        double y = 0,
        double width = 1,
        double height = 1,
        PlacementState state = PlacementState.Normal) => new()
    {
        DisplayId = displayId,
        X = x,
        Y = y,
        Width = width,
        Height = height,
        State = state,
    };

    public static EnvironmentAction App(
        string name,
        string target = "test-app.exe",
        WindowPlacement? placement = null,
        ExistingWindowBehavior ifRunning = ExistingWindowBehavior.LaunchNew,
        bool enabled = true,
        bool confirmBeforeRun = false) => new()
    {
        Name = name,
        Kind = ActionKind.Application,
        Target = target,
        Placement = placement,
        IfRunning = ifRunning,
        Enabled = enabled,
        ConfirmBeforeRun = confirmBeforeRun,
    };

    public static EnvironmentAction Script(
        string name,
        string target,
        string arguments = "",
        string workingDirectory = "",
        bool runHidden = false,
        ActionKind kind = ActionKind.PowerShellScript) => new()
    {
        Name = name,
        Kind = kind,
        Target = target,
        Arguments = arguments,
        WorkingDirectory = workingDirectory,
        RunHidden = runHidden,
    };

    public static EnvironmentAction Command(string name, string text, string workingDirectory = "", bool runHidden = false) => new()
    {
        Name = name,
        Kind = ActionKind.Command,
        Target = text,
        WorkingDirectory = workingDirectory,
        RunHidden = runHidden,
    };

    public static EnvironmentAction FileAction(string name, string target, WindowPlacement? placement = null) => new()
    {
        Name = name,
        Kind = ActionKind.File,
        Target = target,
        Placement = placement,
    };

    public static EnvironmentAction FolderAction(string name, string target) => new()
    {
        Name = name,
        Kind = ActionKind.Folder,
        Target = target,
    };

    public static EnvironmentAction UrlAction(string name, string target) => new()
    {
        Name = name,
        Kind = ActionKind.Url,
        Target = target,
    };

    public static EnvironmentAction Comment(string name, WindowPlacement? placement = null, bool confirmBeforeRun = false) => new()
    {
        Name = name,
        Kind = ActionKind.Comment,
        Enabled = true,
        Placement = placement,
        ConfirmBeforeRun = confirmBeforeRun,
    };
}
