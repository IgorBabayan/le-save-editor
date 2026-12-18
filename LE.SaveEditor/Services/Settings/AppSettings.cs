using LE.SaveEditor.Services.Theming;

namespace LE.SaveEditor.Services.Settings;

/// <summary>User preferences persisted between application runs.</summary>
/// <remarks>
/// Treated as immutable (changed with <c>with</c>). The properties still have setters, not <c>init</c>: the generated
/// JSON serializer (<c>AppDataJsonContext</c>) assigns every init-only property, so a value missing in
/// <c>settings.json</c> (a setting added by a newer version) would become 0 / false instead of keeping its default.
/// </remarks>
public sealed record AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.DefaultNight;

    /// <summary>Folder with Last Epoch offline character saves.</summary>
    public string? SaveFolderPath { get; set; }

    /// <summary>
    /// When enabled, the latest GitHub release is checked on every start and, if newer,
    /// downloaded, installed and the app restarted automatically.
    /// </summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Longest allowed delay for <see cref="RestartDelaySeconds"/>.</summary>
    public const int MaxRestartDelaySeconds = 300;

    /// <summary>
    /// Countdown (in seconds) shown before the editor closes to install a downloaded update.
    /// 0 restarts immediately.
    /// </summary>
    public int RestartDelaySeconds { get; set; } = 5;
}
