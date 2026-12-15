using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using JellBell.HubCore;

internal static class OfficialReleaseChecks
{
    private const string Name = "JellBell-Engine-0.3.0-win-x64.zip";
    private const string Repo = "https://github.com/taithedev/JellBellEngine/releases/download/";
    private const string Known = "https://release-assets.githubusercontent.com/fixture?signature=example";

    public static async Task Run(string temp, bool live)
    {
        var root = Path.Combine(temp, "Installed Releases");
        byte[] good = Zip();
        string digest = Hash(good);
        string catalog = JsonSerializer.Serialize(new[]
        {
            Release("v0.3.0", false, false, [
                Asset("v0.3.0", Name, good.Length, "sha256:" + digest),
                Asset("v0.3.0", "SHA256SUMS.txt", 111)]),
            Release("v0.2.0", false, false, [
                Asset("v0.2.0", "JellBell-Engine-0.2.0-win-x64.zip", good.Length),
                Asset("v0.2.0", "SHA256SUMS.txt", 111)]),
            Release("v0.4.0", true, false, [Asset("v0.4.0", "JellBell-Engine-0.4.0-win-x64.zip", good.Length, "sha256:" + digest)]),
            Release("v0.5.0", false, true, [Asset("v0.5.0", "JellBell-Engine-0.5.0-win-x64.zip", good.Length, "sha256:" + digest)]),
            Release("v0.6.0", false, false, [Asset("v0.6.0", "JellBell-Engine-0.6.0-win-x64.zip", good.Length, "sha256:bogus")]),
            Release("v0.7.0", false, false, [Asset("v0.7.0", "JellBell-Engine-0.7.0-win-x64.zip", good.Length)]),
            Release("v0.8.0", false, false, [Asset("v0.8.0", "JellBell-Engine-0.8.0-win-x64.zip", good.Length, "sha256:" + digest, via: "https://untrusted.invalid/p")]),
            Release("v0.9.0", false, false, [Asset("v0.9.0", "JellBell-Engine-0.9.0-win-x64.zip", OfficialEditorReleases.MaxDownload + 1, "sha256:" + digest)])
        });
        int checksums = 0;
        using var fixture = new OfficialEditorReleases(new Handler(req =>
        {
            Check(req.Headers.Authorization is null && req.Headers.UserAgent.Any(), "no credentials and GitHub user agent");
            var uri = req.RequestUri!;
            if (uri.Host == "api.github.com") return Text(catalog);
            if (uri.Host == "github.com")
            {
                if (uri.AbsolutePath.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                {
                    checksums++;
                    // PowerShell adds CRLF; accept an optional BOM and exact filename.
                    return Text("\ufeff" + digest + "  JellBell-Engine-0.2.0-win-x64.zip\r\n");
                }
                return Redirect(Known);
            }
            Check(uri.AbsoluteUri == Known, "exact known redirect is used");
            return Binary(good);
        }));
        var rows = await fixture.List();
        Check(rows.Select(x => x.Version).SequenceEqual(new[] { "0.3.0", "0.2.0" }), "only authentic stable exact named releases are shown");
        var result = await fixture.Install(rows[0], root);
        Check(!result.AlreadyPresent && File.Exists(result.Executable) && checksums == 0, "prefer GitHub digest and install editor");
        Check(!File.Exists(Path.Combine(Path.GetDirectoryName(result.Executable)!, "JellBell.Hub.exe")), "packaged Hub is not extracted or launched");
        Check((await fixture.Install(rows[0], root)).AlreadyPresent, "existing install verified and reused");
        var state = EditorVersions.Register(new([], null, null, null), result.Version, result.Executable);
        Check(state.Editors?.Single().Version == "0.3.0", "official installer compatible with version manager");
        byte[] legacy = Zip(manifest: null);
        using (var fallback = new OfficialEditorReleases(new Handler(req => req.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal)
            ? Text("\ufeff" + Hash(legacy) + "  JellBell-Engine-0.2.0-win-x64.zip\r\n") : Binary(legacy))))
            Check(File.Exists((await fallback.Install(rows[1] with { SizeBytes = legacy.Length }, root)).Executable), "checksum fallback and legacy release with no manifest");

        File.WriteAllText(result.Executable, "keep me");
        await Expect<IOException>(() => fixture.Install(rows[0], root));
        Check(File.ReadAllText(result.Executable) == "keep me", "existing installation never overwritten");
        Check(!Directory.EnumerateDirectories(root, ".editor-stage-*").Any(), "stage cleaned after conflicts");

        foreach (var archive in new[]
        {
            Zip(("../outside.txt", 0)),
            Zip(("editor/../outside.txt", 0)),
            Zip(("editor\\JellBell.Editor.pdb", 0)),
            Zip(("editor/evil.ps1", 0)),
            Zip(("editor/JellBell.Editor.pdb", unchecked((int)0xA1FF0000u))),
            Zip(("editor/jellbell.editor.dll", 0)),
            Zip(("editor/JellBell.Editor2.exe", 0)),
            Zip(("editor/JellBell.Editor.dll:ads", 0)),
            Zip(manifest: "0.0.1"),
            Zip(missing: "JellBell.Editor.dll")
        })
        {
            string bad = Path.Combine(temp, "rejected");
            using var blocked = new OfficialEditorReleases(new Handler(_ => Binary(archive)));
            await Expect<InvalidDataException>(() => blocked.Install(new("0.3.0", archive.Length, Hash(archive), false), bad));
            Check(!Directory.EnumerateFileSystemEntries(bad).Any(), "invalid ZIP leaves no output or stage");
        }

        using (var blocked = new OfficialEditorReleases(new Handler(_ => Redirect("https://release-assets.githubusercontent.com.untrusted.invalid/download"))))
            await Expect<InvalidDataException>(() => blocked.Install(rows[0], root));
        using (var blocked = new OfficialEditorReleases(new Handler(_ => Redirect("http://release-assets.githubusercontent.com/download"))))
            await Expect<InvalidDataException>(() => blocked.Install(rows[0], root));
        using (var blocked = new OfficialEditorReleases(new Handler(_ => Binary(good))))
        {
            await Expect<InvalidDataException>(() => blocked.Install(rows[0] with { Sha256 = new string('0', 64) }, root));
            await Expect<InvalidDataException>(() => blocked.Install(rows[0] with { SizeBytes = good.Length - 1 }, root));
            await Expect<InvalidDataException>(() => blocked.Install(rows[0] with { SizeBytes = good.Length + 1 }, root));
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            await Expect<OperationCanceledException>(() => blocked.Install(rows[0], root, cancellation: cancel.Token));
        }
        Check(!Directory.EnumerateDirectories(root, ".editor-stage-*").Any(), "stage cleaned on integrity failure or cancellation");
        Console.WriteLine("Passed official editor catalog and verified installer fixtures.");

        if (live)
        {
            using var source = new OfficialEditorReleases();
            var real = await source.List();
            Check(real.Count > 0, "public release catalog returned at least one authentic Windows release");
            foreach (var release in real.Take(3))
            {
                var installed = await source.Install(release, Path.Combine(temp, "LiveRelease"));
                Check(File.Exists(installed.Executable), "verified actual public release installed");
                Console.WriteLine($"Live GitHub verified and extracted v{release.Version} ({release.SizeBytes} bytes); not executed.");
            }
        }
    }

