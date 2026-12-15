namespace Cdwm.Core.Windows;

public enum WindowDisposition
{
    Ignore,
    Float,
    Tile,
}

public enum ClassificationReason
{
    Eligible,
    OwnWindow,
    NotTopLevel,
    Invisible,
    AppCloaked,
    ToolWindow,
    NoActivate,
    MenuLikePopup,
    NoCaption,
    Layered,
    BuiltInIgnore,
    Elevated,
    FixedSize,
    Dialog,
    OwnedWindow,
    NoMaximizeBox,
    BuiltInFloat,
    Unreadable,
}

public sealed record Classification(WindowDisposition Disposition, ClassificationReason Reason, string? RuleName)
{
    public static Classification Ignore(ClassificationReason reason) => new(WindowDisposition.Ignore, reason, null);

    public static Classification Float(ClassificationReason reason) => new(WindowDisposition.Float, reason, null);

    public static Classification Tile() => new(WindowDisposition.Tile, ClassificationReason.Eligible, null);
}
