using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace JellBell.Editor;

internal sealed record ExampleEntry(string Id,string Title,string Category,string Description,string Path,string Sha256);

internal sealed class ExampleCatalog:IDisposable
{
    internal const string ResourceName="JellBell.Engine.Examples.zip";
    private const int MaxArchive=50*1024*1024, MaxManifest=2*1024*1024, MaxScene=256*1024;
    private const int MaxEntries=1000;
    private readonly Stream input;
    private readonly ZipArchive archive;
    private readonly Dictionary<string,ZipArchiveEntry> scenes;
    internal IReadOnlyList<ExampleEntry> Entries{get;}
    private static readonly Regex IdFormat=new(@"\A[a-z0-9][a-z0-9-]{0,79}\z",RegexOptions.CultureInvariant);
    private static readonly Regex ScenePath=new(@"\A[a-z0-9][a-z0-9-]{0,79}/[a-z0-9][a-z0-9-]{0,79}/scene\.jellbell\.json\z",RegexOptions.CultureInvariant);
    private static readonly Regex HashFormat=new(@"\A[0-9a-fA-F]{64}\z",RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions SceneOptions=new()
    {
        MaxDepth=12,PropertyNameCaseInsensitive=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };

    private ExampleCatalog(Stream source,int? requiredCount)
    {
        input=source;
        if(!source.CanRead||!source.CanSeek||source.Length is <1 or >MaxArchive)
            throw new InvalidDataException("The examples archive is invalid or too large.");
        archive=new ZipArchive(source,ZipArchiveMode.Read,leaveOpen:true);
        try
        {
            if(archive.Entries.Count is <2 or >MaxEntries+1)throw new InvalidDataException("Unexpected archive entry count.");
            scenes=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
            ZipArchiveEntry? manifest=null;
            long totalExpanded=0;
            foreach(var entry in archive.Entries)
            {
                totalExpanded+=entry.Length;
                if(totalExpanded>120L*1024*1024)throw new InvalidDataException("Examples archive exceeds its expanded size limit.");
                if(entry.FullName=="manifest.json")
                {
                    if(manifest is not null)throw new InvalidDataException("The example manifest is duplicated.");
                    manifest=entry;continue;
                }
                var path=entry.FullName;
                if(!ScenePath.IsMatch(path)||entry.Length is <1 or >MaxScene||!scenes.TryAdd(path,entry))
                    throw new InvalidDataException("The pack contains an unexpected or duplicated archive file.");
            }
            using var json=JsonDocument.Parse(ReadEntry(manifest??throw new InvalidDataException("The pack has no manifest."),MaxManifest),
                new JsonDocumentOptions{MaxDepth=8});
            var root=json.RootElement;
            GuardJson(root);
            var list=root.ValueKind==JsonValueKind.Array?root:root.GetProperty("examples");
            var rows=new List<ExampleEntry>();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            var paths=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in list.EnumerateArray())
            {
                if(rows.Count>=MaxEntries)throw new InvalidDataException("Too many examples.");
                string id=Field(item,"id",80), title=Field(item,"title",120),
                    category=Field(item,"category",64),description=Field(item,"description",1200),path=Field(item,"path",200);
                string hash=Field(item,"sha256",64);
                if(!IdFormat.IsMatch(id)||!ScenePath.IsMatch(path)||!paths.Add(path)||!ids.Add(id)||!scenes.ContainsKey(path)||
                   !HashFormat.IsMatch(hash))
                    throw new InvalidDataException("An example entry has an invalid ID, path, checksum, or duplicate.");
                rows.Add(new(id,title,category,description,path,hash));
            }
            if(rows.Count!=scenes.Count||(requiredCount is int expected&&rows.Count!=expected))
                throw new InvalidDataException("The pack manifest and scene files do not match.");
            Entries=rows.AsReadOnly();
        }
        catch { archive.Dispose();throw; }
    }

    internal static ExampleCatalog OpenEmbedded(Assembly? assembly=null)
    {
        var stream=(assembly??typeof(ExampleCatalog).Assembly).GetManifestResourceStream(ResourceName) ??
                   throw new FileNotFoundException("The examples pack is missing from this installation.");
        return Open(stream,MaxEntries);
    }
    // Owns the supplied stream even on validation failure.
    internal static ExampleCatalog Open(Stream stream,int? requiredCount=null)
    {
        try{return new ExampleCatalog(stream,requiredCount);}
        catch{stream.Dispose();throw;}
    }

    internal SceneDocument Load(ExampleEntry entry)
    {
        if(!Entries.Contains(entry)||!scenes.TryGetValue(entry.Path,out var zipEntry))
            throw new InvalidDataException("Select a known example.");
        var bytes=ReadEntry(zipEntry,MaxScene);
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes),Convert.FromHexString(entry.Sha256)))
            throw new InvalidDataException("This example's checksum does not match.");
        var bom=bytes.AsSpan().StartsWith(new byte[]{0xEF,0xBB,0xBF})?3:0;
        using var json=JsonDocument.Parse(bytes.AsMemory(bom),new JsonDocumentOptions{MaxDepth=12});
        var root=json.RootElement;
        GuardJson(root);
        if(root.ValueKind!=JsonValueKind.Object||!root.EnumerateObject().Any(p=>p.Name.Equals("Version",StringComparison.OrdinalIgnoreCase))||
           !root.EnumerateObject().Any(p=>p.Name.Equals("Entities",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The example is not a scene document.");
        var scene=root.Deserialize<SceneDocument>(SceneOptions)??throw new InvalidDataException("The example scene is empty.");
        Scenes.Validate(scene);
        return scene;
    }

    private static string Field(JsonElement item,string key,int limit)
    {
        if(!item.TryGetProperty(key,out var field)||field.ValueKind!=JsonValueKind.String||
           field.GetString() is not { } value||string.IsNullOrWhiteSpace(value)||value.Length>limit||
           value.Any(c=>char.IsControl(c)&&c is not '\n' and not '\r' and not '\t'))
            throw new InvalidDataException("Invalid example metadata.");
        return value;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry,int maximum)
    {
        if(entry.Length is <1||entry.Length>maximum)throw new InvalidDataException("An example file exceeds its read limit.");
        using var stream=entry.Open();
        var bytes=new byte[(int)entry.Length];
        stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("The archive entry length does not match.");
        return bytes;
    }

    private static void GuardJson(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var property in value.EnumerateObject())
            {
                if(!names.Add(property.Name))throw new InvalidDataException("An example JSON object repeats a field.");
                GuardJson(property.Value);
            }
        }
        else if(value.ValueKind==JsonValueKind.Array)
            foreach(var child in value.EnumerateArray())GuardJson(child);
    }
    public void Dispose(){archive.Dispose();input.Dispose();}
}
