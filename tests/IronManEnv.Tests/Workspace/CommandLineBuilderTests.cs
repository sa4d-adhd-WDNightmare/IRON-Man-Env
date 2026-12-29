using System.Diagnostics;
using IronManEnv.Core;
using IronManEnv.Workspace;
using Xunit;

namespace IronManEnv.Tests.Workspace;

public sealed class CommandLineBuilderTests
{
    // ---- QuoteArgument ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("simple", "simple")]
    [InlineData(@"C:\folder\script.ps1", @"C:\folder\script.ps1")]
    [InlineData("أحمد", "أحمد")]
    [InlineData("-NoProfile", "-NoProfile")]
    public void QuoteArgument_leaves_plain_arguments_untouched(string input, string expected)
    {
        Assert.Equal(expected, CommandLineBuilder.QuoteArgument(input));
    }

    [Fact]
    public void QuoteArgument_quotes_whitespace_and_embedded_quotes()
    {
        Assert.Equal("\"two words\"", CommandLineBuilder.QuoteArgument("two words"));
        Assert.Equal("\"say \\\"hi\\\"\"", CommandLineBuilder.QuoteArgument("say \"hi\""));
        Assert.Equal("\"a\tb\"", CommandLineBuilder.QuoteArgument("a\tb"));
        Assert.Equal("\"\"", CommandLineBuilder.QuoteArgument(""));
        Assert.Equal("\"\"", CommandLineBuilder.QuoteArgument(null));
        // Whitespace-only arguments are preserved inside quotes (empty string is the only "" argument).
        Assert.Equal("\"   \"", CommandLineBuilder.QuoteArgument("   "));
    }

