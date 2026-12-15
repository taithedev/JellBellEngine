using System.Globalization;
using System.IO;
using System.Text.Json;

namespace JellBell.Editor;
public sealed class SceneDocument
{
    public int Version { get; set; } = 1;
    public List<Entity> Entities { get; set; } = [];
}
public sealed class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Cube";
    public string Shape { get; set; } = "Cube";
    public string Color { get; set; } = "#8B83FA";
    public double X { get; set; }
    public double Y { get; set; } = .5;
    public double Z { get; set; }
    public double Scale { get; set; } = 1;
    public double Rotation { get; set; }
    public bool Spin { get; set; }
    public bool Gravity { get; set; }
    public bool Player { get; set; }
    public bool Goal { get; set; }
    public bool Solid { get; set; }
    public List<BehaviorComponent> Components { get; set; } = [];
}
public static class Scenes
{
    public const string FileName = "scene.jellbell.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static bool Shapes(string shape) => shape is "Cube" or "Plane" or "Pyramid";
    public static bool ColorValid(string color) => color is {Length:7} && color[0]=='#' &&
       uint.TryParse(color.AsSpan(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out _);
    public static SceneDocument Demo() => new() { Entities = [
        new(){Name="Ground",Shape="Plane",X=0,Y=-.07,Z=0,Color="#39435A",Scale=8},
        new(){Name="Jell Cube",X=-1.4,Y=.5,Z=0,Color="#8B83FA",Spin=true,Player=true},
        new(){Name="Bell Pyramid",Shape="Pyramid",X=1.4,Y=2.7,Z=-.4,Color="#FFB07B",Gravity=true},
        new(){Name="Mint Beacon",X=.4,Y=.4,Z=1.6,Color="#72DABD",Scale=.8,Goal=true},
        new(){Name="Sun Beacon",X=2.9,Y=.35,Z=-2,Color="#FCCF6C",Scale=.7,Goal=true},
        new(){Name="Blue Beacon",X=-2.7,Y=.35,Z=-2,Color="#73B8FF",Scale=.7,Goal=true},
        new(){Name="Stone Barrier",X=.5,Y=.65,Z=-.6,Color="#AF9DCE",Scale=1.3,Solid=true}
    ] };
    public static SceneDocument Clone(SceneDocument scene) =>
        JsonSerializer.Deserialize<SceneDocument>(JsonSerializer.Serialize(scene,Json),Json)!;
    public static void Validate(SceneDocument scene)
    {
        if(scene.Version!=1 || scene.Entities is null || scene.Entities.Count>1024) throw new InvalidDataException("Unsupported or oversized scene.");
        var ids=new HashSet<Guid>();
        var players=0;
        foreach(var e in scene.Entities)
        {
            if(e is null || e.Id==Guid.Empty || !ids.Add(e.Id) || string.IsNullOrWhiteSpace(e.Name) || e.Name.Length>100 ||
                !Shapes(e.Shape) || !ColorValid(e.Color) || e.Scale<=0 || e.Scale>512 ||
                !double.IsFinite(e.Scale) || !double.IsFinite(e.X) || !double.IsFinite(e.Y) || !double.IsFinite(e.Z) || !double.IsFinite(e.Rotation) ||
                Math.Abs(e.X)>100000 || Math.Abs(e.Y)>100000 || Math.Abs(e.Z)>100000)
                throw new InvalidDataException("Scene has an invalid entity. Expected unique IDs, supported shape/color and finite transforms.");
            if ((e.Player?1:0)+(e.Goal?1:0)+(e.Solid?1:0)>1 || ((e.Player||e.Goal||e.Solid)&&e.Shape=="Plane") || (e.Player&&++players>1))
                throw new InvalidDataException("Use at most one player, one gameplay role per object, and no gameplay roles on planes.");
            Behaviors.Validate(e);
        }
    }
    public static SceneDocument Load(string folder)
    {
        var path=Path.Combine(folder,FileName);
        if(!File.Exists(path)) return Demo();
        if(new FileInfo(path).Length>4_000_000) throw new InvalidDataException("Scene file exceeds 4 MB.");
        var scene=JsonSerializer.Deserialize<SceneDocument>(File.ReadAllText(path),Json) ?? throw new InvalidDataException("Scene is empty.");
        Validate(scene); return scene;
    }
    public static SceneDocument ImportFile(string path)
    {
        if(!string.Equals(Path.GetExtension(path),".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select a scene JSON file.");
        const int FileLimit=4_000_000;
        using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 or >FileLimit)throw new InvalidDataException("Scene JSON must be between 1 byte and 4 MB.");
        var bytes=new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("The scene changed while it was being read; try again.");
        var bom=bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF?3:0;
        using var document=JsonDocument.Parse(bytes.AsMemory(bom),new JsonDocumentOptions{MaxDepth=12});
        var root=document.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("A scene must be a JSON object.");
        RejectDuplicateKeys(root);
        var properties=root.EnumerateObject().Select(p=>p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!properties.Contains("Version")||!properties.Contains("Entities"))
            throw new InvalidDataException("Scene JSON requires Version and Entities fields.");
        var options=new JsonSerializerOptions(Json){MaxDepth=12,PropertyNameCaseInsensitive=true,
            UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
        var scene=root.Deserialize<SceneDocument>(options)??throw new InvalidDataException("Scene is empty.");
        Validate(scene);
        return scene;
    }
    static void RejectDuplicateKeys(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var prop in value.EnumerateObject())
            {
                if(!keys.Add(prop.Name))throw new InvalidDataException("Scene JSON repeats a field.");
                RejectDuplicateKeys(prop.Value);
            }
        }
        else if(value.ValueKind==JsonValueKind.Array)
            foreach(var element in value.EnumerateArray())RejectDuplicateKeys(element);
    }
    public static void Save(string folder,SceneDocument scene)
    {
        Validate(scene);
        Directory.CreateDirectory(folder);
        var target=Path.Combine(folder,FileName);
        var temp=Path.Combine(folder,$".{Guid.NewGuid():N}.jellbell.tmp");
        try { File.WriteAllText(temp,JsonSerializer.Serialize(scene,Json));File.Move(temp,target,true); }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    public static void Tick(Entity e, double dt, Dictionary<Guid,double> velocities)
    {
        if(dt<=0 || dt>.1 || !double.IsFinite(dt)) return;
        if(e.Spin&&!Behaviors.HasSpin(e))e.Rotation=(e.Rotation+60*dt)%360;
        if(e.Gravity && e.Shape!="Plane")
        {
            var speed=velocities.GetValueOrDefault(e.Id)-9.81*dt;
            var floor=e.Scale*.5;
            e.Y=Math.Max(floor,e.Y+speed*dt);
            velocities[e.Id]=e.Y<=floor?0:speed;
        }
    }
}
