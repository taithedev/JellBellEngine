using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JellBell.Editor;

internal static class CSharpScriptFiles
{
    internal const int MaxBytes=24576;
    private static readonly UTF8Encoding Utf8=new(false,true);
    internal sealed record Review(string Path,string Text,string Sha256);
    internal const string Sample="""
        using System;
        using System.Text.Json;

        // Prints scene commands for JellBell. Running C# requires your explicit approval.
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            commands = new[]
            {
                new { op = "spawn", name = "Script marker", shape = "Pyramid",
                    x = 1.6, y = 0.5, z = 1.5, scale = 0.8, color = "#64C6EF" },
                new { op = "spawn", name = "Script platform", shape = "Cube",
                    x = -1.7, y = 0.3, z = 1.4, scale = 0.65, color = "#9E92FF" }
            }
        }));
        """;

    internal static Review Read(string project,string selected)
    {
        var path=Resolve(project,selected,true);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 or >MaxBytes)throw new InvalidDataException("C# source must be nonempty and no larger than 24 KB.");
        var buffer=new byte[MaxBytes+1];var count=stream.ReadAtLeast(buffer,buffer.Length,false);
        if(count is <1 or >MaxBytes)throw new InvalidDataException("C# source changed size while it was read.");
        try
        {
            var text=Utf8.GetString(buffer,0,count);
            return new(path,text.TrimStart('\ufeff'),Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0,count))).ToLowerInvariant());
        }
        catch(DecoderFallbackException error) {throw new InvalidDataException("C# source must be saved as UTF-8 text.",error);}
    }

    internal static string Create(string project,string name,string? template=null)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>56||name.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '_' or '-')))
            throw new InvalidDataException("Use 1–56 letters, numbers, underscores, or hyphens for the script name.");
        var root=Path.GetFullPath(project);
        RequireDirectoryChain(root);
        var scripts=Path.Combine(root,"Scripts");
        if(!Directory.Exists(scripts))Directory.CreateDirectory(scripts);
        var path=Resolve(project,Path.Combine(scripts,name+".cs"),false);
        if(Utf8.GetByteCount(template??Sample)>MaxBytes-2)throw new InvalidDataException("The script template is too large.");
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(Utf8.GetBytes((template??Sample)+Environment.NewLine));
        stream.Flush(flushToDisk:true);
        return path;
    }

    internal static void Save(string project,string selected,string source,string originalSha256)
    {
        if(string.IsNullOrWhiteSpace(source)||Utf8.GetByteCount(source)>MaxBytes)
            throw new InvalidDataException("C# source must be nonempty and no more than 24 KB.");
        var path=Resolve(project,selected,true);
        var staging=Path.Combine(Path.GetDirectoryName(path)!,"."+Guid.NewGuid().ToString("N")+".cs-edit");
        try
        {
            using(var stream=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { stream.Write(Utf8.GetBytes(source));stream.Flush(flushToDisk:true); }
            if(!string.Equals(Read(project,path).Sha256,originalSha256,StringComparison.Ordinal))
                throw new IOException("The file changed since it was opened. Reopen it before saving.");
            File.Move(staging,path,true);
        }
        finally { if(File.Exists(staging))File.Delete(staging); }
    }

    static string Resolve(string project,string file,bool existing)
    {
        var scripts=Path.Combine(Path.GetFullPath(project),"Scripts");
        var full=Path.GetFullPath(file);
        var pathComparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        if(!string.Equals(Path.GetDirectoryName(full),scripts,pathComparison)||!string.Equals(Path.GetExtension(full),".cs",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .cs file directly inside this project's Scripts folder.");
        RequireDirectoryChain(scripts);
        if(existing&&(File.GetAttributes(full)&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
            throw new InvalidDataException("C# source must be a regular file, not a shortcut.");
        return full;
    }

    private static void RequireDirectoryChain(string path)
    {
        for(DirectoryInfo? dir=new(path);dir is not null;dir=dir.Parent)
        {
            var attrs=dir.Attributes;
            if((attrs&FileAttributes.Directory)==0||(attrs&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                throw new InvalidDataException("The project Scripts path cannot include a shortcut or linked directory.");
        }
    }
}
