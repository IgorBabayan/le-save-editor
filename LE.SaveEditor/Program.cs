using Avalonia;
using LE.SaveEditor.Services.Desktop;
using LE.SaveEditor.Services.Instance;

namespace LE.SaveEditor;

internal static class Program
{
    /// <summary>
    /// How long a new start waits for a running editor that neither answers nor exits (it is still starting, or closing
    /// right after an update) before giving up.
    /// </summary>
    private static readonly TimeSpan WaitForRunningInstance = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Guard that keeps this the only running editor; <c>null</c> in the XAML previewer, which does not go through
    /// <see cref="Main"/>.
    /// </summary>
    internal static SingleInstanceGuard? InstanceGuard { get; private set; }

    /// <summary>
    /// Entry point. Nothing that uses Avalonia may run before <see cref="BuildAvaloniaApp"/> has started the app:
    /// the platform is initialized there.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        using var guard = new SingleInstanceGuard(SingleInstanceGuard.DefaultLockPath);

        // Another editor is running: it was asked to come to the front, so this one ends before any UI exists.
        if (!guard.TryBecomePrimary(WaitForRunningInstance))
            return 0;

        InstanceGuard = guard;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the XAML previewer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // X11 / XWayland: the WM class matches StartupWMClass of the desktop entry, so the launcher groups the
            // window under the "Last Epoch Save Editor" entry and shows its icon.
            .With(new X11PlatformOptions { WmClass = LinuxDesktopEntryService.AppId })
            .LogToTrace();
}
