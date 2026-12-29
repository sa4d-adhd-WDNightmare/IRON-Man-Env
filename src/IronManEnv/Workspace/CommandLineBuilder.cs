using System.Diagnostics;
using System.Text;
using IronManEnv.Core;

namespace IronManEnv.Workspace;

/// <summary>
/// Turns an <see cref="EnvironmentAction"/> into a <see cref="ProcessStartInfo"/>. These helpers are pure:
/// they only build start information and never start a process, which keeps quoting and
/// environment-variable expansion testable without touching the desktop.
/// </summary>
public static class CommandLineBuilder
{
    public const string PowerShellExecutable = "powershell.exe";
    public const string CommandInterpreterExecutable = "cmd.exe";

    private const string PowerShellBaseSwitches = "-NoProfile -ExecutionPolicy Bypass";

    /// <summary>Expands %VARIABLE% references using the current process environment.</summary>
    public static string Expand(string? value) => Environment.ExpandEnvironmentVariables(value ?? string.Empty);

    /// <summary>
    /// Expands environment variables, trims outer whitespace and removes one pair of surrounding double
    /// quotes (a common thing users type when they paste a path).
    /// </summary>
    public static string ExpandPath(string? value)
    {
        string expanded = Expand(value).Trim();
        if (expanded.Length >= 2 && expanded[0] == '"' && expanded[^1] == '"')
            expanded = expanded.Substring(1, expanded.Length - 2).Trim();
        return expanded;
    }

    /// <summary>
    /// Quotes one argument so the Windows command-line parser (CommandLineToArgvW) reconstructs it
    /// exactly. Arguments without whitespace or quotes are returned unchanged.
    /// </summary>
    public static string QuoteArgument(string? argument)
    {
        string value = argument ?? string.Empty;
        if (value.Length != 0 && value.IndexOfAny([' ', '\t', '\n', '\r', '\v', '"']) < 0) return value;

        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                sb.Append(c);
            }
        }
        if (backslashes > 0) sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    // ---- Individual start-info builders -----------------------------------------------------------------------------

    /// <summary>Visible application launch through the shell (so .lnk targets, App Paths and URLs resolve).</summary>
    public static ProcessStartInfo ForApplication(string target, string? arguments, string? workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true,
        };
        if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        return psi;
    }

    /// <summary>Shell activation for a file, folder or URL (UseShellExecute = true).</summary>
    public static ProcessStartInfo ForShellTarget(string target)
        => new() { FileName = target, UseShellExecute = true };

    /// <summary>
    /// powershell.exe -NoProfile -ExecutionPolicy Bypass -File "&lt;script&gt;" &lt;arguments&gt;
    /// </summary>
    public static string BuildPowerShellScriptArguments(string scriptPath, string? arguments)
        => PowerShellBaseSwitches + " -File " + QuoteArgument(scriptPath) + AppendArguments(arguments);

    public static ProcessStartInfo ForPowerShellScript(string scriptPath, string? arguments, string? workingDirectory, bool hidden)
        => CreateConsoleProcess(PowerShellExecutable, BuildPowerShellScriptArguments(scriptPath, arguments), workingDirectory, hidden);

    /// <summary>
    /// cmd.exe /d /s /c ""&lt;script&gt;" &lt;arguments&gt;". The whole command is wrapped in one extra pair of
    /// quotes; /s makes cmd strip exactly that outer pair, so paths and arguments containing spaces,
    /// non-ASCII characters or cmd metacharacters keep working.
    /// </summary>
    public static string BuildBatchScriptArguments(string scriptPath, string? arguments)
    {
        string inner = "\"" + scriptPath + "\"" + AppendArguments(arguments);
        return "/d /s /c \"" + inner + "\"";
    }

    public static ProcessStartInfo ForBatchScript(string scriptPath, string? arguments, string? workingDirectory, bool hidden)
        => CreateConsoleProcess(CommandInterpreterExecutable, BuildBatchScriptArguments(scriptPath, arguments), workingDirectory, hidden);

    /// <summary>powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "&lt;inline text&gt;"</summary>
    public static string BuildCommandArguments(string commandText)
        => PowerShellBaseSwitches + " -Command " + QuoteArgument(commandText);

    public static ProcessStartInfo ForCommand(string commandText, string? workingDirectory, bool hidden)
        => CreateConsoleProcess(PowerShellExecutable, BuildCommandArguments(commandText), workingDirectory, hidden);

    /// <summary>
    /// Builds the start information for an environment action, expanding %VARIABLE% references in the
    /// target, arguments and working directory. Only <see cref="ActionKind.Comment"/> is not supported
    /// (a comment has nothing to launch).
    /// </summary>
    public static ProcessStartInfo BuildStartInfo(EnvironmentAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        switch (action.Kind)
        {
            case ActionKind.Application:
            {
                string target = RequireTarget(action, ExpandPath(action.Target));
                return ForApplication(target, Expand(action.Arguments), ExpandPath(action.WorkingDirectory));
            }
            case ActionKind.File:
            case ActionKind.Folder:
            {
                string target = RequireTarget(action, ExpandPath(action.Target));
                return ForShellTarget(target);
            }
            case ActionKind.Url:
            {
                string target = RequireTarget(action, Expand(action.Target).Trim());
                return ForShellTarget(target);
            }
            case ActionKind.PowerShellScript:
            {
                string target = RequireTarget(action, ExpandPath(action.Target));
                return ForPowerShellScript(target, Expand(action.Arguments), ExpandPath(action.WorkingDirectory), action.RunHidden);
            }
            case ActionKind.BatchScript:
            {
                string target = RequireTarget(action, ExpandPath(action.Target));
                return ForBatchScript(target, Expand(action.Arguments), ExpandPath(action.WorkingDirectory), action.RunHidden);
            }
            case ActionKind.Command:
            {
                string command = RequireTarget(action, Expand(action.Target));
                return ForCommand(command, ExpandPath(action.WorkingDirectory), action.RunHidden);
            }
            default:
                throw new NotSupportedException($"Action kind '{action.Kind}' cannot be launched.");
        }
    }

    private static ProcessStartInfo CreateConsoleProcess(string fileName, string arguments, string? workingDirectory, bool hidden)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = hidden,
            WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
        return psi;
    }

    private static string AppendArguments(string? arguments)
    {
        string trimmed = (arguments ?? string.Empty).Trim();
        return trimmed.Length == 0 ? string.Empty : " " + trimmed;
    }

    private static string RequireTarget(EnvironmentAction action, string expandedTarget)
    {
        if (string.IsNullOrWhiteSpace(expandedTarget))
        {
            string label = string.IsNullOrWhiteSpace(action.Name) ? "(unnamed action)" : action.Name.Trim();
            throw new InvalidOperationException($"Action '{label}' does not have a target.");
        }
        return expandedTarget;
    }
}
