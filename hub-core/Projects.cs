using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JellBell.HubCore;

public sealed record ProjectInfo(int Format, Guid Id, string Name, DateTimeOffset CreatedUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? EditorVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? TemplateId = null);
public sealed record LocalProject(string Directory, ProjectInfo Info);
public sealed record RecentProject(string Directory, string Name, DateTimeOffset LastOpenedUtc);
public sealed record HubState(List<RecentProject> Recent, string? EditorPath, string? StoreOrigin, string? DownloadHost, List<EditorInstall>? Editors = null, string? DefaultEditorVersion = null);

public static partial class Projects
{
    public const string MetadataFile = "project.jellbell.json";
    public const string EditorName = "JellBell.Editor.exe";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9 _-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private static readonly string[] ProjectFolders = ["Assets","Scenes","Scripts","Packages","ProjectSettings","Builds"];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex TemplatePattern();

    public static LocalProject Create(string parentDirectory, string name) => CreateCore(parentDirectory,name,null,null);

    public static LocalProject Create(string parentDirectory,string name,string templateId,EditorChoice editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        var template=ProjectTemplates.Find(templateId) ?? throw new ArgumentException("Choose a built-in project template.",nameof(templateId));
        if (!editor.Available || !ProjectTemplates.IsCompatible(template,editor.Version))
            throw new ArgumentException($"{template.Name} requires an available editor v{template.MinimumEditorVersion} or newer.");
        if (!Path.IsPathFullyQualified(editor.Executable) || !string.Equals(Path.GetFileName(editor.Executable),EditorName,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select an installed JellBell.Editor.exe.",nameof(editor));
        Paths.RequireRegularFile(editor.Executable);
        return CreateCore(parentDirectory,name,template,editor.Version);
    }

    private static LocalProject CreateCore(string parentDirectory,string name,ProjectTemplate? template,string? version)
    {
        name = name.Trim();
        if (!NamePattern().IsMatch(name) || Paths.IsWindowsDeviceName(name))
            throw new ArgumentException("Use 1–48 letters, numbers, spaces, underscores or hyphens for the project name.");
        string parent = Path.GetFullPath(parentDirectory);
        Paths.RequireRegularDirectory(parent);
        string destination = Path.Combine(parent, name);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("A file or folder with that project name already exists. Nothing was replaced.");

        string stage = Path.Combine(parent, ".jellbell-new-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            Paths.RequireRegularDirectory(stage);
            foreach (string folder in ProjectFolders)
                Directory.CreateDirectory(Path.Combine(stage, folder));

            if (template is not null) ProjectTemplates.WriteScene(stage,template);
            var project = new ProjectInfo(1, Guid.NewGuid(), name, DateTimeOffset.UtcNow,version,template?.Id);
            using (var f = new FileStream(Path.Combine(stage, MetadataFile), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, project, Json);
                f.Flush(flushToDisk: true);
            }
            Paths.RequireRegularDirectory(parent);
            Directory.Move(stage, destination); // atomic on the same volume; does not replace an existing directory
            return Open(destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Paths.DeleteOwnedTree(stage);
        }
    }

    public static LocalProject Open(string metadataOrDirectory)
    {
        var path = Path.GetFullPath(metadataOrDirectory);
        if (string.Equals(Path.GetFileName(path), MetadataFile, StringComparison.OrdinalIgnoreCase))
            path = Path.GetDirectoryName(path) ?? throw new IOException("Project directory is missing.");
        Paths.RequireRegularDirectory(path);

        var metadata = Path.Combine(path, MetadataFile);
        Paths.RequireRegularFile(metadata);
        using var stream = new FileStream(metadata, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 2 or > 32 * 1024) throw new IOException("Project metadata is not a valid size.");
        var info = JsonSerializer.Deserialize<ProjectInfo>(stream, Json);
        if (info is null || info.Format != 1 || info.Id == Guid.Empty || string.IsNullOrWhiteSpace(info.Name)
            || info.Name.Length > 48 || info.Name.Any(char.IsControl)
            || (info.EditorVersion is not null && !EditorVersions.IsVersion(info.EditorVersion))
            || (info.TemplateId is not null && !TemplatePattern().IsMatch(info.TemplateId)))
            throw new IOException("This is not a supported JellBell project.");
        return new LocalProject(path, info);
    }

    public static LocalProject SetEditorVersion(LocalProject project, string? version)
    {
        if (version is not null) version = EditorVersions.ParseVersion(version);
        var current = Open(project.Directory);
        if (current.Info.Id != project.Info.Id) throw new IOException("The selected project changed; reopen it first.");
        if (version is not null && ProjectTemplates.Find(current.Info.TemplateId) is { } template
            && !ProjectTemplates.IsCompatible(template,version))
            throw new ArgumentException($"{template.Name} requires editor v{template.MinimumEditorVersion} or newer.");
        var metadata = Path.Combine(current.Directory, MetadataFile);
        var document = JsonNode.Parse(File.ReadAllText(metadata)) as JsonObject
            ?? throw new IOException("Invalid project metadata.");
        if (version is null) document.Remove("editorVersion");
        else document["editorVersion"] = version;
        var temporary = Path.Combine(current.Directory, ".jellbell-metadata-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var f = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, document, Json);
                f.Flush(flushToDisk: true);
            }
            if (Open(current.Directory).Info != current.Info) throw new IOException("The project changed; try again.");
            File.Move(temporary, metadata, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return Open(current.Directory);
    }

    public static void Launch(LocalProject project, string editorPath)
    {
        string editor = Path.GetFullPath(editorPath);
        if (!string.Equals(Path.GetFileName(editor), EditorName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select JellBell.Editor.exe.");
        Paths.RequireRegularFile(editor);
        var start = EditorStartInfo(Open(project.Directory), editor);
        if (Process.Start(start) is not { } proc) throw new IOException("Windows did not start the editor.");
        proc.Dispose(); // no process wait; the editor is independent
    }

    public static ProcessStartInfo EditorStartInfo(LocalProject project, string executable)
    {
        var start = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false
        };
        start.ArgumentList.Add("--project");
        start.ArgumentList.Add(project.Directory);
        return start;
    }

    public static HubState LoadState(string stateFile)
    {
        if (!File.Exists(stateFile)) return new HubState([], null, null, null);
        Paths.RequireRegularFile(stateFile);
        using var stream = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 256 * 1024) throw new IOException("Hub preferences are too large.");
        var state = JsonSerializer.Deserialize<HubState>(stream, Json)
            ?? throw new IOException("Hub preferences could not be read.");
        return state with { Recent = (state.Recent ?? []).Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Directory)
            && !string.IsNullOrWhiteSpace(p.Name)).Take(20).ToList(), Editors = EditorVersions.Normalize(state.Editors),
            DefaultEditorVersion = EditorVersions.IsVersion(state.DefaultEditorVersion) ? state.DefaultEditorVersion : null };
    }

    public static HubState WithRecent(HubState state, LocalProject project)
    {
        var next = new RecentProject(project.Directory, project.Info.Name, DateTimeOffset.UtcNow);
        return state with { Recent = state.Recent.Where(p => !string.Equals(p.Directory, next.Directory, StringComparison.OrdinalIgnoreCase))
            .Prepend(next).Take(20).ToList() };
    }

    public static void SaveState(string stateFile, HubState state)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(stateFile))!;
        Directory.CreateDirectory(folder);
        Paths.RequireRegularDirectory(folder);
        if (File.Exists(stateFile)) Paths.RequireRegularFile(stateFile);
        var temporary = Path.Combine(folder, ".hub-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var f = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, state, Json); f.Flush(flushToDisk: true);
            }
            File.Move(temporary, stateFile, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

internal static class Paths
{
    internal static bool IsWindowsDeviceName(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && ("123456789¹²³").Contains(stem[3]));
    }

    internal static void RequireRegularDirectory(string path)
    {
        var dir = new DirectoryInfo(path);
        if (!dir.Exists) throw new DirectoryNotFoundException("Required directory does not exist: " + path);
        for (DirectoryInfo? p = dir; p is not null; p = p.Parent)
            if ((p.Attributes & FileAttributes.ReparsePoint) != 0 || p.LinkTarget is not null)
                throw new IOException("Symbolic links and junctions are not supported here.");
    }

    internal static void RequireRegularFile(string path)
    {
        var f = new FileInfo(path);
        RequireRegularDirectory(f.DirectoryName!);
        if (!f.Exists || (f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 || f.LinkTarget is not null)
            throw new IOException("Required regular file does not exist or is linked.");
    }

    internal static void DeleteOwnedTree(string path)
    {
        // Do not walk an externally replaced junction or symlink during cleanup.
        try { RequireRegularDirectory(path); Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
