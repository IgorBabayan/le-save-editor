namespace LE.SaveEditor.Services.Desktop;

/// <summary>
/// Adds the editor to the desktop's application menu (a freedesktop.org <c>.desktop</c> file on Linux).
/// </summary>
public interface IDesktopEntryService
{
    /// <summary>Whether this platform uses desktop entries; the title bar button is shown only then.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Writes (or replaces) the desktop entry and its icon for the running executable.
    /// </summary>
    /// <returns>Full path of the written <c>.desktop</c> file.</returns>
    /// <exception cref="PlatformNotSupportedException">The platform has no desktop entries.</exception>
    Task<string> CreateAsync(CancellationToken cancellationToken = default);
}
