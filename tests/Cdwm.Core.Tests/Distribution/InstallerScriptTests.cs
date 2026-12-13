using System.Text.RegularExpressions;

namespace Cdwm.Core.Tests.Distribution;

public class InstallerScriptTests
{
    private static readonly string Script = RepoFiles.ReadText("installer/cdwm.iss");

    private static readonly Dictionary<string, List<string>> Sections = ReadSections(Script);

    private static Dictionary<string, List<string>> ReadSections(string text)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var header = Regex.Match(line, @"^\[(\w+)\]\s*$");
            if (header.Success)
            {
                current = [];
                sections[header.Groups[1].Value] = current;
                continue;
            }

            if (current is null)
                continue;
            var isCode = ReferenceEquals(current, sections.GetValueOrDefault("Code"));
            if (isCode || (line.Trim().Length > 0 && !line.TrimStart().StartsWith(';')))
                current.Add(line);
        }

        return sections;
    }

    private static List<string> Section(string name) =>
        Sections.TryGetValue(name, out var lines) ? lines : throw new Xunit.Sdk.XunitException($"no [{name}] section");

    private static string Directive(string name)
    {
        var values = Section("Setup")
            .Select(line => Regex.Match(line, @"^\s*(\w+)\s*=\s*(.*?)\s*$"))
            .Where(m => m.Success && m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Groups[2].Value)
            .ToList();
        return Assert.Single(values);
    }

    private static Dictionary<string, string> Entry(string line) =>
        Regex.Matches(line, @"(\w+):\s*(""(?:[^""]|"""")*""|[^;]*)")
            .ToDictionary(
                m => m.Groups[1].Value,
                m => m.Groups[2].Value.Trim() is var v && v.StartsWith('"')
                    ? v[1..^1].Replace("\"\"", "\"")
                    : v,
                StringComparer.OrdinalIgnoreCase);

    private static List<Dictionary<string, string>> Entries(string section) =>
        Section(section).Select(Entry).ToList();

    private static string Code => string.Join('\n', Section("Code"));

    private static string Body(string routineHeaderPattern)
    {
        var match = Regex.Match(Code, routineHeaderPattern + @"[^\n]*\n(?<body>(?:.*\n)*?)end;\s*(?:\n|$)");
        Assert.True(match.Success, $"routine matching '{routineHeaderPattern}' not found in [Code]");
        return match.Groups["body"].Value;
    }

    [Theory]
    [InlineData("PrivilegesRequired", "admin")]
    [InlineData("DefaultDirName", @"{autopf}\CosmicDWM")]
    [InlineData("DisableDirPage", "auto")]
    [InlineData("AppName", "CosmicDWM")]
    [InlineData("AppVersion", "{#AppVersion}")]
    [InlineData("AppPublisher", "eduresser")]
    [InlineData("ArchitecturesAllowed", "x64compatible")]
    [InlineData("ArchitecturesInstallIn64BitMode", "x64compatible")]
    [InlineData("MinVersion", "10.0.19045")]
    [InlineData("UninstallDisplayIcon", @"{app}\cdwm.exe")]
    [InlineData("LicenseFile", @"..\LICENSE")]
    [InlineData("SetupIconFile", @"..\assets\icons\cdwm.ico")]
    [InlineData("CloseApplications", "no")]
    [InlineData("OutputBaseFilename", "CosmicDWM-Setup-{#AppVersion}")]
    public void Setup_is_a_per_machine_x64_install_under_program_files(string directive, string expected) =>
        Assert.Equal(expected, Directive(directive));

    [Fact]
    public void App_id_is_a_fixed_guid()
    {
        Assert.Matches(@"^\{\{[0-9A-Fa-f]{8}-([0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12}\}$", Directive("AppId"));
        Assert.DoesNotContain("{#", Directive("AppId"));
    }

    [Fact]
    public void Version_defaults_but_comes_from_the_command_line_define()
    {
        Assert.Matches(@"(?m)^#ifndef AppVersion\s*\n\s*#define AppVersion ""\d+\.\d+\.\d+""\s*\n#endif", Script);
    }

    [Fact]
    public void Installs_only_cdwm_exe_with_a_start_menu_shortcut_and_no_desktop_icon()
    {
        var installed = Entries("Files").Where(f => !f.GetValueOrDefault("Flags", "").Contains("dontcopy")).ToList();
        var exe = Assert.Single(installed);
        Assert.EndsWith(@"\cdwm.exe", exe["Source"]);
        Assert.Equal("{app}", exe["DestDir"]);

        var icon = Assert.Single(Entries("Icons"));
        Assert.Equal(@"{autoprograms}\CosmicDWM", icon["Name"]);
        Assert.Equal(@"{app}\cdwm.exe", icon["Filename"]);
        Assert.DoesNotContain("{autodesktop}", Script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Registers_the_logon_task_from_the_definition_file_after_installing_the_exe()
    {
        var definition = Assert.Single(Entries("Files"), f => f["Source"] == "logon-task.xml");
        Assert.Contains("dontcopy", definition["Flags"]);
        var exe = Assert.Single(Entries("Files"), f => f["Source"].EndsWith(@"\cdwm.exe"));
        Assert.Equal("RegisterLogonTask", exe["AfterInstall"]);

        var register = Body(@"procedure RegisterLogonTask;");
        Assert.Contains("ExtractTemporaryFile('logon-task.xml')", register);
        Assert.Matches(@"StringChangeEx\(Xml, '__CDWM_USER__', XmlEscape\(User\)", register);
        Assert.Matches(@"StringChangeEx\(Xml, '__CDWM_EXE__', XmlEscape\(ExpandConstant\('\{app\}\\cdwm\.exe'\)\)", register);
        Assert.Contains("SaveUtf16File(XmlPath, Xml)", register);
        Assert.Contains(@"'/Create /TN ""{#TaskName}"" /XML ""' + XmlPath + '"" /F'", register);
        Assert.Contains("RaiseException(", register);
        Assert.Matches(@"(?m)^#define TaskName ""CosmicDWM""\s*$", Script);
    }

    [Fact]
    public void Task_definition_is_written_as_utf16_with_byte_order_mark()
    {
        var save = Body(@"procedure SaveUtf16File");
        Assert.Contains("CreateOleObject('ADODB.Stream')", save);
        Assert.Contains("Stream.Charset := 'unicode'", save);
    }

    [Fact]
    public void Task_targets_the_console_session_user_not_the_elevating_account()
    {
        var user = Body(@"function InteractiveUser: String;");
        Assert.Contains("WTSGetActiveConsoleSessionId", user);
        Assert.Contains("WTSUserName", user);
        Assert.Contains("WTSDomainName", user);
        Assert.Contains(@"Domain + '\' + User", user);
    }

    [Fact]
    public void Asks_cdwm_to_quit_before_upgrading_and_before_uninstalling()
    {
        Assert.Contains("StopCdwm", Body(@"function PrepareToInstall\(var NeedsRestart: Boolean\): String;"));
        var uninstall = Body(@"procedure CurUninstallStepChanged\(CurUninstallStep: TUninstallStep\);");
        Assert.Matches(@"CurUninstallStep = usUninstall then\s+begin\s+StopCdwm;\s+RestoreTaskbar;", uninstall);

        var restore = Body(@"procedure RestoreTaskbar;");
        Assert.Contains(@"Exec(ExpandConstant('{app}\cdwm.exe'), '--restore-taskbar', '', SW_HIDE, ewWaitUntilTerminated", restore);

        var stop = Body(@"procedure StopCdwm;");
        var quit = stop.IndexOf("Exec(Exe, '--quit'", StringComparison.Ordinal);
        var wait = stop.IndexOf("Waited < 5000", StringComparison.Ordinal);
        var kill = stop.IndexOf("'/IM cdwm.exe /F'", StringComparison.Ordinal);
        Assert.True(quit >= 0 && wait > quit && kill > wait, "StopCdwm must run --quit, wait 5 s, then taskkill");
        Assert.Contains(@"ExpandConstant('{app}\cdwm.exe')", stop);
        Assert.Contains(@"ExpandConstant('{sys}\taskkill.exe')", stop);
    }

    [Fact]
    public void Uninstall_deletes_the_logon_task()
    {
        var delete = Assert.Single(Entries("UninstallRun"));
        Assert.Equal(@"{sys}\schtasks.exe", delete["Filename"]);
        Assert.Equal(@"/Delete /TN ""{#TaskName}"" /F", delete["Parameters"]);
        Assert.Contains("runhidden", delete["Flags"]);
    }

    [Fact]
    public void Starts_through_the_task_right_after_install_without_blocking_silent_installs()
    {
        var launch = Assert.Single(Entries("Run"));
        Assert.Equal(@"{sys}\schtasks.exe", launch["Filename"]);
        Assert.Equal(@"/Run /TN ""{#TaskName}""", launch["Parameters"]);
        Assert.DoesNotContain("postinstall", launch["Flags"]);
        Assert.Contains("nowait", launch["Flags"]);
        Assert.DoesNotContain("MsgBox(", Script);
    }
}
