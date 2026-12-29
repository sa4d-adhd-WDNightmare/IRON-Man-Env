using IronManEnv.Core;

namespace IronManEnv.Tests.Core;

/// <summary>
/// Shared builders for the Core test-suite. Deliberately touches only Core-owned types so these
/// tests keep compiling while Audio/Workspace/UI/Persistence are being written concurrently.
/// </summary>
internal static class CoreTestData
{
    public const string NotepadPath = @"C:\Windows\System32\notepad.exe";
    public const string Display1 = "DISPLAY1";
    public const string Display2 = "DISPLAY2";

    public static QuickTarget Quick(string id, string name, params string[] phrases) => new()
    {
        Id = id,
        Name = name,
        TargetPath = NotepadPath,
        VoicePhrases = phrases.ToList()
    };

    public static EnvironmentProfile Env(string id, string name, int? clapCount, params string[] phrases) => new()
    {
        Id = id,
        Name = name,
        ClapCount = clapCount,
        VoicePhrases = phrases.ToList()
    };

    public static EnvironmentAction AppAction(string id = "a-app", string name = "Notepad", string? target = null) => new()
    {
        Id = id,
        Name = name,
        Kind = ActionKind.Application,
        Target = target ?? NotepadPath
    };

    public static EnvironmentAction MakeAction(string id, string name, ActionKind kind, string target) => new()
    {
        Id = id,
        Name = name,
        Kind = kind,
        Target = target
    };

    public static WindowPlacement Placement(
        string displayId = Display1,
        double x = 0,
        double y = 0,
        double width = 0.5,
        double height = 1,
        PlacementState state = PlacementState.Normal) => new()
    {
        DisplayId = displayId,
        X = x,
        Y = y,
        Width = width,
        Height = height,
        State = state
    };

    /// <summary>
    /// A fully populated, valid settings snapshot. Validator tests mutate exactly one thing from
    /// this baseline so each failure can be attributed to that single change.
    /// </summary>
    public static AppSettings ValidSettings()
    {
        var work = Env("env-work", "Work", 2, "start work");
        work.Actions = new List<EnvironmentAction>
        {
            AppAction("a-app", "Notepad"),
            MakeAction("a-file", "Notes file", ActionKind.File, @"C:\Docs\notes.txt"),
            MakeAction("a-folder", "Docs folder", ActionKind.Folder, @"C:\Docs"),
            MakeAction("a-url", "Docs site", ActionKind.Url, "https://example.com/docs"),
            MakeAction("a-ps", "Script", ActionKind.PowerShellScript, @"C:\Scripts\start.ps1"),
            MakeAction("a-bat", "Batch", ActionKind.BatchScript, @"C:\Scripts\start.bat"),
            MakeAction("a-cmd", "Command", ActionKind.Command, "echo hello"),
            new EnvironmentAction { Id = "a-comment", Name = "Why", Kind = ActionKind.Comment, Target = "" },
        };
        work.Actions[0].Placement = Placement(Display1, 0.5, 0, 0.5, 1);

        var dev = Env("env-dev", "Dev", null, "start dev");
        dev.Actions = new List<EnvironmentAction> { AppAction("a-dev-app", "Notepad") };

        return new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-chrome", "Chrome", "open chrome") },
            Environments = new List<EnvironmentProfile> { work, dev }
        };
    }

    public static DisplayInfo Display(
        string id = Display1,
        int x = 0,
        int y = 0,
        int width = 1920,
        int height = 1080,
        bool primary = true) => new()
    {
        Id = id,
        DeviceName = @"\\.\" + id,
        Label = id,
        X = x,
        Y = y,
        Width = width,
        Height = height,
        IsPrimary = primary
    };
}
