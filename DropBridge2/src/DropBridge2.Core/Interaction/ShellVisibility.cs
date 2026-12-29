namespace DropBridge2.Core.Interaction;

public enum ForegroundKind { Other, Explorer, MaximizedExplorer, Desktop, Own }

public static class ShellVisibility
{
    public static bool Decide(ForegroundKind foreground, bool visible, bool manualHide,
        bool dragging, bool desktopHasExplorer, bool forceShow = false)
    {
        if (foreground == ForegroundKind.MaximizedExplorer) return false;
        if (dragging) return visible;
        if (manualHide) return false;
        if (forceShow) return true;
        return foreground switch
        {
            ForegroundKind.Explorer => true,
            ForegroundKind.Desktop => visible && desktopHasExplorer,
            ForegroundKind.Own => visible,
            _ => false
        };
    }
}
