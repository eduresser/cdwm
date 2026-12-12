using System.Text.RegularExpressions;

namespace Cdwm.Core.Windows;

// Patterns are full-match, case-insensitive regexes; null matches anything.
public sealed record ExceptionRule(
    string Name,
    WindowDisposition Disposition,
    string? ProcessPattern,
    string? ClassPattern,
    string? ClassNotPattern,
    string? TitlePattern)
{
    internal static Regex? Compile(string? pattern) =>
        pattern is null
            ? null
            : new Regex($"^(?:{pattern})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}

internal sealed class CompiledRule(ExceptionRule rule)
{
    private readonly Regex? _process = ExceptionRule.Compile(rule.ProcessPattern);
    private readonly Regex? _class = ExceptionRule.Compile(rule.ClassPattern);
    private readonly Regex? _classNot = ExceptionRule.Compile(rule.ClassNotPattern);
    private readonly Regex? _title = ExceptionRule.Compile(rule.TitlePattern);

    public ExceptionRule Rule { get; } = rule;

    public bool Matches(WindowSnapshot s) =>
        (_process is null || _process.IsMatch(s.RuleProcessName))
        && (_class is null || _class.IsMatch(s.ClassName))
        && (_classNot is null || !_classNot.IsMatch(s.ClassName))
        && (_title is null || _title.IsMatch(s.Title));
}
