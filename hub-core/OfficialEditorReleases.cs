using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace JellBell.HubCore;

public sealed record OfficialEditorRelease(string Version, long SizeBytes, string? Sha256, bool HasChecksums)
{
    public string Name => $"JellBell-Engine-{Version}-win-x64.zip";
    public string Label => $"v{Version} · {SizeBytes / 1048576d:F2} MiB";
}
public sealed record OfficialEditorInstallation(string Version, string Executable, bool AlreadyPresent);

public sealed class OfficialEditorReleases : IDisposable
{
    public const long MaxDownload = 64L * 1024 * 1024;
    private const string Repository = "taithedev/JellBellEngine";
    private static readonly Uri Catalog = new($"https://api.github.com/repos/{Repository}/releases?per_page=50");
    private const string ChecksumFile = "SHA256SUMS.txt";
    private const long MaxUnpacked = 96L * 1024 * 1024;
    private const long MaxEntry = 32L * 1024 * 1024;
    private static readonly HashSet<string> Required = new(StringComparer.Ordinal)
    { "JellBell.Editor.exe", "JellBell.Editor.dll", "JellBell.Editor.deps.json", "JellBell.Editor.runtimeconfig.json" };
    private static readonly HashSet<string> EditorFiles = new(Required, StringComparer.Ordinal)
    { "JellBell.Editor.pdb", "editor-version.txt", "jellbell_physics.dll", "MoonSharp.Interpreter.dll", "MoonSharp-NOTICE.txt" };
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    { "README.md", "RELEASE-NOTES.md", "JellBell.Hub.exe", "JellBell.Hub.dll", "JellBell.Hub.deps.json",
      "JellBell.Hub.runtimeconfig.json", "JellBell.Hub.pdb", "JellBell.Hub.Core.dll", "JellBell.Hub.Core.pdb" };
    private readonly HttpClient _http;

