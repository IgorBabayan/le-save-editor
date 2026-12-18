using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Text;
using Avalonia.Platform;

namespace LE.SaveEditor.Services.Desktop;

/// <summary>
/// Writes <c>$XDG_DATA_HOME/applications/le-save-editor.desktop</c> (default <c>~/.local/share</c>) and the editor icon,
/// so the editor shows up in the application menu / launcher. Linux releases are a plain <c>.tar.gz</c>, so nothing
/// else creates this entry.
/// </summary>
/// <remarks>
/// Adapted from ED Assistant's <c>DesktopService</c>. Differences: the icon is the largest PNG frame of <c>App.ico</c>
/// copied as is (no image decoding) and only rewritten when it changed; <c>Exec</c> values are escaped as the Desktop
/// Entry Specification requires (quoting rules first, then string escaping); both files are replaced atomically.
/// </remarks>
public sealed class LinuxDesktopEntryService : IDesktopEntryService
{
    /// <summary>Desktop file and icon name; also the X11 WM class (see <see cref="Program"/>).</summary>
    public const string AppId = "le-save-editor";

    public const string DesktopFileName = AppId + ".desktop";

    private const string IconFileName = AppId + ".png";

    private static readonly Uri IconAssetUri = new("avares://LE.SaveEditor/App.ico");

    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _dataHome;
    private readonly Func<string> _getExec;
    private readonly Func<Stream> _openIcon;

    public LinuxDesktopEntryService()
        : this(GetDataHome(), GetExecCommand, () => AssetLoader.Open(IconAssetUri))
    {
    }

