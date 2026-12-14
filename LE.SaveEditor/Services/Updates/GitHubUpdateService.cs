using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace LE.SaveEditor.Services.Updates;

/// <summary>
/// Uses the latest published GitHub Release of <c>IgorBabayan/le-save-editor</c>
/// (created by <c>.github/workflows/release-installer.yml</c>) as the update source.
/// </summary>
/// <remarks>
/// Release builds carry the update public key (<see cref="UpdateSignatureVerifier"/>); they install only installers
/// whose <c>.sig</c> asset verifies against it. Builds without the key fall back to the size and SHA-256 checks.
/// </remarks>
public sealed class GitHubUpdateService : IUpdateService, IDisposable
{
    private const string Owner = "IgorBabayan";
    private const string Repository = "le-save-editor";
    private const string InstallerPrefix = "LE.SaveEditor-Setup";

    /// <summary>Inno Setup always names the uninstaller of the first install like this.</summary>
    private const string UninstallerFileName = "unins000.exe";

    public const string RateLimitedMessage = "GitHub's request limit was reached, please try again later.";

    private const string ReleaseTagPathMarker = "/releases/tag/";

    /// <summary>Redirects to <c>.../releases/tag/&lt;tag&gt;</c>; not counted against the GitHub API rate limit.</summary>
    internal static readonly Uri LatestReleasePageUri =
        new($"https://github.com/{Owner}/{Repository}/releases/latest");

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private static readonly string DefaultDownloadFolder =
        Path.Combine(Path.GetTempPath(), "LE.SaveEditor", "Updates");

    private const int BufferSize = 81920;

    private readonly HttpClient _http;
    private readonly string _downloadFolder;
    private readonly UpdateSignatureVerifier? _verifier;

    /// <summary>
    /// True when this build carries an update public key: an installer is then installed only with a valid signature,
    /// even if the key turned out to be unreadable (<see cref="_verifier"/> is <c>null</c> then and every update fails).
    /// </summary>
    private readonly bool _requireSignature;

