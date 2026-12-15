using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JellBell.HubCore;

string temp = Path.Combine(Path.GetTempPath(), "JellBell Hub Tests " + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    ProjectTemplateChecks.Run(temp);
    var project = Projects.Create(temp, "Project With Spaces");
    Check(project.Info.Format == 1 && project.Info.Id != Guid.Empty, "create metadata");
    foreach (string folder in new[] { "Assets", "Scenes", "Packages" })
        Check(Directory.Exists(Path.Combine(project.Directory, folder)), folder + " folder");
    Check(Projects.Open(Path.Combine(project.Directory, Projects.MetadataFile)).Info == project.Info, "open metadata");
    Expect<IOException>(() => Projects.Create(temp, "Project With Spaces"));
    Expect<ArgumentException>(() => Projects.Create(temp, "CON"));
    Expect<ArgumentException>(() => Projects.Create(temp, "abc/../bad"));
    var cmd = Projects.EditorStartInfo(project, Path.Combine(temp, Projects.EditorName));
    Check(cmd.ArgumentList.SequenceEqual(new[] { "--project", project.Directory }) && !cmd.UseShellExecute, "safe launch argument contract");

    var statePath = Path.Combine(temp, "hub.json");
    var state = Projects.WithRecent(Projects.WithRecent(new([], null, null, null), project), project);
    Projects.SaveState(statePath, state);
    Check(Projects.LoadState(statePath).Recent.Single().Directory == project.Directory, "persist recent and collapse duplicate");

    // Version state survives window/app restart; v1 projects without a pin remain compatible.
    string legacy = FakeEditor("Legacy Install");
    File.WriteAllText(statePath, JsonSerializer.Serialize(new { recent = Array.Empty<object>(), editorPath = legacy }));
    var versionState = Projects.LoadState(statePath);
    var bundle = Path.Combine(temp, "Bundled Hub");
    string installed = FakeEditor("Side by Side");
    Check(EditorVersions.Resolve(project, versionState, bundle, "0.1.0").Executable == legacy, "old editor preference migrated");
    Check(!EditorVersions.Discover(versionState, bundle, "0.1.0").Single(x => x.Source == "Bundled").Available, "missing bundled editor shown as missing");
    var bundled = FakeEditor(Path.Combine("Bundled Hub", "editor"));
    versionState = EditorVersions.Register(versionState, "v0.2.1", installed);
    Expect<InvalidOperationException>(() => EditorVersions.Register(versionState, "0.3.0", installed));
    Expect<ArgumentException>(() => EditorVersions.Register(versionState, "../1.0", installed));
    Expect<ArgumentException>(() => EditorVersions.Register(versionState, "0.2.1", "relative/JellBell.Editor.exe"));
    versionState = versionState with { DefaultEditorVersion = "0.2.1" };
    Projects.SaveState(statePath, versionState);
    versionState = Projects.LoadState(statePath);
    Check(EditorVersions.Resolve(project, versionState, bundle, "0.1.0").Executable == installed, "registered default round trip");
    string metadata = Path.Combine(project.Directory, Projects.MetadataFile);
    var original = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(metadata))!.AsObject();
    original["untouchedExtension"] = "preserve";
    File.WriteAllText(metadata, original.ToJsonString());
    project = Projects.SetEditorVersion(project, "0.1.0");
    Check(Projects.Open(project.Directory).Info.EditorVersion == "0.1.0", "project pin round trip");
    Check(File.ReadAllText(metadata).Contains("untouchedExtension"), "pin preserves unknown metadata");
    Check(EditorVersions.Resolve(project, versionState, bundle, "0.1.0").Executable == bundled, "pin overrides app default");
    var another = Projects.Create(temp, "Second Project");
    Check(EditorVersions.Resolve(another, versionState, bundle, "0.1.0").Executable == installed, "projects independently resolved");
    if (!OperatingSystem.IsWindows())
    {
        string receipt = Path.Combine(Path.GetDirectoryName(bundled)!, "args.txt");
        File.WriteAllText(bundled, "#!/bin/sh\nprintf '%s\\n' \"$1\" \"$2\" > args.tmp\nmv args.tmp args.txt\n");
        File.SetUnixFileMode(bundled, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Projects.Launch(project, EditorVersions.Resolve(project, versionState, bundle, "0.1.0").Executable);
        Check(SpinWait.SpinUntil(() => File.Exists(receipt), TimeSpan.FromSeconds(5)), "pinned editor process actually launches");
        Check(File.ReadAllLines(receipt).SequenceEqual(new[] { "--project", project.Directory }), "child receives exact project with spaces");
        var linked = Path.Combine(temp, "Linked Editor");
        Directory.CreateSymbolicLink(linked, Path.GetDirectoryName(bundled)!);
        Expect<IOException>(() => EditorVersions.Register(versionState, "0.4.0", Path.Combine(linked, Projects.EditorName)));
    }
    File.Delete(bundled);
    Expect<FileNotFoundException>(() => EditorVersions.Resolve(project, versionState, bundle, "0.1.0"));
    project = Projects.SetEditorVersion(project, null);
    Check(Projects.Open(project.Directory).Info.EditorVersion is null, "clear pin restores default");
    File.Delete(installed);
    Expect<FileNotFoundException>(() => EditorVersions.Resolve(project, versionState, bundle, "0.1.0"));
    versionState = EditorVersions.Unregister(versionState, "0.2.1");
    Check(EditorVersions.Resolve(project, versionState, bundle, "0.1.0").Executable == legacy, "removing default restores automatic");
    Check(EditorVersions.Discover(versionState, bundle, "0.1.0").All(x => x.Source != "Registered"), "removed editor no longer listed");

    string FakeEditor(string subfolder)
    {
        string folder = Path.Combine(temp, subfolder);
        Directory.CreateDirectory(folder);
        string exe = Path.Combine(folder, Projects.EditorName);
        File.WriteAllText(exe, "synthetic fixture; never run unless replaced by the explicit shell stub");
        return exe;
    }

    await OfficialReleaseChecks.Run(temp, args.Contains("--live-releases"));

    var bytes = MakeZip(("Assets/material.json", "{\"value\":4}", 0), ("Assets/caption.txt", "data only", 0));
    var sha = Hash(bytes);
    var first = Install(project, "mesh-pack", bytes, sha);
    Check(first.Files == 2 && File.Exists(Path.Combine(first.Directory, "Assets", "material.json")), "package import");
    Expect<IOException>(() => Install(project, "mesh-pack", MakeZip(("Assets/material.json", "new", 0))));
    Check(File.ReadAllText(Path.Combine(first.Directory, "Assets", "material.json")) == "{\"value\":4}", "no overwrite");

    Expect<InvalidDataException>(() => Install(project, "bad-hash", bytes, new string('0', 64)));
    foreach (string name in new[] { "../outside.txt", "/root.txt", "C:/evil.txt", "a\\evil.txt", "folder/NUL.txt",
        "folder/asset.txt:other", "Folder./b.txt", "Folder /b.txt", "folder//x.txt", "asset.exe", "tool.ps1" })
        Expect<InvalidDataException>(() => Install(project, "bad-file", MakeZip((name, "bad", 0))));
    Expect<InvalidDataException>(() => Install(project, "bad-link", MakeZip(("link.txt", "../outside", unchecked((int)0xA1FF0000u)))));
    Expect<InvalidDataException>(() => Install(project, "bad-case", MakeZip(("Assets/a.txt", "one", 0), ("assets/B.txt", "two", 0))));
    Expect<InvalidDataException>(() => Install(project, "bad-dupe", MakeZip(("dup.txt", "one", 0), ("dup.txt", "two", 0))));
    Expect<InvalidDataException>(() => Install(project, "bad-tree", MakeZip(("item.txt", "file", 0), ("item.txt/child.txt", "bad", 0))));
    Check(!File.Exists(Path.Combine(temp, "outside.txt")), "no outside file");
    Check(!Directory.EnumerateDirectories(Path.Combine(project.Directory, "Packages"), ".jellbell-package-*").Any(), "no abandoned staging folders");
    Check(!Directory.Exists(Path.Combine(project.Directory, "Packages", "bad-file", "1.0.0")), "no partial install");
    if (!OperatingSystem.IsWindows())
    {
        string root = Path.Combine(project.Directory, "Packages");
        string outside = Path.Combine(temp, "outside-target");Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(root, "linked-pack"), outside);
        Expect<IOException>(() => Install(project, "linked-pack", bytes));
        Check(!Directory.EnumerateFileSystemEntries(outside).Any(), "no destination through symlink");
    }

    var origin = new Uri("https://store.example.invalid/");
    var allowed = new Uri("https://objects.example.invalid/path?signature=synthetic");
    Check(StoreClient.ResolveDownloadRedirect(origin, allowed, origin, "objects.example.invalid")==allowed, "exact storage host");
    Expect<InvalidDataException>(() => StoreClient.ResolveDownloadRedirect(origin, allowed, origin, null));
    Expect<InvalidDataException>(() => StoreClient.ResolveDownloadRedirect(origin,
        new Uri("https://objects.example.invalid.evil.invalid/test"), origin, "objects.example.invalid"));
    Expect<InvalidDataException>(() => StoreClient.ResolveDownloadRedirect(origin,
        new Uri("http://objects.example.invalid/path"), origin, "objects.example.invalid"));
    Expect<ArgumentException>(() => StoreClient.ValidateOrigin("https://user:password@store.example.invalid/"));
    Check(StoreClient.ValidateOrigin("http://127.0.0.1:3138").IsLoopback, "local fixture origin");

    var asset = new StoreAsset("test", "online-pack", "Example asset", "Synthetic", "Material",
        "1.0.0", sha, bytes.Length, "/api/assets/online-pack/download?version=1.0.0", "2026-01-01");
    using var http = new Fixture(message =>
    {
        Check(message.Headers.Authorization is null && !message.Headers.Contains("Cookie"), "no token forwarded");
        return message.RequestUri!.AbsolutePath switch
        {
            "/api/assets" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                JsonSerializer.Serialize(new StoreCatalog([asset]), new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") },
            "/api/assets/online-pack/download" => ResponseWithRedirect(allowed),
            "/path" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) },
            _ => throw new InvalidOperationException("Unexpected route.")
        };
    });
    using var store = new StoreClient(origin.ToString(), "objects.example.invalid", http);
    Check((await store.List()).Single().Slug == "online-pack", "catalog response");
    var downloaded = await store.DownloadAndImport(project, asset);
    Check(downloaded.PackageId == "online-pack" && downloaded.Sha256 == sha, "checksum-verified HTTPS workflow");
    Check(http.Calls == 3, "catalog + download + signed object");
    Console.WriteLine("Passed project create/open/recent, launch contract, safe archives, and store redirect/download flow.");
}
finally { Directory.Delete(temp, recursive: true); }

static HttpResponseMessage ResponseWithRedirect(Uri uri)
{
    var response = new HttpResponseMessage(HttpStatusCode.Found);
    response.Headers.Location = uri;
    return response;
}
static InstallResult Install(LocalProject p, string id, byte[] bytes, string? sha = null)
{
    using var src = new MemoryStream(bytes);
    return Packages.Import(p, src, bytes.Length, id, "1.0.0", sha ?? Hash(bytes));
}
static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static byte[] MakeZip(params (string Name, string Text, int Attr)[] entries)
{
    using var dst = new MemoryStream();
    using (var zip = new ZipArchive(dst, ZipArchiveMode.Create, leaveOpen: true))
    {
        foreach (var (name, contents, attr) in entries)
        {
            var ent = zip.CreateEntry(name);
            if (attr != 0) ent.ExternalAttributes = attr;
            using var writer = new StreamWriter(ent.Open(), new UTF8Encoding(false));
            writer.Write(contents);
        }
    }
    return dst.ToArray();
}
static void Expect<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception("Expected rejection: " + typeof(T).Name);
}
static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

sealed class Fixture(Func<HttpRequestMessage,HttpResponseMessage> reply) : HttpMessageHandler
{
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(reply(request));
    }
}