    private static object Release(string tag, bool draft, bool pre, object[] files)
        => new { tag_name = tag, draft, prerelease = pre, assets = files };
    private static object Asset(string tag, string file, long bytes, string? digest = null, string? via = null)
        => new { name = file, size = bytes, state = "uploaded", digest, browser_download_url = via ?? Repo + tag + "/" + file };
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static HttpResponseMessage Text(string contents) => new(HttpStatusCode.OK) { Content = new StringContent(contents) };
    private static HttpResponseMessage Binary(byte[] contents) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(contents) };
    private static HttpResponseMessage Redirect(string url)
    {
        var reply = new HttpResponseMessage(HttpStatusCode.Found);
        reply.Headers.Location = new Uri(url);
        return reply;
    }

    private static byte[] Zip((string Name, int Attrs)? extra = null, string? manifest = "0.3.0", string? missing = null)
    {
        using var data = new MemoryStream();
        using (var archive = new ZipArchive(data, ZipArchiveMode.Create, true))
        {
            foreach (var file in new[] { "JellBell.Editor.exe", "JellBell.Editor.dll",
                "JellBell.Editor.deps.json", "JellBell.Editor.runtimeconfig.json" })
                if (file != missing) Write("editor/" + file, "fixture payload");
            if (manifest is not null) Write("editor/editor-version.txt", manifest);
            Write("JellBell.Hub.exe", "fixture Hub never extracted");
            if (extra is { } e) Write(e.Name, "fixture entry", e.Attrs);

            void Write(string path, string value, int attrs = 0)
            {
                var entry = archive.CreateEntry(path);
                entry.ExternalAttributes = attrs;
                using var text = new StreamWriter(entry.Open());
                text.Write(value);
            }
        }
        return data.ToArray();
    }

    private static async Task Expect<T>(Func<Task> act) where T : Exception
    {
        try { await act(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception("Official editor checks: " + reason);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var response = send(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
