using System.Text.Json;
using System.Text.Json.Serialization;

namespace JellBell.HubCore;

public sealed record ProjectTemplate(string Id,string Name,string Description,string MinimumEditorVersion)
{
    public override string ToString() => Name;
}

public static class ProjectTemplates
{
    public const string SceneFile = "scene.jellbell.json";

    public static IReadOnlyList<ProjectTemplate> All { get; } = Array.AsReadOnly(new ProjectTemplate[]
    {
        new("blank-3d","Blank 3D","Start with a floor and a controllable player. Build the rest yourself.","0.1.0"),
        new("top-down","Top-down","Try a small overhead navigation layout with lanes, walls, and landmarks.","0.1.0"),
        new("beacon-arena","Beacon Arena","Find and collect three beacons while navigating cover. A complete small game.","0.1.0"),
        new("component-playground","Component Playground","Try built-in Spin, Bob, Patrol, and PickUp behaviors in a playable scene.","0.6.0")
    });

    public static ProjectTemplate? Find(string? id) => All.FirstOrDefault(template => template.Id == id);

    public static bool IsCompatible(ProjectTemplate template,string? editorVersion) =>
        EditorVersions.IsVersion(editorVersion) && Version.TryParse(template.MinimumEditorVersion,out var minimum) && Version.Parse(editorVersion!) >= minimum;

    internal static void WriteScene(string directory,ProjectTemplate template)
    {
        // Fixed built-in scene descriptions only. No downloaded files, commands, or arbitrary paths.
        var entities=template.Id switch
        {
            "blank-3d" => Blank(),
            "top-down" => TopDown(),
            "beacon-arena" => Arena(),
            "component-playground" => Playground(),
            _ => throw new ArgumentException("This project template is not installed.",nameof(template))
        };
        using var stream=new FileStream(Path.Combine(directory,SceneFile),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        // The editor's native scene format is PascalCase, unlike Hub project metadata.
        JsonSerializer.Serialize(stream,new StarterScene(1,entities),new JsonSerializerOptions { WriteIndented=true });
        stream.Flush(flushToDisk:true);
    }

    private static StarterEntity[] Blank() =>
        [Floor(12,"#334051"),Player(0,0)];

    private static StarterEntity[] TopDown() =>
        [Floor(14,"#283543"),Player(-4.7,4.9),
         Solid("North Lane Divider",-3.0,-1.7,1.3),Solid("Crossing Wall",0,-1.7,1.3),
         Solid("South Lane Divider",3.0,1.3,1.3),Solid("Central Barrier",0,1.3,1.3),
         new("Blue Landmark","Pyramid","#58B5ED",-4.9,.65,-4.9,1.3),
         new("Orange Landmark","Pyramid","#FFAF72",4.9,.65,-4.9,1.3),
         new("Finish Pad","Cube","#6EDBB3",4.9,.08,4.9,.8)];

    private static StarterEntity[] Arena() =>
        [Floor(14,"#35304D"),Player(0,5.1),
         Solid("Center Cover",0,0,2.3),Solid("West Cover",-3.0,.9,1.35),Solid("East Cover",3.0,.9,1.35),
         Goal("Mint Beacon",-4.6,-2.2,"#6EF0BC"),
         Goal("Sky Beacon",4.6,-2.2,"#71CFFF"),
         Goal("Gold Beacon",0,-5,"#FFC86F")];

    private static StarterEntity[] Playground() =>
        [Floor(15,"#302B42"),Player(0,5.25),
         new("Spin Totem","Pyramid","#AC99FF",-4.2,.7,1.4,1.4,
            Components:[new("Spin",Speed:90)]),
         new("Bobbing Beacon","Pyramid","#64EDCD",-4.2,.65,-3.75,.75,Goal:true,
            Components:[new("Bob",Amplitude:.25,Period:2)]),
         new("Moving Wall","Cube","#FF9378",-2,.65,0,1.3,Solid:true,
            Components:[new("Patrol",Period:4,OffsetX:4)]),
         new("Wide Pickup","Pyramid","#FFD56F",4.0,.4,-3.75,.7,
            Components:[new("PickUp",Radius:2.4)]),
         new("Combined Behaviors","Cube","#72C6FF",4.4,.65,1.2,1.0,
            Components:[new("Spin",Speed:-75),new("Bob",Amplitude:.3,Period:2.6)])];

    private static StarterEntity Floor(double scale,string color)=>new("Ground","Plane",color,0,-.07,0,scale);
    private static StarterEntity Player(double x,double z)=>new("Player","Cube","#A295FF",x,.5,z,1,Player:true);
    private static StarterEntity Solid(string name,double x,double z,double scale)=>new(name,"Cube","#7A829C",x,scale*.5,z,scale,Solid:true);
    private static StarterEntity Goal(string name,double x,double z,string color)=>new(name,"Pyramid",color,x,.4,z,.8,Goal:true,Spin:true);

    private sealed record StarterScene(int Version,StarterEntity[] Entities);

    private sealed record StarterEntity(string Name,string Shape,string Color,double X,double Y,double Z,double Scale,
        bool Player=false,bool Goal=false,bool Solid=false,bool Spin=false,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] StarterComponent[]? Components=null)
    {
        public Guid Id { get; }=Guid.NewGuid();
    }

    private sealed record StarterComponent(string Kind,double Speed=0,double Amplitude=0,double Period=0,
        double OffsetX=0,double OffsetZ=0,double Radius=0);
}
