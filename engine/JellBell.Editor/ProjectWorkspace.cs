using System.IO;
using System.Text.Json;

namespace JellBell.Editor;

internal static class ProjectWorkspace
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> WritableRoots=new(Names){"Assets","Scenes","Scripts"};
    private static readonly JsonSerializerOptions SceneJson=new(){WriteIndented=true};

    internal static bool UsesTopView(string? project)
    {
        if(string.IsNullOrWhiteSpace(project))return false;
        try
        {
            var manifest=Path.Combine(Path.GetFullPath(project),"project.jellbell.json");
            var info=new FileInfo(manifest);
            if(!info.Exists||info.Length>32768||(info.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            using var stream=info.OpenRead();
            using var doc=JsonDocument.Parse(stream,new(){MaxDepth=8});
            return doc.RootElement.ValueKind==JsonValueKind.Object&&doc.RootElement.TryGetProperty("templateId",out var kind)&&
                kind.ValueKind==JsonValueKind.String&&kind.GetString()=="top-down";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){return false;}
    }

    internal static string AddFolder(string root,string contentFolder,string name)
    {
        name=CheckedName(name);
        var parent=WritableContentPath(root,contentFolder);
        var destination=Path.Combine(parent,name);
        if(Directory.Exists(destination)||File.Exists(destination))throw new IOException("A file or folder with that name already exists.");
        // Same-parent move prevents replacing anything if another process creates the name first.
        var stage=Path.Combine(parent,".jellbell-folder-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try { Directory.Move(stage,destination); }
        finally { if(Directory.Exists(stage))Directory.Delete(stage); }
        return destination;
    }

    internal static string SaveCopy(string root,string name,SceneDocument scene)
    {
        name=CheckedName(name);Scenes.Validate(scene);
        var parent=WritableContentPath(root,"Scenes");
        var result=Path.Combine(parent,name+".scene.json");
        if(Directory.Exists(result)||File.Exists(result))throw new IOException("A scene copy with that name already exists.");
        var stage=Path.Combine(parent,".jellbell-scene-"+Guid.NewGuid().ToString("N"));
        try
        {
            using(var stream=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { JsonSerializer.Serialize(stream,scene,SceneJson);stream.Flush(flushToDisk:true); }
            File.Move(stage,result,overwrite:false);
            return result;
        }
        finally{if(File.Exists(stage))File.Delete(stage);}
    }

    private static string CheckedName(string input)
    {
        var name=input.Trim();
        if(name.Length is <1 or >48||!char.IsAsciiLetterOrDigit(name[0])||
            name.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is ' ' or '-' or '_')))
            throw new InvalidDataException("Use 1–48 letters, numbers, spaces, hyphens or underscores.");
        var upper=name.ToUpperInvariant();
        if(upper is "CON" or "PRN" or "AUX" or "NUL"||
            upper.Length==4&&(upper.StartsWith("COM",StringComparison.Ordinal)||upper.StartsWith("LPT",StringComparison.Ordinal))&&upper[3] is >= '1' and <= '9')
            throw new InvalidDataException("That name is reserved on Windows.");
        return name;
    }

    private static string WritableContentPath(string root,string relative)
    {
        var project=Path.GetFullPath(root);
        if(Path.IsPathRooted(relative))throw new InvalidDataException("Use a folder inside this project.");
        var parts=relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        if(parts.Length==0||!WritableRoots.Contains(parts[0])||
           parts.Any(p=>p.Length==0||p is "." or ".."||p.Contains(':')))
            throw new InvalidDataException("Choose an Assets, Scenes, or Scripts folder.");
        var current=project;RequireRegularDirectory(current);
        foreach(var part in parts)
        {
            current=Path.Combine(current,part);
            if(!Directory.Exists(current))Directory.CreateDirectory(current);
            RequireRegularDirectory(current);
        }
        return current;
    }

    private static void RequireRegularDirectory(string path)
    {
        var attrs=File.GetAttributes(path);
        if((attrs&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0||(attrs&FileAttributes.Directory)==0)
            throw new IOException("Linked or offline project folders are not modified.");
    }
}
