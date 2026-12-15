using System.Text.RegularExpressions;

namespace Cdwm.Core.Tests.Distribution;

public class CiWorkflowTests
{
    private static readonly string Workflow = RepoFiles.ReadText(".github/workflows/ci.yml");

    private static List<string> RunCommands() =>
        Regex.Matches(Workflow, @"^\s*(?:-\s+)?run:\s*(.+?)\s*$", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToList();

    [Fact]
    public void Triggers_on_every_push_and_pull_request()
    {
        var on = Regex.Match(Workflow, @"^on:\s*\n((?:[ \t]+.*\n?)*)", RegexOptions.Multiline);
        Assert.True(on.Success, "ci.yml has no 'on:' block");

        var triggers = Regex.Matches(on.Groups[1].Value, @"^[ \t]+([a-z_]+):", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToList();
        Assert.Contains("push", triggers);
        Assert.Contains("pull_request", triggers);
        Assert.DoesNotMatch(@"^[ \t]+(branches|paths|tags)(-ignore)?:", on.Groups[1].Value);
    }

    [Fact]
    public void Runs_on_windows_with_dotnet_10()
    {
        Assert.Matches(@"(?m)^\s*runs-on:\s*windows-latest\s*$", Workflow);
        Assert.Matches(@"(?m)^\s*-?\s*uses:\s*actions/setup-dotnet@", Workflow);
        Assert.Matches(@"(?m)^\s*dotnet-version:\s*['""]?10\.", Workflow);
    }

    [Fact]
    public void Builds_the_whole_solution_then_runs_the_core_tests()
    {
        var commands = RunCommands();

        var restore = commands.FindIndex(c => c.StartsWith("dotnet restore"));
        var build = commands.FindIndex(c => c == "dotnet build Cdwm.slnx -c Release --no-restore");
        var test = commands.FindIndex(c =>
            c == "dotnet test --project tests/Cdwm.Core.Tests/Cdwm.Core.Tests.csproj -c Release");

        Assert.True(restore >= 0, "no dotnet restore step");
        Assert.True(build > restore, "solution build must follow restore");
        Assert.True(test > build, "Core tests must run after the build");
    }
}