    public GitHubUpdateService()
        : this(
            new SocketsHttpHandler(),
            Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0)),
            // Only the Windows installer can update in place; Linux and macOS builds are updated by hand.
            OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, UninstallerFileName)),
            DefaultDownloadFolder,
            UpdateSignatureVerifier.GetEmbeddedPublicKey(typeof(GitHubUpdateService).Assembly))
    {
    }

    /// <summary>Creates the service with explicit dependencies (tests).</summary>
    /// <param name="handler">HTTP handler; disposed with the service.</param>
    /// <param name="currentVersion">Version of the running application.</param>
    /// <param name="isInstalled">Whether the app may update itself.</param>
    /// <param name="downloadFolder">Folder for downloaded installers.</param>
    /// <param name="verifier">Signature verifier (disposed with the service), or <c>null</c> to skip signature checks.</param>
    public GitHubUpdateService(
        HttpMessageHandler handler,
        Version currentVersion,
        bool isInstalled,
        string downloadFolder,
        UpdateSignatureVerifier? verifier)
        : this(handler, currentVersion, isInstalled, downloadFolder, verifier, requireSignature: verifier is not null)
    {
    }

    private GitHubUpdateService(
        HttpMessageHandler handler,
        Version currentVersion,
        bool isInstalled,
        string downloadFolder,
        string? embeddedPublicKey)
        : this(
            handler,
            currentVersion,
            isInstalled,
            downloadFolder,
            UpdateSignatureVerifier.TryCreate(embeddedPublicKey, out var verifier) ? verifier : null,
            requireSignature: embeddedPublicKey is not null)
    {
    }

    private GitHubUpdateService(
        HttpMessageHandler handler,
        Version currentVersion,
        bool isInstalled,
        string downloadFolder,
        UpdateSignatureVerifier? verifier,
        bool requireSignature)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(currentVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadFolder);

        CurrentVersion = Normalize(currentVersion);
        IsInstalled = isInstalled;
        _downloadFolder = downloadFolder;
        _verifier = verifier;
        _requireSignature = requireSignature;

        // Timeouts are controlled per call with cancellation tokens (downloads may take a while).
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub rejects API requests without a User-Agent.
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LE.SaveEditor", CurrentVersion.ToString()));
    }

    public Version CurrentVersion { get; }

    public bool IsInstalled { get; }

    public async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        // github.com/<repo>/releases/latest redirects to .../releases/tag/<tag>. Unlike api.github.com it has no
        // 60 requests/hour limit, so the usual "nothing new" answer costs one HEAD request and no API quota.
        var tag = await FindLatestTagAsync(cancellationToken).ConfigureAwait(false);
        if (tag is null || !TryParseVersion(tag, out var tagVersion) || tagVersion <= CurrentVersion)
            return null;

        // Only a real update needs the asset list (names, sizes, digests, download URLs) from the API.
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseApiUri(tag));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);

        // Deleted between the two requests.
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        ThrowIfRateLimited(response);
        response.EnsureSuccessStatusCode();

        await using var json = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var release = await JsonSerializer.DeserializeAsync<ReleaseDto>(json, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);

        if (release is null || release.Draft || release.Prerelease || !TryParseVersion(release.TagName, out var latest))
            return null;

        if (latest <= CurrentVersion)
            return null;

        var asset = SelectInstaller(release.Assets);
        if (asset is null || !Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out var downloadUrl))
            return null;

        Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var pageUrl);

        var signature = SelectSignature(release.Assets!, asset.Name!);
        Uri? signatureUrl = null;
        if (signature is not null)
            Uri.TryCreate(signature.BrowserDownloadUrl, UriKind.Absolute, out signatureUrl);

        return new UpdateInfo(
            latest,
            Path.GetFileName(asset.Name!),
            downloadUrl,
            asset.Size,
            ParseSha256(asset.Digest),
            pageUrl,
            signatureUrl);
    }

    internal static Uri ReleaseApiUri(string tag) =>
        new($"https://api.github.com/repos/{Owner}/{Repository}/releases/tags/{Uri.EscapeDataString(tag)}");

    /// <summary>The tag <c>/releases/latest</c> redirects to, or <c>null</c> when nothing is published.</summary>
    private async Task<string?> FindLatestTagAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, LatestReleasePageUri);
        // For JSON github.com answers this URL itself instead of redirecting.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        ThrowIfRateLimited(response);

        if ((int)response.StatusCode is >= 300 and < 400)
            return ParseReleaseTag(response.Headers.Location);

        response.EnsureSuccessStatusCode();

        // HttpClient follows the redirect: the final URL is the tag page (or /releases when nothing is published).
        return ParseReleaseTag(response.RequestMessage?.RequestUri);
    }

    /// <summary><c>https://github.com/o/r/releases/tag/v1.2.3</c> → <c>v1.2.3</c>; anything else → <c>null</c>.</summary>
    public static string? ParseReleaseTag(Uri? location)
    {
        if (location is null)
            return null;

        var path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        var index = path.LastIndexOf(ReleaseTagPathMarker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;

        var tag = Uri.UnescapeDataString(path[(index + ReleaseTagPathMarker.Length)..].TrimEnd('/'));
        return tag.Length == 0 || tag.Contains('/') ? null : tag;
    }

    /// <summary>GitHub's anonymous limit is 60 API requests an hour: say so instead of "403 (rate limit exceeded)".</summary>
    private static void ThrowIfRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException(RateLimitedMessage, null, response.StatusCode);
    }

    public async Task<string> DownloadAsync(
        UpdateInfo update,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        // The signature is tiny: fetching it first rejects an unsigned release before the large download starts.
        var signature = await DownloadSignatureAsync(update, cancellationToken).ConfigureAwait(false);

        Directory.CreateDirectory(_downloadFolder);
        var targetPath = Path.Combine(_downloadFolder, update.InstallerName);
        var partialPath = targetPath + ".part";

        try
        {
            // Hashed while it is written, so the installer is read only once for the SHA-256 and signature checks.
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;

            using (var response = await _http
                       .GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? update.InstallerSize;
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(
                    partialPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

                var buffer = new byte[BufferSize];
                int read;
                progress?.Report(new DownloadProgress(0, total));

                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    received += read;
                    progress?.Report(new DownloadProgress(received, total));
                }
            }

            Verify(update, received, hash.GetHashAndReset(), signature);

            File.Move(partialPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
    }

    public void LaunchInstaller(string installerPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installerPath);

        var logPath = Path.Combine(_downloadFolder, "install.log");

        // /VERYSILENT              no wizard and no progress window
        // /CLOSEAPPLICATIONS       close this app if it is still running when files are replaced
        // /NORESTARTAPPLICATIONS   do not let Restart Manager start it again...
        // /RELAUNCH=1              ...because the installer script starts it itself after installation
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /RELAUNCH=1 /LOG=\"{logPath}\"",
            // Shell execute lets Windows show the UAC prompt if the app was installed for all users.
            UseShellExecute = true,
            WorkingDirectory = _downloadFolder
        });
    }

    public void CleanupDownloads()
    {
        try
        {
            if (Directory.Exists(_downloadFolder))
                Directory.Delete(_downloadFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file may still be locked by a finishing installer; it will be removed next time.
            Debug.WriteLine($"Update cleanup failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _verifier?.Dispose();
    }

    /// <summary>
    /// Downloads the installer's signature when this build requires one; <c>null</c> when signatures are not checked.
    /// </summary>
    private async Task<byte[]?> DownloadSignatureAsync(UpdateInfo update, CancellationToken cancellationToken)
    {
        if (!_requireSignature)
            return null;

        if (_verifier is null)
            throw new InvalidDataException(
                "The update key built into this version is invalid. Download the new version from the release page.");

        if (update.SignatureUrl is null)
            throw new InvalidDataException("The new version is not signed, so it was not installed.");

        using var response = await _http
            .GetAsync(update.SignatureUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength > UpdateSignatureVerifier.MaxSignatureLength)
            throw new InvalidDataException("The signature of the new version is too large.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        // One byte more than allowed tells an oversized signature apart from one of exactly the maximum length.
        var buffer = new byte[UpdateSignatureVerifier.MaxSignatureLength + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);

        if (length == 0)
            throw new InvalidDataException("The signature of the new version is empty.");
        if (length > UpdateSignatureVerifier.MaxSignatureLength)
            throw new InvalidDataException("The signature of the new version is too large.");

        return buffer[..length];
    }

    private void Verify(UpdateInfo update, long length, byte[] sha256, byte[]? signature)
    {
        if (update.InstallerSize > 0 && length != update.InstallerSize)
            throw new InvalidDataException(
                $"Downloaded installer has {length} bytes, expected {update.InstallerSize}.");

        if (update.InstallerSha256 is not null
            && !string.Equals(Convert.ToHexStringLower(sha256), update.InstallerSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Downloaded installer failed the SHA-256 check.");

        if (signature is not null && !_verifier!.VerifySha256(sha256, signature))
            throw new InvalidDataException("Downloaded installer failed the signature check.");
    }

    private static AssetDto? SelectInstaller(IReadOnlyList<AssetDto>? assets)
    {
        if (assets is null)
            return null;

        var installers = assets
            .Where(a => a.Name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        return installers.FirstOrDefault(a => a.Name!.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase))
               ?? (installers.Count == 1 ? installers[0] : null);
    }

    /// <summary>The <c>&lt;installer&gt;.sig</c> asset published next to the installer, if any.</summary>
    private static AssetDto? SelectSignature(IReadOnlyList<AssetDto> assets, string installerName)
    {
        var name = installerName + UpdateSignatureVerifier.SignatureExtension;
        return assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var text = tag.Trim().TrimStart('v', 'V');
        // Ignore any suffix such as "-beta" or "+build".
        var end = text.IndexOfAny(['-', '+', ' ']);
        if (end >= 0)
            text = text[..end];

        if (!Version.TryParse(text, out var parsed))
            return false;

        version = Normalize(parsed);
        return true;
    }

    /// <summary>Compares only Major.Minor.Build so 0.1.12 and 0.1.12.0 are equal.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>GitHub publishes asset digests as <c>sha256:&lt;hex&gt;</c>.</summary>
    private static string? ParseSha256(string? digest)
    {
        const string prefix = "sha256:";
        return digest is not null && digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? digest[prefix.Length..]
            : null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Could not delete {path}: {ex.Message}");
        }
    }

    // ===== GitHub API payload (only the fields we use) =====

    private sealed record ReleaseDto(
        string? TagName,
        string? HtmlUrl,
        bool Draft,
        bool Prerelease,
        IReadOnlyList<AssetDto>? Assets);

    private sealed record AssetDto(
        string? Name,
        string? BrowserDownloadUrl,
        long Size,
        string? Digest);
}
