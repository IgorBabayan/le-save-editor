namespace LE.SaveEditor.Services.Desktop;

/// <summary>Windows and macOS: their installers add the editor to the start menu / Applications.</summary>
public sealed class NullDesktopEntryService : IDesktopEntryService
{
    public bool IsSupported => false;

    public Task<string> CreateAsync(CancellationToken cancellationToken = default) =>
        Task.FromException<string>(new PlatformNotSupportedException("Desktop entries are only used on Linux."));
}
