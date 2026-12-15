using System.Buffers;
using System.Net;
using System.Text.Json;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("JellBell.Hub.Tests")]

namespace JellBell.HubCore;

public sealed record StoreAsset(string Id, string Slug, string Title, string Description,
    string Category, string Version, string Sha256, long SizeBytes, string DownloadUrl, string UpdatedAt);
public sealed record StoreCatalog(List<StoreAsset> Assets);

public sealed class StoreClient : IDisposable
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Uri _origin;
    private readonly string? _storageHost;
    private const int MaxCatalog = 2 * 1024 * 1024;

    public StoreClient(string storeOrigin, string? downloadHost) : this(storeOrigin, downloadHost, null) { }

    internal StoreClient(string storeOrigin, string? downloadHost, HttpMessageHandler? transport)
    {
        _origin = ValidateOrigin(storeOrigin);
        if (!string.IsNullOrWhiteSpace(downloadHost))
        {
            _storageHost = downloadHost.Trim().TrimEnd('.');
            if (Uri.CheckHostName(_storageHost) != UriHostNameType.Dns ||
                _storageHost.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Enter an exact HTTPS storage hostname only, with no URL, port, wildcard or credentials.");
        }
        _http = new HttpClient(transport ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(35) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("JellBellEngine-Hub/1.0");
    }

    public static Uri ValidateOrigin(string input)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("Enter the store origin only, using HTTPS (HTTP is allowed for a local loopback development store).");
        return uri;
    }

    public async Task<IReadOnlyList<StoreAsset>> List(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await _http.GetAsync(new Uri(_origin, "/api/assets"), HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"Store catalog returned HTTP {(int)response.StatusCode}.");
        if (response.Content.Headers.ContentLength is > MaxCatalog)
            throw new InvalidDataException("Store catalog exceeds the supported response size.");
        using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var data = new MemoryStream();
        await CopyBounded(source, data, MaxCatalog, timeout.Token).ConfigureAwait(false);
        data.Position = 0;
        var catalog = await JsonSerializer.DeserializeAsync<StoreCatalog>(data, Json, timeout.Token).ConfigureAwait(false);
        if (catalog?.Assets is null || catalog.Assets.Count > 1000)
            throw new InvalidDataException("Store catalog response is invalid or too large.");
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in catalog.Assets)
        {
            ValidateAsset(asset);
            if (!keys.Add(asset!.Slug + "/" + asset.Version))
                throw new InvalidDataException("Duplicate package ID/version in the store catalog.");
        }
        return catalog.Assets;
    }

    public async Task<InstallResult> DownloadAndImport(LocalProject project, StoreAsset asset, CancellationToken ct = default)
    {
        var uri = ValidateAsset(asset);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        HttpResponseMessage? response = null;
        try
        {
            for (int hops = 0; hops <= 3; hops++)
            {
                token.ThrowIfCancellationRequested();
                response?.Dispose();
                // No cookies, auth headers, or referrer are sent to object storage.
                response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    var location = response.Headers.Location ?? throw new InvalidDataException("Store download redirect is missing a location.");
                    uri = ResolveDownloadRedirect(uri, location, _origin, _storageHost);
                    if (hops == 3) throw new InvalidDataException("Too many store download redirects.");
                    continue;
                }
                break;
            }
            if (response?.StatusCode != HttpStatusCode.OK)
                throw new HttpRequestException($"Package download returned HTTP {(int?)(response?.StatusCode)}.");
            if (response.Content.Headers.ContentLength is long size && size != asset.SizeBytes)
                throw new InvalidDataException("Package download length does not match the catalog.");

            var temp = Path.Combine(Path.GetTempPath(), "jellbell-" + Guid.NewGuid().ToString("N") + ".zip");
            using var dst = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            using var src = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await CopyBounded(src, dst, asset.SizeBytes, token).ConfigureAwait(false);
            if (dst.Length != asset.SizeBytes) throw new InvalidDataException("Package download ended before its expected size.");
            return await Task.Run(() => Packages.Import(project, dst, asset.SizeBytes, asset.Slug, asset.Version,
                asset.Sha256, token), token).ConfigureAwait(false);
        }
        finally { response?.Dispose(); }
    }

    public static Uri ResolveDownloadRedirect(Uri current, Uri location, Uri origin, string? storageHost)
    {
        Uri next = location.IsAbsoluteUri ? location : new Uri(current, location);
        if (next.UserInfo.Length != 0 || next.Fragment.Length != 0) throw new InvalidDataException("Unsafe store redirect.");
        if (SameOrigin(next, origin)) return next;
        if (next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.IsLoopback ||
            string.IsNullOrEmpty(storageHost) || !next.IdnHost.Equals(storageHost, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Store redirected outside the configured HTTPS download host.");
        return next;
    }

    private Uri ValidateAsset(StoreAsset? asset)
    {
        if (asset is null || string.IsNullOrWhiteSpace(asset.Slug) || string.IsNullOrWhiteSpace(asset.Version)
            || string.IsNullOrWhiteSpace(asset.Title) || asset.Title.Length > 160
            || asset.Description?.Length > 3000 || asset.Category?.Length > 80
            || asset.SizeBytes is < 1 or > Packages.MaxArchive || string.IsNullOrWhiteSpace(asset.Sha256)
            || string.IsNullOrWhiteSpace(asset.DownloadUrl) || asset.DownloadUrl.Length > 400)
            throw new InvalidDataException("Store contains a malformed package record.");
        Packages.ValidateIdentifier(asset.Slug, asset.Version);
        Packages.NormalizeSha(asset.Sha256);
        var expectedPath = $"/api/assets/{asset.Slug}/download?version={Uri.EscapeDataString(asset.Version)}";
        if (!string.Equals(asset.DownloadUrl, expectedPath, StringComparison.Ordinal))
            throw new InvalidDataException("Catalog provided an unexpected download route.");
        return new Uri(_origin, expectedPath);
    }

    private static bool SameOrigin(Uri a, Uri b)
        => a.Scheme == b.Scheme && a.IdnHost.Equals(b.IdnHost, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    private static async Task CopyBounded(Stream source, Stream destination, long limit, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long bytes = 0;
            int n;
            while ((n=await source.ReadAsync(buffer.AsMemory(),ct).ConfigureAwait(false)) > 0)
            {
                bytes += n;
                if (bytes > limit) throw new InvalidDataException("Response exceeds its allowed byte length.");
                await destination.WriteAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    public void Dispose() => _http.Dispose();
}
