using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

using LE.SaveEditor.Services.Updates;

namespace LE.SaveEditor.Tests.Updates;

public sealed class GitHubUpdateServiceTests : IDisposable
{
    private const string LatestPage = "https://github.com/IgorBabayan/le-save-editor/releases/latest";
    private const string LatestRelease = "https://api.github.com/repos/IgorBabayan/le-save-editor/releases/tags/v0.1.50";
    private const string InstallerName = "LE.SaveEditor-Setup-0.1.50.exe";
    private const string InstallerUrl = "https://github.test/download/" + InstallerName;
    private const string SignatureUrl = InstallerUrl + ".sig";

    private static readonly Version CurrentVersion = new(0, 1, 40);

    private readonly string _downloadFolder =
        Path.Combine(Path.GetTempPath(), "LE.SaveEditor.Tests", "Updates", Guid.NewGuid().ToString("N"));

    private readonly ECDsa _signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _installer = RandomNumberGenerator.GetBytes(200_000);
    private readonly FakeHandler _handler = new();

    public void Dispose()
    {
        _signingKey.Dispose();
        if (Directory.Exists(_downloadFolder))
            Directory.Delete(_downloadFolder, recursive: true);
    }

    [Fact]
    public async Task CheckForUpdateAsync_returns_the_signature_asset_of_the_installer()
    {
        _handler.Json(LatestRelease, Release(signed: true));
        using var service = CreateService(signed: true);

        var update = await service.CheckForUpdateAsync();

        Assert.NotNull(update);
        Assert.Equal(new Version(0, 1, 50), update.Version);
        Assert.Equal(InstallerName, update.InstallerName);
        Assert.Equal(new Uri(SignatureUrl), update.SignatureUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_leaves_the_signature_empty_for_an_unsigned_release()
    {
        _handler.Json(LatestRelease, Release(signed: false));
        using var service = CreateService(signed: true);

        var update = await service.CheckForUpdateAsync();

        Assert.NotNull(update);
        Assert.Null(update.SignatureUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_ignores_signatures_of_other_packages()
    {
        _handler.Json(LatestRelease, Release(signed: false, extraAssets: ["LE.SaveEditor-0.1.50-linux-x64.tar.gz.sig"]));
        using var service = CreateService(signed: true);

        var update = await service.CheckForUpdateAsync();

        Assert.NotNull(update);
        Assert.Null(update.SignatureUrl);
    }

    [Fact]
    public async Task DownloadAsync_installs_a_correctly_signed_installer()
    {
        ServeInstaller(_installer, Sign(_installer));
        using var service = CreateService(signed: true);
        var reports = new List<DownloadProgress>();

        var path = await service.DownloadAsync(Update(), new SyncProgress(reports.Add));

        Assert.Equal(_installer, await File.ReadAllBytesAsync(path));
        Assert.Equal(_installer.Length, reports[^1].BytesReceived);
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task DownloadAsync_rejects_a_tampered_installer()
    {
        var tampered = _installer.ToArray();
        tampered[^1] ^= 1;
        ServeInstaller(tampered, Sign(_installer));
        using var service = CreateService(signed: true);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(sha256: null), progress: null));

        Assert.Contains("signature", error.Message);
        Assert.False(File.Exists(Path.Combine(_downloadFolder, InstallerName)));
        Assert.False(File.Exists(Path.Combine(_downloadFolder, InstallerName + ".part")));
    }

    [Fact]
    public async Task DownloadAsync_rejects_a_signature_made_with_another_key()
    {
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServeInstaller(_installer, otherKey.SignData(_installer, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        using var service = CreateService(signed: true);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(Update(), progress: null));
    }

    [Fact]
    public async Task DownloadAsync_rejects_an_unsigned_release_before_downloading_the_installer()
    {
        ServeInstaller(_installer, signature: null);
        using var service = CreateService(signed: true);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(signatureUrl: null), progress: null));

        Assert.Contains("not signed", error.Message);
        Assert.DoesNotContain(new Uri(InstallerUrl), _handler.Requests);
    }

    [Fact]
    public async Task DownloadAsync_rejects_an_oversized_signature_before_downloading_the_installer()
    {
        ServeInstaller(_installer, new byte[UpdateSignatureVerifier.MaxSignatureLength + 1]);
        using var service = CreateService(signed: true);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(Update(), progress: null));

        Assert.Contains("too large", error.Message);
        Assert.DoesNotContain(new Uri(InstallerUrl), _handler.Requests);
    }

    [Fact]
    public async Task DownloadAsync_rejects_an_empty_signature()
    {
        ServeInstaller(_installer, []);
        using var service = CreateService(signed: true);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(Update(), progress: null));
    }

