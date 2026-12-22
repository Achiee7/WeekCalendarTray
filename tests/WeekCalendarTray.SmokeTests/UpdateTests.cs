using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WeekCalendarTray.Core;

internal static class UpdateTests
{
    private const string Asset = "WeekCalendarTray-Setup-win-x64.exe";
    private const string Url = "https://github.com/Achiee7/WeekCalendarTray/releases/download/v1.10.0/" + Asset;

    public static async Task RunAsync(bool checkGitHub, string? installer)
    {
        var path = Path.Combine(Path.GetTempPath(), $"CalendarUpdate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        var output = Path.Combine(path, Asset);
        try
        {
            var bytes = installer == null ? Encoding.UTF8.GetBytes("synthetic release") : await File.ReadAllBytesAsync(installer);
            var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes));
            var metadata = JsonSerializer.Serialize(new
            {
                tag_name = "v1.10.0", draft = false, prerelease = false,
                assets = new[] { new { name = Asset, state = "uploaded", size = bytes.Length, digest, browser_download_url = Url } }
            });

            var handler = new ReleaseHandler(metadata, bytes);
            using var client = new GitHubUpdateClient(new Version(1, 9, 0, 0), handler);
            var package = await client.CheckAsync(default) ?? throw new Exception("Newer update was missed.");
            if (package.Version != new Version(1, 10, 0)) throw new Exception("Incorrect package version.");
            using var current = new GitHubUpdateClient(new Version(1, 10, 0, 0), new ReleaseHandler(metadata, bytes));
            if (await current.CheckAsync(default) is not null) throw new Exception("Offered the installed version.");
            using var newer = new GitHubUpdateClient(new Version(2, 0, 0), new ReleaseHandler(metadata, bytes));
            if (await newer.CheckAsync(default) is not null) throw new Exception("Offered a downgrade.");

            foreach (var invalid in new[]
            {
                metadata.Replace("v1.10.0", "v1.10.0-rc"),
                metadata.Replace("\"draft\":false", "\"draft\":true"),
                metadata.Replace("\"prerelease\":false", "\"prerelease\":true"),
                metadata.Replace("\"digest\"", "\"other\""),
                metadata.Replace("github.com", "example.invalid"),
                metadata.Replace(digest, "bad"),
                metadata.Replace(Asset, "wrong.zip")
            })
            {
                handler.Metadata = invalid;
                await ExpectRejection(() => client.CheckAsync(default));
            }

            await client.DownloadAsync(package, output, default);
            if (!(await File.ReadAllBytesAsync(output)).SequenceEqual(bytes)) throw new Exception("Wrong installer content.");
            if (OperatingSystem.IsWindows() && !(await File.ReadAllTextAsync(output + ":Zone.Identifier")).Contains("ZoneId=3"))
                throw new Exception("Missing Windows internet zone.");
            try
            {
                await client.DownloadAsync(package, output, default);
                throw new Exception("An existing file was overwritten.");
            }
            catch (IOException) { }
            await ExpectRejection(() => client.DownloadAsync(package, output + ".zip", default));
            handler.Payload = new byte[bytes.Length];
            await ExpectRejection(() => client.DownloadAsync(package, output, default));
            handler.Payload = [1];
            await ExpectRejection(() => client.DownloadAsync(package, output, default));
            handler.Stream = () => new MemoryStream([1]);
            await ExpectRejection(() => client.DownloadAsync(package, output, default));
            handler.Stream = () => new MemoryStream(new byte[bytes.Length + 1]);
            await ExpectRejection(() => client.DownloadAsync(package, output, default));
            using var cancel = new CancellationTokenSource();
            handler.Stream = () => new CancellingStream(bytes, cancel);
            try
            {
                await client.DownloadAsync(package, output, cancel.Token);
                throw new Exception("Cancelled download replaced the installer.");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }

            handler.Redirect = "https://example.invalid/release";
            await ExpectRejection(() => client.DownloadAsync(package, output, default));
            if (!(await File.ReadAllBytesAsync(output)).SequenceEqual(bytes) || Directory.GetFiles(path).Length != 1)
                throw new Exception("Failed update damaged a file or leaked a partial download.");

            if (checkGitHub)
            {
                using var live = new GitHubUpdateClient(new Version(1, 5, 0));
                var latest = await live.CheckAsync(default);
                if (latest is null) Console.WriteLine("GitHub responded. No newer stable release.");
                else
                {
                    await live.DownloadAsync(latest, Path.Combine(path, "newer.exe"), default);
                    Console.WriteLine($"Verified GitHub installer {latest.Version} ({latest.Size} bytes).");
                }
            }
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    private static async Task ExpectRejection(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid update was accepted.");
    }

    private sealed class CancellingStream(byte[] data, CancellationTokenSource cancel) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            var result = base.ReadAsync(buffer[..1], token);
            cancel.Cancel();
            return result;
        }
    }

    private sealed class ReleaseHandler(string metadata, byte[] payload) : HttpMessageHandler
    {
        public string Metadata { get; set; } = metadata;
        public byte[] Payload { get; set; } = payload;
        public Func<Stream>? Stream { get; set; }
        public string Redirect { get; set; } = "https://release-assets.githubusercontent.com/package";

        private HttpContent PackageContent()
        {
            if (Stream is null) return new ByteArrayContent(Payload);
            var content = new StreamContent(Stream());
            content.Headers.ContentLength = null;
            return content;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (request.Headers.UserAgent.Count == 0) throw new Exception("Missing User-Agent.");
            return Task.FromResult(request.RequestUri!.AbsoluteUri switch
            {
                "https://api.github.com/repos/Achiee7/WeekCalendarTray/releases/latest" =>
                    new HttpResponseMessage { Content = new StringContent(Metadata) },
                Url => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(Redirect) } },
                "https://release-assets.githubusercontent.com/package" =>
                    new HttpResponseMessage { Content = PackageContent() },
                _ => throw new Exception("Untrusted update URL was requested.")
            });
        }
    }
}
