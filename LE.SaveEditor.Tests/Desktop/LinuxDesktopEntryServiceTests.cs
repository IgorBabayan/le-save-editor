using System.IO;
using LE.SaveEditor.Services.Desktop;

namespace LE.SaveEditor.Tests.Desktop;

/// <summary>The Linux application menu entry (<c>le-save-editor.desktop</c>) and its icon.</summary>
public sealed class LinuxDesktopEntryServiceTests : IDisposable
{
    private const string Exec = "\"/opt/LE Save Editor/LE.SaveEditor\"";

    private readonly string _dataHome = Path.Combine(Path.GetTempPath(), "le-desktop-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dataHome))
            Directory.Delete(_dataHome, recursive: true);
    }

    [Fact]
    public async Task Create_WritesTheEntry_AndTheLargestPngOfTheIcon()
    {
        var small = Png(1);
        var large = Png(2, 3);
        var service = Create(() => new MemoryStream(Ico((16, small), (0, large), (32, Png(4)))));

        var path = await service.CreateAsync();

        Assert.Equal(Path.Combine(_dataHome, "applications", "le-save-editor.desktop"), path);
        var iconPath = Path.Combine(_dataHome, "icons", "hicolor", "256x256", "apps", "le-save-editor.png");
        Assert.Equal(large, await File.ReadAllBytesAsync(iconPath));

        var lines = await File.ReadAllLinesAsync(path);
        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains("Type=Application", lines);
        Assert.Contains("Name=Last Epoch Save Editor", lines);
        Assert.Contains("Terminal=false", lines);
        Assert.Contains("StartupWMClass=" + LinuxDesktopEntryService.AppId, lines);
        Assert.Contains("Exec=" + Exec, lines);
        Assert.Contains("Icon=" + iconPath, lines);
    }

    [Fact]
    public async Task Create_WritesUtf8WithoutBom_AndLeavesNoTempFiles()
    {
        var path = await Create().CreateAsync();

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal((byte)'[', bytes[0]);
        Assert.DoesNotContain(Directory.EnumerateFiles(_dataHome, "*", SearchOption.AllDirectories),
            f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_MakesTheEntryExecutable()
    {
        if (OperatingSystem.IsWindows())
            return;

        var path = await Create().CreateAsync();

        Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task CreateAgain_ReplacesExec_AndKeepsAnUnchangedIcon()
    {
        var exec = "\"/old/LE.SaveEditor\"";
        var service = new LinuxDesktopEntryService(_dataHome, () => exec, () => new MemoryStream(Ico((0, Png(7)))));

        var path = await service.CreateAsync();
        var iconPath = Path.Combine(_dataHome, "icons", "hicolor", "256x256", "apps", "le-save-editor.png");
        var written = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(iconPath, written);

        exec = "\"/new/LE.SaveEditor\"";
        await service.CreateAsync();

        var lines = await File.ReadAllLinesAsync(path);
        Assert.Contains("Exec=\"/new/LE.SaveEditor\"", lines);
        Assert.DoesNotContain("Exec=\"/old/LE.SaveEditor\"", lines);
        Assert.Equal(written, File.GetLastWriteTimeUtc(iconPath));
    }

    [Fact]
    public async Task CreateAgain_RewritesAChangedIcon()
    {
        var png = Png(1);
        var service = Create(() => new MemoryStream(Ico((0, png))));
        await service.CreateAsync();

        png = Png(9, 9, 9);
        await service.CreateAsync();

        var iconPath = Path.Combine(_dataHome, "icons", "hicolor", "256x256", "apps", "le-save-editor.png");
        Assert.Equal(png, await File.ReadAllBytesAsync(iconPath));
    }

    [Fact]
    public async Task Create_Cancelled_WritesNothing()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().CreateAsync(cancellation.Token));
        Assert.False(Directory.Exists(_dataHome));
    }

    [Fact]
    public async Task Create_InvalidIcon_Throws_AndWritesNoEntry()
    {
        var service = Create(() => new MemoryStream([1, 2, 3, 4, 5, 6, 7]));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.CreateAsync());
        Assert.False(File.Exists(Path.Combine(_dataHome, "applications", "le-save-editor.desktop")));
    }

    [Fact]
    public void IsSupported() => Assert.True(Create().IsSupported);