    [Fact]
    public void QuoteArgument_doubles_trailing_backslashes_inside_quotes()
    {
        // Without doubling, the closing quote would be escaped and swallowed by CommandLineToArgvW.
        Assert.Equal("\"C:\\dir with space\\\\\"", CommandLineBuilder.QuoteArgument(@"C:\dir with space\"));
        Assert.Equal("\"two words\\\\\"", CommandLineBuilder.QuoteArgument("two words\\"));
    }

    // ---- PowerShell script ------------------------------------------------------------------------------------------

    [Fact]
    public void PowerShellScript_builds_expected_command_line_for_arabic_path_with_spaces()
    {
        const string scriptPath = @"C:\مجلد تجريبي\سكربت التهيئة.ps1";
        var psi = CommandLineBuilder.ForPowerShellScript(scriptPath, "-Name \"أحمد\" -Count 3", @"C:\Work Dir", hidden: false);

        Assert.Equal("powershell.exe", psi.FileName);
        Assert.Equal(
            "-NoProfile -ExecutionPolicy Bypass -File \"C:\\مجلد تجريبي\\سكربت التهيئة.ps1\" -Name \"أحمد\" -Count 3",
            psi.Arguments);
        Assert.Equal(@"C:\Work Dir", psi.WorkingDirectory);
        Assert.False(psi.UseShellExecute);
        Assert.False(psi.CreateNoWindow);
        Assert.Equal(ProcessWindowStyle.Normal, psi.WindowStyle);
    }

    [Fact]
    public void PowerShellScript_omits_arguments_when_none_are_given()
    {
        Assert.Equal(
            "-NoProfile -ExecutionPolicy Bypass -File \"C:\\My Scripts\\run.ps1\"",
            CommandLineBuilder.BuildPowerShellScriptArguments(@"C:\My Scripts\run.ps1", "  "));
        Assert.Equal(
            "-NoProfile -ExecutionPolicy Bypass -File C:\\scripts\\run.ps1",
            CommandLineBuilder.BuildPowerShellScriptArguments(@"C:\scripts\run.ps1", null));
    }

    // ---- Batch script ----------------------------------------------------------------------------------------------

    [Fact]
    public void BatchScript_wraps_the_whole_command_in_quotes_for_cmd_s()
    {
        const string scriptPath = @"C:\My Scripts\تهيئة النظام.cmd";
        const string arguments = "\"first arg\" second --flag=value";

        var psi = CommandLineBuilder.ForBatchScript(scriptPath, arguments, @"C:\Work Dir", hidden: false);

        Assert.Equal("cmd.exe", psi.FileName);
        Assert.Equal(
            "/d /s /c \"\"C:\\My Scripts\\تهيئة النظام.cmd\" \"first arg\" second --flag=value\"",
            psi.Arguments);
        Assert.Equal(@"C:\Work Dir", psi.WorkingDirectory);
        Assert.False(psi.UseShellExecute);
        Assert.False(psi.CreateNoWindow);
    }

    [Fact]
    public void BatchScript_without_arguments_is_still_outer_quoted()
    {
        Assert.Equal(
            "/d /s /c \"\"C:\\My Scripts\\run.cmd\"\"",
            CommandLineBuilder.BuildBatchScriptArguments(@"C:\My Scripts\run.cmd", ""));
    }

    // ---- Inline PowerShell command ----------------------------------------------------------------------------------

    [Fact]
    public void Command_quotes_the_inline_powershell_text()
    {
        var action = new EnvironmentAction
        {
            Name = "List",
            Kind = ActionKind.Command,
            Target = "Get-ChildItem -Path \"C:\\My Folder\" | ForEach-Object { $_.Name }",
        };

        var psi = CommandLineBuilder.BuildStartInfo(action);

        Assert.Equal("powershell.exe", psi.FileName);
        Assert.Equal(
            "-NoProfile -ExecutionPolicy Bypass -Command \"Get-ChildItem -Path \\\"C:\\My Folder\\\" | ForEach-Object { $_.Name }\"",
            psi.Arguments);
        Assert.False(psi.UseShellExecute);
        Assert.False(psi.CreateNoWindow);
        Assert.Equal("", psi.WorkingDirectory);
    }

    // ---- Hidden / visible / working directory ------------------------------------------------------------------------

    [Fact]
    public void Hidden_scripts_and_commands_create_no_window_and_bypass_shell_execute()
    {
        ProcessStartInfo[] all =
        [
            CommandLineBuilder.ForPowerShellScript(@"C:\scripts\a b.ps1", "-x 1", @"C:\Work", hidden: true),
            CommandLineBuilder.ForBatchScript(@"C:\scripts\a b.cmd", "-x 1", @"C:\Work", hidden: true),
            CommandLineBuilder.ForCommand("Write-Output 'hi'", @"C:\Work", hidden: true),
        ];

        Assert.Equal(new[] { "powershell.exe", "cmd.exe", "powershell.exe" }, all.Select(p => p.FileName).ToArray());
        Assert.All(all, psi =>
        {
            Assert.True(psi.CreateNoWindow);
            Assert.False(psi.UseShellExecute);
            Assert.Equal(ProcessWindowStyle.Hidden, psi.WindowStyle);
            Assert.Equal(@"C:\Work", psi.WorkingDirectory);
        });
    }

    [Fact]
    public void Visible_scripts_and_commands_keep_the_console_window_but_still_bypass_shell_execute()
    {
        ProcessStartInfo[] all =
        [
            CommandLineBuilder.ForPowerShellScript(@"C:\scripts\a.ps1", "", "", hidden: false),
            CommandLineBuilder.ForBatchScript(@"C:\scripts\a.cmd", "", "", hidden: false),
            CommandLineBuilder.ForCommand("Get-Date", "", hidden: false),
        ];

        Assert.All(all, psi =>
        {
            Assert.False(psi.CreateNoWindow);
            Assert.False(psi.UseShellExecute);
            Assert.Equal(ProcessWindowStyle.Normal, psi.WindowStyle);
            Assert.Equal("", psi.WorkingDirectory);
        });
    }

    [Fact]
    public void BuildStartInfo_honours_RunHidden_and_WorkingDirectory_for_script_and_command_actions()
    {
        var script = WorkspaceTestData.Script("Hidden script", @"C:\scripts\a.ps1", "-x", @"C:\Work", runHidden: true);
        var batch = WorkspaceTestData.Script("Hidden batch", @"C:\scripts\a.cmd", "", @"C:\Work", runHidden: true, kind: ActionKind.BatchScript);
        var command = WorkspaceTestData.Command("Hidden command", "Get-Date", @"C:\Work", runHidden: true);

        foreach (var psi in new[]
                 {
                     CommandLineBuilder.BuildStartInfo(script),
                     CommandLineBuilder.BuildStartInfo(batch),
                     CommandLineBuilder.BuildStartInfo(command),
                 })
        {
            Assert.True(psi.CreateNoWindow);
            Assert.False(psi.UseShellExecute);
            Assert.Equal(@"C:\Work", psi.WorkingDirectory);
        }
    }

    // ---- Application / shell kinds / environment expansion -----------------------------------------------------------

    [Fact]
    public void Application_uses_shell_execute_with_raw_arguments_and_no_hidden_window()
    {
        var psi = CommandLineBuilder.ForApplication(@"C:\Program Files\My App\app.exe", "--profile \"two words\" --flag", @"C:\Work Dir");

        Assert.Equal(@"C:\Program Files\My App\app.exe", psi.FileName);
        Assert.Equal("--profile \"two words\" --flag", psi.Arguments);
        Assert.Equal(@"C:\Work Dir", psi.WorkingDirectory);
        Assert.True(psi.UseShellExecute);
        Assert.False(psi.CreateNoWindow);
    }

    [Theory]
    [InlineData(ActionKind.File, @"C:\data\report.pdf")]
    [InlineData(ActionKind.Folder, @"C:\data\projects")]
    [InlineData(ActionKind.Url, "https://example.com/docs?q=1")]
    public void Shell_kinds_activate_their_target_through_the_shell(ActionKind kind, string target)
    {
        var action = new EnvironmentAction { Name = "Shell", Kind = kind, Target = target };

        var psi = CommandLineBuilder.BuildStartInfo(action);

        Assert.Equal(target, psi.FileName);
        Assert.True(psi.UseShellExecute);
        Assert.Equal("", psi.Arguments);
    }

    [Fact]
    public void BuildStartInfo_expands_environment_variables_and_strips_surrounding_quotes_from_paths()
    {
        const string dirVar = "IRONMAN_WS_TEST_APP_DIR";
        const string argVar = "IRONMAN_WS_TEST_APP_ARG";
        const string workVar = "IRONMAN_WS_TEST_APP_WORK";
        string baseDir = Path.Combine(Path.GetTempPath(), "IronMan Env Test");
        string workDir = Path.Combine(Path.GetTempPath(), "IronMan Work Dir");
        string? oldDir = Environment.GetEnvironmentVariable(dirVar);
        string? oldArg = Environment.GetEnvironmentVariable(argVar);
        string? oldWork = Environment.GetEnvironmentVariable(workVar);

        try
        {
            Environment.SetEnvironmentVariable(dirVar, baseDir);
            Environment.SetEnvironmentVariable(argVar, "value with spaces");
            Environment.SetEnvironmentVariable(workVar, workDir);

            var action = WorkspaceTestData.App(
                "Expanded app",
                $"\"%{dirVar}%\\my app.exe\"",
                placement: null);
            action.Arguments = $"--flag %{argVar}% --literal";
            action.WorkingDirectory = $"%{workVar}%\\sub";

            var psi = CommandLineBuilder.BuildStartInfo(action);

            Assert.Equal(Path.Combine(baseDir, "my app.exe"), psi.FileName);
            Assert.Equal("--flag value with spaces --literal", psi.Arguments);
            Assert.Equal(Path.Combine(workDir, "sub"), psi.WorkingDirectory);
            Assert.True(psi.UseShellExecute);
        }
        finally
        {
            Environment.SetEnvironmentVariable(dirVar, oldDir);
            Environment.SetEnvironmentVariable(argVar, oldArg);
            Environment.SetEnvironmentVariable(workVar, oldWork);
        }
    }

    [Fact]
    public void ExpandPath_trims_and_removes_one_pair_of_quotes_but_expand_keeps_arguments_verbatim()
    {
        Assert.Equal(@"C:\My Folder\tool.exe", CommandLineBuilder.ExpandPath("  \"C:\\My Folder\\tool.exe\"  "));
        Assert.Equal(@"C:\scripts\a.ps1", CommandLineBuilder.ExpandPath(@"C:\scripts\a.ps1"));
        Assert.Equal("  --flag \"a b\"  ", CommandLineBuilder.Expand("  --flag \"a b\"  "));
        Assert.Equal("", CommandLineBuilder.ExpandPath(null));
    }

    [Fact]
    public void BuildStartInfo_for_script_actions_uses_the_expanded_script_path()
    {
        const string scriptVar = "IRONMAN_WS_TEST_SCRIPT_PATH";
        string? old = Environment.GetEnvironmentVariable(scriptVar);
        try
        {
            Environment.SetEnvironmentVariable(scriptVar, @"C:\My Scripts");
            var action = WorkspaceTestData.Script("Script", $"%{scriptVar}%\\run me.ps1", "-Mode fast");

            var psi = CommandLineBuilder.BuildStartInfo(action);

            Assert.Equal("powershell.exe", psi.FileName);
            Assert.Equal(
                "-NoProfile -ExecutionPolicy Bypass -File \"C:\\My Scripts\\run me.ps1\" -Mode fast",
                psi.Arguments);
        }
        finally
        {
            Environment.SetEnvironmentVariable(scriptVar, old);
        }
    }
}