    public OfficialEditorReleases(HttpMessageHandler? transport = null)
    {
        _http = new HttpClient(transport ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
        { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("JellBellEngine-Hub/1.0");
    }

    public async Task<IReadOnlyList<OfficialEditorRelease>> List(CancellationToken cancellation = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        using var request = new HttpRequestMessage(HttpMethod.Get, Catalog);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var reply = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        EnsureSuccess(reply);
        VerifyResponseUri(reply, Catalog);
        using var data = new MemoryStream();
        await CopyBounded(reply.Content, data, 2 * 1024 * 1024, null, deadline.Token).ConfigureAwait(false);
        data.Position = 0;
        using var document = await JsonDocument.ParseAsync(data, cancellationToken: deadline.Token).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("GitHub returned an invalid releases catalog.");
        var result = new List<OfficialEditorRelease>();
        foreach (var release in document.RootElement.EnumerateArray())
        {
            string? tag = ReadText(release, "tag_name");
            if (tag is null || !tag.StartsWith('v') || !EditorVersions.IsVersion(tag[1..])
                || !IsFalse(release, "draft") || !IsFalse(release, "prerelease")
                || !release.TryGetProperty("assets", out var items) || items.ValueKind != JsonValueKind.Array)
                continue;
            var version = tag[1..];
            var name = $"JellBell-Engine-{version}-win-x64.zip";
            var archive = FindAsset(items, version, name, MaxDownload);
            if (archive is not { } zip) continue;
            string? digest = ReadText(zip, "digest");
            if (digest is not null && (!digest.StartsWith("sha256:", StringComparison.Ordinal)
                || !IsSha(digest[7..]))) continue;
            bool sums = FindAsset(items, version, ChecksumFile, 64 * 1024) is not null;
            if (digest is null && !sums) continue;
            result.Add(new(version, zip.GetProperty("size").GetInt64(), digest?[7..], sums));
        }
        return result.OrderByDescending(x => Version.Parse(x.Version)).DistinctBy(x => x.Version).ToArray();
    }

    public async Task<OfficialEditorInstallation> Install(OfficialEditorRelease release, string parent,
        IProgress<long>? progress = null, CancellationToken cancellation = default)
    {
        if (!EditorVersions.IsVersion(release.Version) || release.SizeBytes is <= 0 or > MaxDownload
            || (release.Sha256 is not null && !IsSha(release.Sha256))
            || (release.Sha256 is null && !release.HasChecksums))
            throw new ArgumentException("The release has no valid verification metadata.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = deadline.Token;
        var root = Path.GetFullPath(parent);
        Directory.CreateDirectory(root);
        Paths.RequireRegularDirectory(root);
        string destination = Path.Combine(root, "v" + release.Version);
        string temporary = Path.Combine(root, ".editor-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            Paths.RequireRegularDirectory(temporary);
            var checksum = release.Sha256 ?? await FetchChecksum(release, ct).ConfigureAwait(false);
            string zipPath = Path.Combine(temporary, "download.zip");
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var response = await Download(AssetUri(release.Version, release.Name), ct).ConfigureAwait(false))
            await using (var zipFile = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                long read = await CopyBounded(response.Content, zipFile, release.SizeBytes, (buffer, length, total) =>
                {
                    digest.AppendData(buffer, 0, length);
                    progress?.Report(total);
                }, ct).ConfigureAwait(false);
                if (read != release.SizeBytes) throw new InvalidDataException("The editor ZIP size does not match GitHub's catalog.");
                await zipFile.FlushAsync(ct).ConfigureAwait(false);
            }
            if (!CryptographicOperations.FixedTimeEquals(digest.GetHashAndReset(), Convert.FromHexString(checksum)))
                throw new InvalidDataException("Editor ZIP SHA-256 mismatch. Nothing was installed.");

            string stagedEditor = Path.Combine(temporary, "editor");
            Directory.CreateDirectory(stagedEditor);
            await ExtractEditor(zipPath, stagedEditor, release.Version, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Paths.RequireRegularDirectory(root);
            if (File.Exists(destination) && !Directory.Exists(destination))
                throw new IOException("A file already occupies this editor version's destination.");
            try { Directory.Move(stagedEditor, destination); }
            catch (IOException) when (Directory.Exists(destination))
            {
                await CompareExisting(stagedEditor, destination, ct).ConfigureAwait(false);
                return new(release.Version, Path.Combine(destination, Projects.EditorName), true);
            }
            return new(release.Version, Path.Combine(destination, Projects.EditorName), false);
        }
        finally { Paths.DeleteOwnedTree(temporary); }
    }

    private static async Task ExtractEditor(string archivePath, string editor, string version, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count is < 4 or > 40) throw new InvalidDataException("The release ZIP contains an unexpected number of entries.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var included = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string name = entry.FullName;
            int attrs = entry.ExternalAttributes;
            int unixType = (attrs >> 16) & 0xF000;
            if (!seen.Add(name) || (attrs & (int)FileAttributes.ReparsePoint) != 0
                || unixType is not (0 or 0x8000 or 0x4000))
                throw new InvalidDataException("The release ZIP includes a link, special or duplicate entry.");
            if (name == "editor/" && entry.Length == 0 && unixType != 0x8000) continue;
            if (unixType == 0x4000 || (attrs & (int)FileAttributes.Directory) != 0
                || entry.Length is < 0 or > MaxEntry || (total += entry.Length) > MaxUnpacked)
                throw new InvalidDataException("The release ZIP has an invalid file size or type.");
            if (Ignored.Contains(name)) continue; // never extract the packaged Hub
            if (!name.StartsWith("editor/", StringComparison.Ordinal) || !EditorFiles.Contains(name[7..]))
                throw new InvalidDataException("The release ZIP has an unexpected file path.");
            string localName = name[7..];
            included.Add(localName);
            await using var source = entry.Open();
            await using var target = new FileStream(Path.Combine(editor, localName), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            if (await CopyBounded(source, target, entry.Length, null, ct).ConfigureAwait(false) != entry.Length)
                throw new InvalidDataException("The editor ZIP has a truncated file.");
        }
        if (!Required.IsSubsetOf(included)) throw new InvalidDataException("The release ZIP is missing required editor binaries.");
        if (Version.Parse(version)>=new Version(0,4,0) &&
            new[]{"jellbell_physics.dll","MoonSharp.Interpreter.dll","MoonSharp-NOTICE.txt"}.Any(name=>
                !included.Contains(name)||new FileInfo(Path.Combine(editor,name)).Length==0))
            throw new InvalidDataException("The release is missing its native physics or Lua runtime files.");
        foreach (string file in Required)
            if (new FileInfo(Path.Combine(editor, file)).Length == 0) throw new InvalidDataException("A required editor file is empty.");
        string manifest = Path.Combine(editor, "editor-version.txt");
        if (File.Exists(manifest) && (new FileInfo(manifest).Length > 64
            || (await File.ReadAllTextAsync(manifest, ct).ConfigureAwait(false)).Trim() != version))
            throw new InvalidDataException("The bundled editor version does not match the release tag.");
    }

    private static async Task CompareExisting(string staged, string installed, CancellationToken ct)
    {
        Paths.RequireRegularDirectory(installed);
        var names = Directory.EnumerateFiles(staged).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFileSystemEntries(installed))
        {
            if (!names.Remove(Path.GetFileName(path))) throw DifferentInstall();
            Paths.RequireRegularFile(path);
            using var expected = File.OpenRead(Path.Combine(staged, Path.GetFileName(path)));
            if (new FileInfo(path).Length != expected.Length) throw DifferentInstall();
            using var actual = File.OpenRead(path);
            byte[] expectedHash = await SHA256.HashDataAsync(expected, ct).ConfigureAwait(false);
            byte[] actualHash = await SHA256.HashDataAsync(actual, ct).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash)) throw DifferentInstall();
        }
        if (names.Count != 0) throw DifferentInstall();
    }