    [Fact]
    public async Task DownloadAsync_fails_when_the_signature_cannot_be_downloaded()
    {
        ServeInstaller(_installer, signature: null);
        using var service = CreateService(signed: true);

        await Assert.ThrowsAsync<HttpRequestException>(() => service.DownloadAsync(Update(), progress: null));
        Assert.DoesNotContain(new Uri(InstallerUrl), _handler.Requests);
    }

    [Fact]
    public async Task DownloadAsync_still_checks_the_sha256()
    {
        ServeInstaller(_installer, Sign(_installer));
        using var service = CreateService(signed: true);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(sha256: new string('0', 64)), progress: null));

        Assert.Contains("SHA-256", error.Message);
    }

    [Fact]
    public async Task DownloadAsync_still_checks_the_size()
    {
        ServeInstaller(_installer, Sign(_installer));
        using var service = CreateService(signed: true);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(size: _installer.Length + 1), progress: null));

        Assert.Contains("bytes", error.Message);
    }

    [Fact]
    public async Task DownloadAsync_without_a_key_skips_the_signature()
    {
        ServeInstaller(_installer, signature: null);
        using var service = CreateService(signed: false);

        var path = await service.DownloadAsync(Update(signatureUrl: null), progress: null);

        Assert.Equal(_installer, await File.ReadAllBytesAsync(path));
        Assert.DoesNotContain(new Uri(SignatureUrl), _handler.Requests);
    }

    [Fact]
    public void Default_constructor_reads_the_key_of_this_build()
    {
        // Test builds carry no key: the service must still be created (signature checks are skipped then).
        using var service = new GitHubUpdateService();

        Assert.NotNull(service.CurrentVersion);
    }

    // ===== helpers =====

    private GitHubUpdateService CreateService(bool signed) =>
        new(
            _handler,
            CurrentVersion,
            isInstalled: true,
            _downloadFolder,
            signed ? UpdateSignatureVerifier.Create(_signingKey.ExportSubjectPublicKeyInfoPem()) : null);

    private byte[] Sign(byte[] data) =>
        _signingKey.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    private void ServeInstaller(byte[] installer, byte[]? signature)
    {
        _handler.Bytes(InstallerUrl, installer);
        if (signature is not null)
            _handler.Bytes(SignatureUrl, signature);
    }

    private UpdateInfo Update(string? sha256 = "", long? size = null, string? signatureUrl = SignatureUrl) =>
        new(
            new Version(0, 1, 50),
            InstallerName,
            new Uri(InstallerUrl),
            size ?? _installer.Length,
            sha256 == "" ? Convert.ToHexStringLower(SHA256.HashData(_installer)) : sha256,
            ReleasePageUrl: null,
            signatureUrl is null ? null : new Uri(signatureUrl));

    private static string Release(bool signed, string[]? extraAssets = null)
    {
        var assets = new List<object>
        {
            Asset(InstallerName),
            Asset("LE.SaveEditor-0.1.50-linux-x64.tar.gz")
        };
        if (signed)
            assets.Add(Asset(InstallerName + ".sig"));
        foreach (var name in extraAssets ?? [])
            assets.Add(Asset(name));

        return JsonSerializer.Serialize(new
        {
            tag_name = "v0.1.50",
            html_url = "https://github.test/releases/v0.1.50",
            draft = false,
            prerelease = false,
            assets
        });

        static object Asset(string name) => new
        {
            name,
            browser_download_url = "https://github.test/download/" + name,
            size = 1,
            digest = (string?)null
        };
    }

    /// <summary>Reports synchronously (<see cref="Progress{T}"/> would post to the thread pool).</summary>
    private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    /// <summary>Serves fixed responses by URL; anything else is 404.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<Uri, Func<HttpContent>> _responses = [];

        public List<Uri> Requests { get; } = [];

        public void Json(string url, string json) =>
            _responses[new Uri(url)] = () => new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        public void Bytes(string url, byte[] bytes) => _responses[new Uri(url)] = () => new ByteArrayContent(bytes);

        /// <summary>github.com/&lt;repo&gt;/releases/latest: redirects to the tag of the latest release.</summary>
        public string? LatestTag { get; set; } = "v0.1.50";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
                Requests.Add(request.RequestUri!);

            if (request.RequestUri!.AbsoluteUri == LatestPage && LatestTag is not null)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri($"https://github.com/IgorBabayan/le-save-editor/releases/tag/{LatestTag}") }
                });
            }

            var response = _responses.TryGetValue(request.RequestUri!, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = content() }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}
