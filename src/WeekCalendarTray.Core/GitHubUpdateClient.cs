using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace WeekCalendarTray.Core;

public sealed class GitHubUpdateClient : IDisposable
{
    private const string Repository = "Achiee7/WeekCalendarTray";
    private const string AssetName = "WeekCalendarTray-Setup-win-x64.exe";
    private const long MaxPackageSize = 256 * 1024 * 1024;
    private readonly HttpClient _http;
    public Version InstalledVersion { get; }

    public GitHubUpdateClient(Version installed, HttpMessageHandler? handler = null)
    {
        InstalledVersion = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 1024 * 1024
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"WeekCalendarTray/{InstalledVersion}");
    }

    public async Task<Package?> CheckAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        try { return ReadRelease(json.RootElement); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Malformed GitHub release metadata.", ex);
        }
    }

    private Package? ReadRelease(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || tag is not ['v', ..] || !Version.TryParse(tag[1..], out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Invalid stable release.");

        if (version <= InstalledVersion) return null;

        var url = $"https://github.com/{Repository}/releases/download/{tag}/{AssetName}";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName
                || asset.GetProperty("state").GetString() != "uploaded"
                || asset.GetProperty("browser_download_url").GetString() != url)
                continue;

            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.GetProperty("digest").GetString();
            if (size is > 0 and <= MaxPackageSize && digest is { Length: 71 }
                && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                && digest.AsSpan(7).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
                return new Package(version, new Uri(url), size, Convert.FromHexString(digest[7..]));
        }

        throw new InvalidDataException("No verifiable Windows package.");
    }

    public sealed class Package
    {
        internal Package(Version version, Uri url, long size, byte[] hash) =>
            (Version, Url, Size, Hash) = (version, url, size, hash);

        public Version Version { get; }
        public long Size { get; }
        internal Uri Url { get; }
        internal byte[] Hash { get; }
    }

    public async Task DownloadAsync(Package package, string destination, CancellationToken cancellationToken)
    {
        destination = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(destination), ".exe", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(destination).Contains(':'))
            throw new InvalidDataException("Choose a Windows installer file.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        // Stage beside the destination so even a failed download to another drive
        // leaves existing files untouched. Only publish the fully verified file.
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.part");
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (OperatingSystem.IsWindows())
                {
                    // Keep Windows' normal protection for files obtained from the internet.
                    await File.WriteAllTextAsync(temp + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token)
                        .ConfigureAwait(false);
                }

                using var response = await OpenPackageAsync(package.Url, token).ConfigureAwait(false);
                if (response.Content.Headers.ContentLength is long length && length != package.Size)
                    throw new InvalidDataException("Unexpected package length.");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                var buffer = new byte[65536];
                long total = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                {
                    total += count;
                    if (total > package.Size) throw new InvalidDataException("Oversized package.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                }
                if (total != package.Size || !hash.GetHashAndReset().SequenceEqual(package.Hash))
                    throw new InvalidDataException("Package verification failed.");
            }

            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: false);
        }
        catch
        {
            // A locked staging file must not obscure the original error or cancellation.
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private async Task<HttpResponseMessage> OpenPackageAsync(Uri url, CancellationToken token)
    {
        for (var hop = 0; hop <= 3; hop++)
        {
            var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                {
                    response.EnsureSuccessStatusCode();
                    throw new InvalidDataException("Expected a complete installer.");
                }
                if (response.Headers.Location is not { IsAbsoluteUri: true } next
                    || next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0
                    || next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected package redirect.");
                url = next;
            }
        }

        throw new InvalidDataException("Too many redirects.");
    }

    public void Dispose() => _http.Dispose();
}
