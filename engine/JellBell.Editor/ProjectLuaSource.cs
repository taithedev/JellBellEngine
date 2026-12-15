using System.IO;
using System.Text;

namespace JellBell.Editor;

/// <summary>Only explicitly requested project-local scripts are considered. This class does not execute them.</summary>
internal static class ProjectLuaSource
{
    // Match the script parser's bound. Validate the checked file again on read.
    internal const int MaximumBytes=8192;
    internal const string ScriptsFolder="Scripts";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static string ReadAuthored(string project,string selection)
    {
        var root=Path.GetFullPath(project);
        var trusted=Path.GetFullPath(Path.Combine(root,ScriptsFolder));
        var file=Path.GetFullPath(selection);
        var relative=Path.GetRelativePath(trusted,file);
        if(relative=="."||Path.IsPathRooted(relative)||relative==".."||
            relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
            !string.Equals(Path.GetExtension(file),".lua",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a local .lua script from the project's Scripts folder.");
        RequireRegularChain(root,file);
        return ReadText(file);
    }

    internal static void WriteAuthored(string project,string selection,string source)
    {
        _=ReadAuthored(project,selection);
        if(string.IsNullOrWhiteSpace(source)||Utf8.GetByteCount(source)>MaximumBytes)
            throw new InvalidDataException("Use nonempty UTF-8 Lua source of at most 8 KB.");
        var target=Path.GetFullPath(selection);
        var staging=Path.Combine(Path.GetDirectoryName(target)!, "."+Guid.NewGuid().ToString("N")+".lua-edit");
        try
        {
            using(var stream=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(Utf8.GetBytes(source));stream.Flush(flushToDisk:true);
            }
            RequireRegularChain(Path.GetFullPath(project),target);
            File.Move(staging,target,overwrite:true);
        }
        finally { if(File.Exists(staging))File.Delete(staging); }
    }

    private static string ReadText(string file)
    {
        using var reader=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(reader.Length is < 1 or > MaximumBytes)
            throw new InvalidDataException("Lua scripts must be nonempty UTF-8 text no larger than 8 KB.");
        byte[] data=new byte[MaximumBytes+1];
        int count=reader.ReadAtLeast(data,data.Length,false);
        if(count is < 1 or > MaximumBytes)throw new InvalidDataException("Lua source exceeded 8 KB while it was read.");
        try{return Utf8.GetString(data,0,count).TrimStart('\ufeff');}
        catch(DecoderFallbackException e){throw new InvalidDataException("Lua scripts must be valid UTF-8 text.",e);}
    }

    private static void RequireRegularChain(string root,string file)
    {
        var candidate=Path.GetFullPath(file);
        for(string? path=candidate;path is not null;path=Path.GetDirectoryName(path))
        {
            var attrs=File.GetAttributes(path);
            if((attrs&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0||
                (string.Equals(path,candidate,StringComparison.OrdinalIgnoreCase)&&(attrs&FileAttributes.Directory)!=0))
                throw new InvalidDataException("Lua source cannot be a shortcut, linked file, or directory.");
            if(string.Equals(Path.TrimEndingDirectorySeparator(path),Path.TrimEndingDirectorySeparator(root),StringComparison.OrdinalIgnoreCase))return;
        }
        throw new InvalidDataException("The script is outside the selected project.");
    }
}
