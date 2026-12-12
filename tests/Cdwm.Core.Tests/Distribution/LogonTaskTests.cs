using System.Xml.Linq;

namespace Cdwm.Core.Tests.Distribution;

public class LogonTaskTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static readonly XElement Task = XDocument.Parse(RepoFiles.ReadText("installer/logon-task.xml")).Root!;

    private static string Value(params string[] path)
    {
        var element = path.Aggregate(Task, (current, name) =>
            current.Element(Ns + name) ?? throw new Xunit.Sdk.XunitException(
                $"missing <{name}> under <{current.Name.LocalName}>"));
        return element.Value.Trim();
    }

    [Fact]
    public void Is_a_task_scheduler_1_2_definition_with_its_description()
    {
        Assert.Equal(Ns + "Task", Task.Name);
        Assert.Equal("1.2", (string?)Task.Attribute("version"));
        Assert.Equal("Starts CosmicDWM at logon", Value("RegistrationInfo", "Description"));
    }

    [Fact]
    public void Triggers_only_at_logon_of_the_placeholder_user()
    {
        var triggers = Task.Element(Ns + "Triggers")!.Elements().ToList();

        var trigger = Assert.Single(triggers);
        Assert.Equal(Ns + "LogonTrigger", trigger.Name);
        Assert.Equal("__CDWM_USER__", Value("Triggers", "LogonTrigger", "UserId"));
        Assert.Equal("true", Value("Triggers", "LogonTrigger", "Enabled"));
    }

    [Fact]
    public void Runs_elevated_with_the_interactive_token_of_the_placeholder_user()
    {
        var principal = Assert.Single(Task.Element(Ns + "Principals")!.Elements(Ns + "Principal"));

        Assert.Equal("__CDWM_USER__", principal.Element(Ns + "UserId")?.Value);
        Assert.Equal("InteractiveToken", principal.Element(Ns + "LogonType")?.Value);
        Assert.Equal("HighestAvailable", principal.Element(Ns + "RunLevel")?.Value);
        Assert.Null(principal.Element(Ns + "GroupId"));
    }

    [Theory]
    [InlineData("MultipleInstancesPolicy", "IgnoreNew")]
    [InlineData("DisallowStartIfOnBatteries", "false")]
    [InlineData("StopIfGoingOnBatteries", "false")]
    [InlineData("ExecutionTimeLimit", "PT0S")]
    [InlineData("AllowHardTerminate", "true")]
    [InlineData("StartWhenAvailable", "false")]
    [InlineData("Priority", "7")]
    public void Settings_keep_it_running_forever_as_a_single_instance(string setting, string expected) =>
        Assert.Equal(expected, Value("Settings", setting));

    [Fact]
    public void Does_not_stop_when_the_machine_leaves_idle()
    {
        Assert.Equal("false", Value("Settings", "IdleSettings", "StopOnIdleEnd"));
    }

    [Fact]
    public void Runs_the_placeholder_executable_with_no_arguments_or_working_directory()
    {
        var exec = Assert.Single(Task.Element(Ns + "Actions")!.Elements());

        Assert.Equal(Ns + "Exec", exec.Name);
        Assert.Equal("__CDWM_EXE__", exec.Element(Ns + "Command")?.Value);
        Assert.Null(exec.Element(Ns + "Arguments"));
        Assert.Null(exec.Element(Ns + "WorkingDirectory"));
    }
}
