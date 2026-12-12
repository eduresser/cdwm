namespace Cdwm.Core.Windows;

public enum CloakMeaning
{
    Visible,
    OtherDesktop,
    Hidden,
}

public static class CloakInterpreter
{
    // The shell cloaks every window of a non-current virtual desktop, so its bit wins over the others.
    public static CloakMeaning Interpret(CloakState state) =>
        state == CloakState.None ? CloakMeaning.Visible
        : state.HasFlag(CloakState.Shell) ? CloakMeaning.OtherDesktop
        : CloakMeaning.Hidden;
}
