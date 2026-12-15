using System.Text.Json;
using JellBell.Editor;
using JellBell.HubCore;

internal static class ProjectTemplateChecks
{
    internal static void Run(string testRoot)
    {
        var projects=Directory.CreateDirectory(Path.Combine(testRoot,"Template Projects")).FullName;
        var installers=Directory.CreateDirectory(Path.Combine(testRoot,"SDK Editors")).FullName;
        string fakeExe=Path.Combine(installers,Projects.EditorName);
        File.WriteAllText(fakeExe,"nonexecuted fixture used only for path checks");
        var supported=new EditorChoice("0.6.0",fakeExe,"Registered",true);
        var old=supported with { Version="0.1.0" };
        var ids=new HashSet<Guid>();
        var entityIds=new HashSet<Guid>();
        var all=ProjectTemplates.All;
        Check(all.Count==4 && all.Select(x=>x.Id).Distinct().Count()==4,"catalog contains four distinct templates");
        LocalProject? component=null;
        foreach(var template in all)
        {
            var picked=template.Id=="component-playground"?supported:old;
            var project=Projects.Create(projects,template.Name,template.Id,picked);
            Check(ids.Add(project.Info.Id),"unique project identifiers");
            Check(project.Info.EditorVersion==picked.Version && project.Info.TemplateId==template.Id,"chosen editor and template metadata");
            Check(Projects.Open(project.Directory).Info==project.Info,"new project reopen compatibility");
            foreach(var folder in new[] {"Assets","Scenes","Scripts","Packages","ProjectSettings","Builds"})
                Check(Directory.Exists(Path.Combine(project.Directory,folder)),"scaffold "+folder+" folder");
            var path=Path.Combine(project.Directory,ProjectTemplates.SceneFile);
            var scene=Scenes.ImportFile(path); Scenes.Validate(Scenes.Load(project.Directory));
            Check(scene.Entities.Count(e=>e.Player)==1 && scene.Entities.Any(e=>e.Shape=="Plane"),"real editor loads template scene with player and plane");
            foreach(var entity in scene.Entities) Check(entityIds.Add(entity.Id),"unique scene entity identifiers");
            switch(template.Id)
            {
                case "blank-3d":
                    Check(scene.Entities.Count==2 && scene.Entities.All(e=>!Behaviors.IsGoal(e)),"minimal blank contains floor and movable player");
                    break;
                case "top-down":
                    Check(scene.Entities.Count(e=>e.Solid)==4 && scene.Entities.All(e=>!Behaviors.IsGoal(e)),"top-down layout guides navigation");
                    break;
                case "beacon-arena":
                    Check(scene.Entities.Count(Behaviors.IsGoal)==3 && scene.Entities.Count(e=>e.Solid)>=3,"arena is a real collectible map");
                    break;
                case "component-playground":
                    component=project;
                    Check(scene.Entities.SelectMany(e=>e.Components).Select(c=>c.Kind).Distinct().Count()==4
                        && scene.Entities.Count(Behaviors.IsGoal)==2,"playground has all four live behavior models");
                    break;
            }
            if (template.Id!="component-playground")
            {
                using var data=JsonDocument.Parse(File.ReadAllText(path));
                Check(data.RootElement.GetProperty("Entities").EnumerateArray().All(e=>!e.TryGetProperty("Components",out _)),
                    "older templates omit new component metadata");
            }
            var start=Projects.EditorStartInfo(project,picked.Executable);
            Check(start.ArgumentList.SequenceEqual(new[]{"--project",project.Directory}) && !start.UseShellExecute,"launch contract uses fully scoped project path");
            Expect<IOException>(()=>Projects.Create(projects,template.Name,template.Id,picked));
            Check(Scenes.Load(project.Directory).Entities.Count==scene.Entities.Count,"duplicate create did not touch the original");
        }
        if(component is null)throw new InvalidOperationException();
        string componentId=component.Info.TemplateId!;
        string original=File.ReadAllText(Path.Combine(component.Directory,Projects.MetadataFile));
        Expect<ArgumentException>(()=>Projects.Create(projects,"Old Editor",componentId,old));
        Expect<ArgumentException>(()=>Projects.Create(projects,"Unknown Template","../../escape",supported));
        Expect<IOException>(()=>Projects.Create(projects,"Stale Installed Choice","blank-3d",supported with { Executable=Path.Combine(installers,"missing",Projects.EditorName) }));
        Expect<ArgumentException>(()=>Projects.SetEditorVersion(component,"0.5.0"));
        Check(File.ReadAllText(Path.Combine(component.Directory,Projects.MetadataFile))==original,"incompatible pin never overwrites project metadata");
        var automatic=Projects.SetEditorVersion(component,null);
        var oldOnly=new HubState([],null,null,null,[new("0.1.0",fakeExe)]);
        Expect<FileNotFoundException>(()=>EditorVersions.Resolve(automatic,oldOnly,installers,"0.6.0"));
        var latest=new HubState([],null,null,null,[new("0.6.0",fakeExe)]);
        Check(EditorVersions.Resolve(automatic,latest,installers,"0.6.0").Version=="0.6.0","adequate editor resolves after default restore");
        Check(!Directory.EnumerateDirectories(projects,".jellbell-new-*").Any(),"no unfinished staged projects");
        var legacy=Projects.Create(projects,"Legacy Workflow");
        Check(legacy.Info.TemplateId is null && legacy.Info.EditorVersion is null,"legacy creation metadata preserved");
        Console.WriteLine("All four new-project templates scaffold atomically and load in the native editor scene parser; compatibility and no-overwrite checks passed.");
    }

    private static void Expect<T>(Action action) where T:Exception
    {
        try { action(); }
        catch(T) { return; }
        throw new Exception("Expected "+typeof(T).Name);
    }

    private static void Check(bool passed,string reason) { if(!passed)throw new Exception("Project template checks: "+reason); }
}