    [Fact]
    public async Task NullService_IsNotSupported_AndCreateThrows()
    {
        var service = new NullDesktopEntryService();

        Assert.False(service.IsSupported);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => service.CreateAsync());
    }

    [Fact]
    public void ApplicationIcon_HasAPngFrame()
    {
        // The real App.ico of the editor (the service reads it through avares:// at run time).
        var ico = File.ReadAllBytes(Path.Combine(FindRepositoryRoot(), "LE.SaveEditor", "App.ico"));

        var png = LinuxDesktopEntryService.ExtractLargestPng(ico);

        Assert.True(png.Length > 8);
        Assert.Equal(0x89, png.Span[0]);
    }

    [Theory]
    [InlineData("/opt/le/LE.SaveEditor", "\"/opt/le/LE.SaveEditor\"")]
    [InlineData("/home/me/LE Save Editor/run", "\"/home/me/LE Save Editor/run\"")]
    [InlineData("/a\"b", "\"/a\\\\\"b\"")]
    [InlineData("/a$b", "\"/a\\\\$b\"")]
    [InlineData("/a`b", "\"/a\\\\`b\"")]
    [InlineData("/a\\b", "\"/a\\\\\\\\b\"")]
    [InlineData("/100%/app", "\"/100%%/app\"")]
    public void QuoteExecArgument_FollowsTheDesktopEntrySpec(string value, string expected) =>
        Assert.Equal(expected, LinuxDesktopEntryService.QuoteExecArgument(value));

    [Fact]
    public void BuildExecCommand_PrefersTheAppImage() =>
        Assert.Equal("\"/home/me/LE.AppImage\"",
            LinuxDesktopEntryService.BuildExecCommand("/home/me/LE.AppImage", "/tmp/.mount/LE.SaveEditor", null));

    [Fact]
    public void BuildExecCommand_UsesTheApphost() =>
        Assert.Equal("\"/opt/le/LE.SaveEditor\"",
            LinuxDesktopEntryService.BuildExecCommand(null, "/opt/le/LE.SaveEditor", "/opt/le/LE.SaveEditor.dll"));

    [Fact]
    public void BuildExecCommand_RunsTheDllWhenStartedByDotnet() =>
        Assert.Equal("\"/usr/share/dotnet/dotnet\" \"/src/bin/LE.SaveEditor.dll\"",
            LinuxDesktopEntryService.BuildExecCommand("", "/usr/share/dotnet/dotnet", "/src/bin/LE.SaveEditor.dll"));

    [Fact]
    public void BuildExecCommand_WithoutProcessPath_Throws() =>
        Assert.Throws<InvalidOperationException>(() => LinuxDesktopEntryService.BuildExecCommand(null, null, null));

    [Fact]
    public void GetDataHome_UsesAnAbsoluteXdgDataHome() =>
        Assert.Equal("/data/home", LinuxDesktopEntryService.GetDataHome("/data/home", "/home/me"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/path")]
    public void GetDataHome_FallsBackToLocalShare(string? xdgDataHome) =>
        Assert.Equal(Path.Combine("/home/me", ".local", "share"), LinuxDesktopEntryService.GetDataHome(xdgDataHome, "/home/me"));

    [Fact]
    public void EscapeString_EscapesBackslashesAndControlCharacters() =>
        Assert.Equal(@"a\\b\nc", LinuxDesktopEntryService.EscapeString("a\\b\nc"));

    [Fact]
    public void ExtractLargestPng_TreatsZeroSizeAs256_AndSkipsBmpFrames()
    {
        var bmp = new byte[] { 40, 0, 0, 0, 1, 2, 3, 4, 5, 6 };
        var png64 = Png(5);
        var png256 = Png(6);

        // The 256 px frame is a BMP: the largest PNG (64 px) wins.
        Assert.Equal(png64, LinuxDesktopEntryService.ExtractLargestPng(Ico((0, bmp), (64, png64))).ToArray());
        // A 0 (= 256 px) PNG beats 64 px.
        Assert.Equal(png256, LinuxDesktopEntryService.ExtractLargestPng(Ico((64, png64), (0, png256))).ToArray());
    }

    [Fact]
    public void ExtractLargestPng_IgnoresFramesOutsideTheFile()
    {
        var ico = Ico((0, Png(1)));
        // Point the only frame past the end of the file.
        BitConverter.TryWriteBytes(ico.AsSpan(6 + 12), (uint)ico.Length);

        Assert.Throws<InvalidDataException>(() => LinuxDesktopEntryService.ExtractLargestPng(ico));
    }

    [Fact]
    public void ExtractLargestPng_RejectsNonIcons()
    {
        Assert.Throws<InvalidDataException>(() => LinuxDesktopEntryService.ExtractLargestPng(new byte[3]));
        Assert.Throws<InvalidDataException>(() => LinuxDesktopEntryService.ExtractLargestPng(new byte[] { 0, 0, 2, 0, 0, 0 }));
    }

    private LinuxDesktopEntryService Create(Func<Stream>? openIcon = null) =>
        new(_dataHome, () => Exec, openIcon ?? (() => new MemoryStream(Ico((0, Png(1))))));

    /// <summary>PNG signature followed by <paramref name="payload"/> (enough for the icon directory check).</summary>
    private static byte[] Png(params byte[] payload) =>
        [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, .. payload];

    /// <summary>An .ico with one frame per (size, data); size 0 means 256 px.</summary>
    private static byte[] Ico(params (byte Size, byte[] Data)[] frames)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Length);

        var offset = 6 + 16 * frames.Length;
        foreach (var (size, data) in frames)
        {
            writer.Write(size);
            writer.Write(size);
            writer.Write((byte)0); // colors
            writer.Write((byte)0); // reserved
            writer.Write((ushort)1); // planes
            writer.Write((ushort)32); // bits per pixel
            writer.Write((uint)data.Length);
            writer.Write((uint)offset);
            offset += data.Length;
        }

        foreach (var (_, data) in frames)
            writer.Write(data);

        return stream.ToArray();
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "LE.SaveEditor", "App.ico")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