    private static IOException DifferentInstall() => new("A different or incomplete editor already occupies this version's install folder. No files were overwritten.");

    private async Task<string> FetchChecksum(OfficialEditorRelease release, CancellationToken ct)
    {
        using var reply = await Download(AssetUri(release.Version, ChecksumFile), ct).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        await CopyBounded(reply.Content, bytes, 64 * 1024, null, ct).ConfigureAwait(false);
        string text = new UTF8Encoding(false, true).GetString(bytes.ToArray()).TrimStart('\uFEFF');
        var candidates = text.Split('\n').Select(x => x.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(x => x.Length == 2 && (x[1] == release.Name || x[1] == "*" + release.Name)).ToArray();
        if (candidates.Length != 1 || !IsSha(candidates[0][0]))
            throw new InvalidDataException("The release checksum file does not uniquely verify this Windows ZIP.");
        return candidates[0][0];
    }

    private async Task<HttpResponseMessage> Download(Uri initial, CancellationToken ct)
    {
        Uri url = initial;
        for (int redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            var reply = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            try
            {
                VerifyResponseUri(reply, url);
                if (reply.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    if (redirects >= 3 || reply.Headers.Location is not { } location) throw new InvalidDataException("Too many or invalid GitHub release redirects.");
                    var next = new Uri(url, location);
                    if (next.Scheme != "https" || next.Port != 443 || next.UserInfo.Length != 0 || next.Fragment.Length != 0
                        || next.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                        throw new InvalidDataException("GitHub returned a redirect to an untrusted download host.");
                    url = next;
                }
                else
                {
                    EnsureSuccess(reply);
                    return reply;
                }
            }
            catch { reply.Dispose(); throw; }
            reply.Dispose();
        }
    }

    private static async Task<long> CopyBounded(HttpContent content, Stream output, long limit,
        Action<byte[], int, long>? read, CancellationToken ct)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("The editor download exceeds its size limit.");
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await CopyBounded(stream, output, limit, read, ct).ConfigureAwait(false);
    }

    private static async Task<long> CopyBounded(Stream source, Stream output, long limit,
        Action<byte[], int, long>? read, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long total = 0;
            while (true)
            {
                int length = await source.ReadAsync(buffer.AsMemory(0, 65536), ct).ConfigureAwait(false);
                if (length == 0) return total;
                total += length;
                if (total > limit) throw new InvalidDataException("The editor download or ZIP entry exceeds its size limit.");
                await output.WriteAsync(buffer.AsMemory(0, length), ct).ConfigureAwait(false);
                read?.Invoke(buffer, length, total);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static Uri AssetUri(string version, string file) => new($"https://github.com/{Repository}/releases/download/v{version}/{file}");
    private static JsonElement? FindAsset(JsonElement items, string version, string file, long max)
    {
        var named = items.EnumerateArray().Where(x => ReadText(x, "name") == file).ToArray();
        if (named.Length != 1) return null;
        var item = named[0];
        return ReadText(item, "state") == "uploaded" && ReadText(item, "browser_download_url") == AssetUri(version, file).AbsoluteUri
            && item.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out long bytes)
            && bytes > 0 && bytes <= max ? item : null;
    }

    private static bool IsSha(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);
    private static string? ReadText(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool IsFalse(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.False;
    private static void VerifyResponseUri(HttpResponseMessage reply, Uri expected)
    {
        if (reply.RequestMessage?.RequestUri is { } actual && Uri.Compare(actual, expected,
            UriComponents.AbsoluteUri, UriFormat.UriEscaped, StringComparison.Ordinal) != 0)
            throw new InvalidDataException("Unexpected release response URL.");
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("GitHub limited release requests. Wait a minute and try again.");
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"GitHub release request failed (HTTP {(int)response.StatusCode}). Please try again.");
    }

    public void Dispose() => _http.Dispose();
}
