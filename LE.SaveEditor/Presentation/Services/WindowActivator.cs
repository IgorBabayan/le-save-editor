using Avalonia.Controls;

namespace LE.SaveEditor.Presentation.Services;

/// <summary>Brings a window of the editor to the front, e.g. when the editor is started again while it is running.</summary>
public static class WindowActivator
{
    /// <summary>
    /// Shows <paramref name="window"/> (restoring it when minimized) and activates it, or the dialog open in front of it.
    /// Call on the UI thread.
    /// </summary>
    public static void BringToFront(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        // A modal dialog (settings, item builder, …) stays in front of its owner and keeps the focus.
        var target = FrontDialog(window) ?? window;
        window.Activate();
        if (!ReferenceEquals(target, window))
            target.Activate();

        // Windows only lets the app in the foreground take the focus; a short topmost flip raises the window anyway.
        var wasTopmost = target.Topmost;
        target.Topmost = true;
        target.Topmost = wasTopmost;
    }

    /// <summary>The last visible window owned by <paramref name="owner"/> (and, in turn, by that one); <c>null</c> when none.</summary>
    private static Window? FrontDialog(Window owner)
    {
        Window? front = null;
        foreach (var owned in owner.OwnedWindows)
        {
            if (owned.IsVisible)
                front = owned;
        }

        return front is null ? null : FrontDialog(front) ?? front;
    }
}
