using Cdwm.Core.Windows;

namespace Cdwm.Core.Overlays;

// Menus, tooltips, shell surfaces and CDWM's own windows must not move the outline away from the last real window.
public sealed class FocusFilter(WindowClassifier classifier)
{
    private readonly WindowClassifier _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));

    public bool IsRealFocus(WindowSnapshot? snapshot)
    {
        if (snapshot is null || snapshot.IsOwnProcess)
            return false;

        var classification = _classifier.Classify(snapshot);
        // An elevated app CDWM cannot move is still the window the user is working in.
        return classification.Disposition != WindowDisposition.Ignore
            || classification.Reason == ClassificationReason.Elevated;
    }
}