    /// <summary>Creates the service with explicit dependencies (tests).</summary>
    /// <param name="dataHome">XDG data home; <c>applications</c> and <c>icons</c> are created below it.</param>
    /// <param name="getExec">Ready-to-write <c>Exec</c> value (already escaped).</param>
    /// <param name="openIcon">Opens the <c>.ico</c> the PNG icon is taken from.</param>
    public LinuxDesktopEntryService(string dataHome, Func<string> getExec, Func<Stream> openIcon)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataHome);
        ArgumentNullException.ThrowIfNull(getExec);
        ArgumentNullException.ThrowIfNull(openIcon);

        _dataHome = dataHome;
        _getExec = getExec;
        _openIcon = openIcon;
    }

    public bool IsSupported => true;

    public async Task<string> CreateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var exec = _getExec();

        var iconPath = Path.Combine(_dataHome, "icons", "hicolor", "256x256", "apps", IconFileName);
        await WriteIconAsync(iconPath, cancellationToken).ConfigureAwait(false);

        var desktopPath = Path.Combine(_dataHome, "applications", DesktopFileName);
        var content = Utf8NoBom.GetBytes(BuildEntry(exec, iconPath));
        await WriteAtomicallyAsync(desktopPath, content, cancellationToken).ConfigureAwait(false);

        // Launchers only start entries they may execute (some file managers also ask before running others).
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(desktopPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        return desktopPath;
    }

    /// <summary>Text of the desktop entry.</summary>
    /// <param name="exec">Escaped <c>Exec</c> value (<see cref="QuoteExecArgument"/>).</param>
    /// <param name="iconPath">Absolute icon path: works without an icon theme cache refresh.</param>
    public static string BuildEntry(string exec, string iconPath) =>
        new StringBuilder(384)
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Version=1.5\n")
            .Append("Name=Last Epoch Save Editor\n")
            .Append("GenericName=Save Editor\n")
            .Append("Comment=Save editor for Last Epoch offline characters\n")
            .Append("Categories=Game;\n")
            .Append("Keywords=Last Epoch;save;editor;character;stash;\n")
            .Append("Terminal=false\n")
            .Append("StartupNotify=true\n")
            .Append("StartupWMClass=").Append(AppId).Append('\n')
            .Append("Exec=").Append(exec).Append('\n')
            .Append("Icon=").Append(EscapeString(iconPath)).Append('\n')
            .ToString();

    /// <summary>
    /// Quotes one <c>Exec</c> argument: reserved characters inside the quotes get a backslash (quoting rules), then the
    /// whole value is escaped as a desktop entry string, so <c>"</c> becomes <c>\\"</c> and <c>\</c> becomes
    /// <c>\\\\</c>; <c>%</c> is doubled because it starts a field code.
    /// </summary>
    public static string QuoteExecArgument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var builder = new StringBuilder(value.Length + 8).Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"' or '`' or '$':
                    builder.Append(@"\\").Append(c);
                    break;
                case '\\':
                    builder.Append(@"\\\\");
                    break;
                case '%':
                    builder.Append("%%");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                case '\r':
                    builder.Append(@"\r");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>Escapes a desktop entry string value (<c>Icon</c>).</summary>
    public static string EscapeString(string value) =>
        value.Replace(@"\", @"\\")
            .Replace("\n", @"\n")
            .Replace("\t", @"\t")
            .Replace("\r", @"\r");

    /// <summary>
    /// The <c>Exec</c> value of the running editor: the AppImage when started from one, the apphost of the
    /// native release, or <c>dotnet LE.SaveEditor.dll</c> in a framework-dependent (development) run.
    /// </summary>
    public static string BuildExecCommand(string? appImage, string? processPath, string? entryAssemblyPath)
    {
        if (!string.IsNullOrWhiteSpace(appImage))
            return QuoteExecArgument(appImage);

        if (string.IsNullOrWhiteSpace(processPath))
            throw new InvalidOperationException("Cannot determine the editor executable path.");

        var isDotnetHost = string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.Ordinal);
        if (isDotnetHost && !string.IsNullOrWhiteSpace(entryAssemblyPath))
            return QuoteExecArgument(processPath) + " " + QuoteExecArgument(entryAssemblyPath);

        return QuoteExecArgument(processPath);
    }

    /// <summary>
    /// Bytes of the largest PNG frame of an <c>.ico</c> file (a width or height of 0 in the directory means 256).
    /// </summary>
    /// <exception cref="InvalidDataException">The file is no icon or has no PNG frame.</exception>
    public static ReadOnlyMemory<byte> ExtractLargestPng(ReadOnlyMemory<byte> ico)
    {
        var span = ico.Span;
        const int headerSize = 6;
        const int entrySize = 16;

        // ICONDIR: reserved 0, type 1 (icon), count.
        if (span.Length < headerSize ||
            BinaryPrimitives.ReadUInt16LittleEndian(span) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(span[2..]) != 1)
        {
            throw new InvalidDataException("The application icon is not an .ico file.");
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        var bestArea = -1;
        var best = ReadOnlyMemory<byte>.Empty;

        for (var i = 0; i < count; i++)
        {
            var entryOffset = headerSize + i * entrySize;
            if (entryOffset + entrySize > span.Length)
                break;

            var entry = span.Slice(entryOffset, entrySize);
            var width = entry[0] == 0 ? 256 : entry[0];
            var height = entry[1] == 0 ? 256 : entry[1];
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);

            if (offset > (uint)span.Length || size > (uint)span.Length - offset || size < PngSignature.Length)
                continue;

            var image = ico.Slice((int)offset, (int)size);
            var area = width * height;
            if (area > bestArea && image.Span.StartsWith(PngSignature))
            {
                bestArea = area;
                best = image;
            }
        }

        if (bestArea < 0)
            throw new InvalidDataException("The application icon has no PNG image.");

        return best;
    }

    private async Task WriteIconAsync(string iconPath, CancellationToken cancellationToken)
    {
        byte[] ico;
        await using (var source = _openIcon())
        {
            using var buffer = new MemoryStream(source.CanSeek ? (int)source.Length : 0);
            await source.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            ico = buffer.ToArray();
        }

        var png = ExtractLargestPng(ico);

        // Pressing the button again (e.g. after moving the editor) only has to fix Exec: keep an identical icon.
        if (await IsSameContentAsync(iconPath, png, cancellationToken).ConfigureAwait(false))
            return;

        await WriteAtomicallyAsync(iconPath, png, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> IsSameContentAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != content.Length)
            return false;

        var existing = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return content.Span.SequenceEqual(existing);
    }

    /// <summary>Writes next to <paramref name="path"/> and renames, so a launcher never reads a half-written file.</summary>
    private static async Task WriteAtomicallyAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 1, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary><c>$XDG_DATA_HOME</c> when it is an absolute path (as the spec requires), else <c>~/.local/share</c>.</summary>
    public static string GetDataHome(string? xdgDataHome, string userProfile) =>
        !string.IsNullOrWhiteSpace(xdgDataHome) && Path.IsPathFullyQualified(xdgDataHome)
            ? xdgDataHome
            : Path.Combine(userProfile, ".local", "share");

    private static string GetDataHome() =>
        GetDataHome(
            Environment.GetEnvironmentVariable("XDG_DATA_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    private static string GetExecCommand() =>
        BuildExecCommand(
            Environment.GetEnvironmentVariable("APPIMAGE"),
            Environment.ProcessPath,
            GetEntryAssemblyPath());

    /// <summary>
    /// <c>LE.SaveEditor.dll</c> next to the editor, for a run started by <c>dotnet</c>. Not <c>Assembly.Location</c>:
    /// that is empty in the released editor (compiled ahead of time, see <c>PublishAot</c>), which has no such file.
    /// </summary>
    private static string? GetEntryAssemblyPath() =>
        Assembly.GetEntryAssembly()?.GetName().Name is { Length: > 0 } name
            ? Path.Combine(AppContext.BaseDirectory, name + ".dll")
            : null;
}
