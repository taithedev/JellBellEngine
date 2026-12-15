using System.IO;

namespace JellBell.Editor;
public static class ProjectFiles
{
    public sealed record Entry(string Label,string RelativePath,bool Folder,bool SceneJson,bool LuaSource=false,bool CSharpSource=false)
    {
        public override string ToString()=>Label;
    }
    public sealed record Listing(IReadOnlyList<Entry> Entries,bool Limited);
    static readonly HashSet<string> Roots=new(StringComparer.OrdinalIgnoreCase){"Assets","Scenes","Packages","Scripts"};
    const int ScanLimit=2000, ItemLimit=400;

    public static Listing List(string project,string relative)
    {
        var root=Path.GetFullPath(project);
        var target=SafePath(root,relative);
        var result=new List<Entry>();
        var scriptArea=relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)[0].Equals("Scripts",StringComparison.OrdinalIgnoreCase);
        var scanned=0;
        bool limited=false;
        var options=new EnumerationOptions{RecurseSubdirectories=false,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        foreach(var path in Directory.EnumerateFileSystemEntries(target,"*",options))
        {
            if(++scanned>ScanLimit||result.Count>=ItemLimit){limited=true;break;}
            var name=Path.GetFileName(path);
            var isDir=Directory.Exists(path);
            var isJson=!isDir&&!scriptArea&&name.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
            var isLua=scriptArea&&!isDir&&name.EndsWith(".lua",StringComparison.OrdinalIgnoreCase);
            var isCSharp=relative.Equals("Scripts",StringComparison.OrdinalIgnoreCase)&&!isDir&&name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase);
            if(scriptArea&&!isDir&&!isLua&&!isCSharp)continue;
            if(relative.Length==0 && !(isDir&&Roots.Contains(name)) && !(isJson&&name.Equals(Scenes.FileName,StringComparison.OrdinalIgnoreCase)))continue;
            result.Add(new Entry((isDir?"▸  ":"")+name,Path.GetRelativePath(root,path),isDir,isJson,isLua,isCSharp));
        }
        return new Listing(result.OrderByDescending(e=>e.Folder).ThenBy(e=>e.Label,StringComparer.OrdinalIgnoreCase).ToArray(),limited);
    }

    public static string ScenePath(string project,string relative)
    {
        var file=SafePath(Path.GetFullPath(project),relative);
        if(relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)[0].Equals("Scripts",StringComparison.OrdinalIgnoreCase)||
            !File.Exists(file)||!file.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a scene JSON in the current project.");
        return file;
    }

    public static string LuaPath(string project,string relative)
    {
        if(!relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)[0].Equals("Scripts",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Only project-local Scripts are eligible for explicit review and run.");
        var file=SafePath(Path.GetFullPath(project),relative);
        if(!File.Exists(file)||!file.EndsWith(".lua",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a Lua file inside the project Scripts folder.");
        return file;
    }
    static string SafePath(string root,string relative)
    {
        if(Path.IsPathRooted(relative))throw new InvalidDataException("Only project-relative paths are accepted.");
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Project links are not browsed; open the real project folder.");
        if(relative.Length==0)return root;
        var pieces=relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        if(pieces.Any(x=>x.Length==0||x=="."||x==".."||x.Contains(':')) ||
            !(Roots.Contains(pieces[0])||pieces.Length==1&&pieces[0].Equals(Scenes.FileName,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Only Assets, Scenes, Packages, Scripts and the active scene are browsed.");
        var path=root;
        foreach(var piece in pieces)
        {
            path=Path.Combine(path,piece);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked assets are not read by the editor.");
        }
        return path;
    }
}
