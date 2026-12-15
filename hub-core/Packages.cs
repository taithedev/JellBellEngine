using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JellBell.HubCore;

public sealed record InstallResult(string PackageId, string Version, string Directory, int Files, long ExpandedBytes, string Sha256);

public static partial class Packages
{
    public const long MaxArchive = 64L * 1024 * 1024;
    public const long MaxExpanded = 128L * 1024 * 1024;
    public const int MaxEntries = 2000;
    public const long MaxEntry = 32L * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",".jpg",".jpeg",".webp",".bmp",".tga",".dds",".gif",".ico",
        ".wav",".ogg",".mp3",".flac", ".fbx",".obj",".mtl",".dae",".gltf",".glb",
        ".json",".txt",".md",".csv",".xml",".toml",".ini",".yaml",".yml",
        ".jellbell",".mat",".ttf",".otf",".woff",".woff2"
    };

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9_-]{0,62}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageIdPattern();
    [GeneratedRegex("^[0-9][a-zA-Z0-9.-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex HashPattern();

    public static void ValidateIdentifier(string id, string version)
    {
        if (!PackageIdPattern().IsMatch(id) || Paths.IsWindowsDeviceName(id) ||
            !VersionPattern().IsMatch(version) || version.EndsWith('.') || version.Contains("..", StringComparison.Ordinal) ||
            Paths.IsWindowsDeviceName(version))
            throw new ArgumentException("Invalid package ID or version.");
    }

    public static string NormalizeSha(string sha)
        => HashPattern().IsMatch(sha) ? sha.ToLowerInvariant() : throw new ArgumentException("A complete SHA-256 digest is required.");

    public static InstallResult ImportFile(LocalProject project, string path, string id, string version,
        string sha256, CancellationToken cancellationToken = default)
    {
        Paths.RequireRegularFile(Path.GetFullPath(path));
        using var zip = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Import(project, zip, zip.Length, id, version, sha256, cancellationToken);
    }

    public static InstallResult Import(LocalProject project, Stream archive, long expectedBytes,
        string id, string version, string sha256, CancellationToken cancellationToken = default)
    {
        ValidateIdentifier(id, version);
        sha256 = NormalizeSha(sha256);
        if (!archive.CanSeek || !archive.CanRead || expectedBytes is < 1 or > MaxArchive || archive.Length != expectedBytes)
            throw new IOException("Package ZIP is empty, too large, or differs from the expected size.");
        archive.Position = 0;
        var actualSha = HashStream(archive, cancellationToken);
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(sha256), Convert.FromHexString(actualSha)))
            throw new InvalidDataException("Package SHA-256 did not match. No files were installed.");
        archive.Position = 0;
        project = Projects.Open(project.Directory);
        string packageRoot = Path.Combine(project.Directory, "Packages");
        if (!Directory.Exists(packageRoot)) Directory.CreateDirectory(packageRoot);
        Paths.RequireRegularDirectory(packageRoot);
        string package = Path.Combine(packageRoot, id);
        bool createdPackage = !Directory.Exists(package);
        if (createdPackage) Directory.CreateDirectory(package);
        Paths.RequireRegularDirectory(package);

        string destination = Path.Combine(package, version);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("That package version is already installed. Nothing was replaced.");
        string stage = Path.Combine(packageRoot, ".jellbell-package-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stage);
            Paths.RequireRegularDirectory(stage);
            var stats = Extract(archive, stage, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Paths.RequireRegularDirectory(package);
            Directory.Move(stage, destination); // same-volume no-replace commit; no merge into project

            return new InstallResult(id, version, destination, stats.Files, stats.Bytes, actualSha);
        }
        finally
        {
            if (Directory.Exists(stage)) Paths.DeleteOwnedTree(stage);
            // Remove a failed package's empty ID folder only; never walk or remove existing content.
            try
            {
                Paths.RequireRegularDirectory(package);
                if (createdPackage && !Directory.EnumerateFileSystemEntries(package).Any()) Directory.Delete(package);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string HashStream(Stream source, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(buffer, 0, buffer.Length);
                if (count == 0) break;
                hash.AppendData(buffer, 0, count);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static (int Files, long Bytes) Extract(Stream source, string stage, CancellationToken token)
    {
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count is < 1 or > MaxEntries)
            throw new InvalidDataException($"Package must have between 1 and {MaxEntries} entries.");
        var explicitNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entryTypes = new Dictionary<string, (bool Dir, string Exact)>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(ZipArchiveEntry Entry, string[] Parts)>();
        long advertised = 0;

        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var raw = entry.FullName;
            var folder = raw.EndsWith('/');
            int attributes = entry.ExternalAttributes;
            uint type = ((uint)attributes >> 16) & 0xf000;
            if ((attributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (type != 0 && type != (folder ? 0x4000u : 0x8000u)) ||
                (!folder && (attributes & (int)FileAttributes.Directory) != 0))
                throw new InvalidDataException("Links, reparse points and special entries are not supported in package archives.");
            var trimmed = folder ? raw[..^1] : raw;
            var parts = SplitName(trimmed);
            if (!explicitNames.Add(trimmed)) throw new InvalidDataException("Package contains duplicate or case-colliding entries.");
            for (int i = 1; i <= parts.Length; i++)
            {
                var prefix = string.Join('/', parts.Take(i));
                bool directory = i < parts.Length || folder;
                if (entryTypes.TryGetValue(prefix,out var old))
                {
                    if (old.Dir != directory || !string.Equals(old.Exact, prefix, StringComparison.Ordinal))
                        throw new InvalidDataException("Package paths conflict or differ only in letter casing.");
                }
                else entryTypes.Add(prefix, (directory, prefix));
            }
            if (folder)
            {
                if (entry.Length != 0) throw new InvalidDataException("A directory entry contains unexpected data.");
                continue;
            }
            if (!AllowedExtensions.Contains(Path.GetExtension(parts[^1])))
                throw new InvalidDataException("Package contains a file type other than supported data assets. No code or installers are imported.");
            if (entry.Length < 0 || entry.Length > MaxEntry ||
                (advertised += entry.Length) > MaxExpanded)
                throw new InvalidDataException("Package exceeds its expanded data limit.");
            files.Add((entry, parts));
        }
        if (files.Count == 0) throw new InvalidDataException("Package contains no data files.");
        long total = 0;
        var block = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            foreach (var (entry, parts) in files)
            {
                token.ThrowIfCancellationRequested();
                string target = Path.Combine(stage, Path.Combine(parts));
                if (!Path.GetFullPath(target).StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Package path is outside the import folder.");
                string parent = Path.GetDirectoryName(target)!;
                Directory.CreateDirectory(parent);
                Paths.RequireRegularDirectory(parent);
                using var src = entry.Open();
                using var dst = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                long written = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    int n = src.Read(block, 0, block.Length);
                    if (n == 0) break;
                    written += n;
                    total += n;
                    if (written > entry.Length || written > MaxEntry || total > MaxExpanded)
                        throw new InvalidDataException("ZIP expanded past its signed size or file limit.");
                    dst.Write(block, 0, n);
                }
                if (written != entry.Length) throw new InvalidDataException("ZIP entry size is inconsistent.");
            }
        }
        finally { ArrayPool<byte>.Shared.Return(block); }
        return (files.Count, total);
    }

    private static string[] SplitName(string path)
    {
        // Reject both archive traversal and Windows aliases; only / is an archive separator.
        if (path.Length is < 1 or > 200 || path.StartsWith('/') || path.Contains('\\') ||
            !path.IsNormalized(NormalizationForm.FormC))
            throw new InvalidDataException("Package contains an unsafe path.");
        string[] parts = path.Split('/');
        if (parts.Length > 12 || parts.Any(p => p.Length is < 1 or > 80 || p is "." or ".." ||
            p.EndsWith(' ') || p.EndsWith('.') || p.StartsWith('.') || Paths.IsWindowsDeviceName(p) ||
            p.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format ||
                       ":<>|\"?*".Contains(c))))
            throw new InvalidDataException("Package contains an unsafe path component.");
        return parts;
    }
}
