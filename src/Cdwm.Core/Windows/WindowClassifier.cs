namespace Cdwm.Core.Windows;

public sealed class WindowClassifier
{
    // Layered windows are usually invisible overlays; these apps draw real windows that way.
    private static readonly HashSet<string> LayeredAllowList = new(StringComparer.OrdinalIgnoreCase) { "steam.exe" };

    // Windows 10 consoles (cmd, PowerShell) are layered for their opacity setting; the process varies, the class not.
    private static readonly HashSet<string> LayeredClassAllowList = new(StringComparer.Ordinal) { "ConsoleWindowClass" };

    private readonly IReadOnlyList<CompiledRule> _rules;
    private readonly bool _cdwmElevated;

    public WindowClassifier(IReadOnlyList<ExceptionRule> rules, bool cdwmElevated)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules.Select(r => new CompiledRule(r)).ToArray();
        _cdwmElevated = cdwmElevated;
    }

    // Order matters: the first rule that decides wins.
    public Classification Classify(WindowSnapshot? snapshot)
    {
        if (snapshot is null || string.IsNullOrEmpty(snapshot.ClassName) || string.IsNullOrEmpty(snapshot.ProcessName))
            return Classification.Ignore(ClassificationReason.Unreadable);

        var s = snapshot;
        if (s.IsOwnProcess)
            return Classification.Ignore(ClassificationReason.OwnWindow);
        if (!s.IsTopLevel || s.Style.HasFlag(WindowStyles.Child))
            return Classification.Ignore(ClassificationReason.NotTopLevel);
        if (!s.Style.HasFlag(WindowStyles.Visible))
            return Classification.Ignore(ClassificationReason.Invisible);
        // A shell-only cloak means "on another virtual desktop", which is still a live window.
        if (s.Cloak.HasFlag(CloakState.App) && !s.Cloak.HasFlag(CloakState.Shell))
            return Classification.Ignore(ClassificationReason.AppCloaked);
        if (s.ExStyle.HasFlag(WindowExStyles.ToolWindow))
            return Classification.Ignore(ClassificationReason.ToolWindow);
        if (s.ExStyle.HasFlag(WindowExStyles.NoActivate))
            return Classification.Ignore(ClassificationReason.NoActivate);

        var captioned = s.Style.HasFlag(WindowStyles.Caption);
        if (s.Owner is not null && !captioned)
            return Classification.Ignore(ClassificationReason.MenuLikePopup);
        if (!captioned)
            return Classification.Ignore(ClassificationReason.NoCaption);
        if (s.ExStyle.HasFlag(WindowExStyles.Layered)
            && !LayeredAllowList.Contains(s.RuleProcessName)
            && !LayeredClassAllowList.Contains(s.ClassName))
            return Classification.Ignore(ClassificationReason.Layered);

        var rule = _rules.FirstOrDefault(r => r.Matches(s))?.Rule;
        if (rule is not null)
        {
            return rule.Disposition switch
            {
                WindowDisposition.Ignore => new(WindowDisposition.Ignore, ClassificationReason.BuiltInIgnore, rule.Name),
                WindowDisposition.Float => new(WindowDisposition.Float, ClassificationReason.BuiltInFloat, rule.Name),
                _ => new(WindowDisposition.Tile, ClassificationReason.Eligible, rule.Name),
            };
        }

        // UIPI blocks moving a higher-integrity window, and unreadable elevation implies higher integrity.
        if (!_cdwmElevated && s.IsElevated != false)
            return Classification.Ignore(ClassificationReason.Elevated);
        if (!s.Style.HasFlag(WindowStyles.ThickFrame) || IsFixedSize(s.DeclaredLimits))
            return Classification.Float(ClassificationReason.FixedSize);
        if (s.ExStyle.HasFlag(WindowExStyles.DlgModalFrame) || s.ClassName is "#32770" or "OperationStatusWindow")
            return Classification.Float(ClassificationReason.Dialog);
        if (s.Owner is not null)
            return Classification.Float(ClassificationReason.OwnedWindow);

        return Classification.Tile();
    }

    public static bool IsFullscreen(WindowSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return !s.Style.HasFlag(WindowStyles.Caption) && s.VisibleFrame.Inset(-1).Contains(s.MonitorBounds);
    }

    private static bool IsFixedSize(SizeLimits? limits) =>
        limits is { } l && l.Min == l.Max && !l.Max.IsEmpty;
}
