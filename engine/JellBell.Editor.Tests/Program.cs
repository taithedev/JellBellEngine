using JellBell.Editor;
static void Check(bool condition,string fact){if(!condition)throw new Exception(fact);}
var folder=Path.Combine(Path.GetTempPath(),"jellbell-test-"+Guid.NewGuid().ToString("N"));
try{
  var scene=Scenes.Demo();Scenes.Validate(scene);
  Check(scene.Entities.Count==7,"Demo fixture");
  Scenes.Save(folder,scene);
  var once=Scenes.Load(folder);Check(once.Entities[2].Id==scene.Entities[2].Id,"ID persistence");
  once.Entities[0].Name="new ground";Scenes.Save(folder,once);
  Check(Scenes.Load(folder).Entities[0].Name=="new ground","Round trip modification");
  var run=Scenes.Clone(scene);var velocities=new Dictionary<Guid,double>();
  for(var i=0;i<240;i++)foreach(var item in run.Entities)Scenes.Tick(item,1d/60,velocities);
  Check(Math.Abs(run.Entities[2].Y-.5)<.001 && scene.Entities[2].Y==2.7,"Gravity settles only in play copy");
  Check(run.Entities[1].Rotation>230 && scene.Entities[1].Rotation==0,"Spin leaves edit copy intact");
  run.Entities[1].X=double.NaN;
  try{Scenes.Save(folder,run);throw new Exception("Accepted invalid transform");}
  catch(InvalidDataException){}
  Check(Scenes.Load(folder).Entities[0].Name=="new ground","Failed save preserved good scene");
  var arena=new SceneDocument{Entities=[
     new(){Name="Floor",Shape="Plane",Scale=8},
     new(){Name="Player",Player=true},
     new(){Name="Goal",Goal=true,X=2,Z=2,Scale=.35},
     new(){Name="Wall",Solid=true,X=1.3,Z=0,Scale=1}
  ]};
  var game=new GameSession(arena);
  for(int i=0;i<80;i++)game.Step(1d/60,1,0);
  Check(game.Scene.Entities[1].X<=.3,"Solids block player");
  for(int i=0;i<35;i++)game.Step(1d/60,0,1);
  for(int i=0;i<40;i++)game.Step(1d/60,1,0);
  Check(game.Won&&game.Collected.Count==1,"Movement and collectible win");
  Check(arena.Entities[1].X==0&&arena.Entities[2].Goal,"Original game scene unchanged");
  Check(Scenes.Load(folder).Entities[1].Player,"Player role persists through scene JSON");
  var edits=new SceneHistory();
  var draft=Scenes.Demo();
  var selected=draft.Entities[1].Id;
  var clone=SceneHistory.Duplicate(draft.Entities[1]);
  Check(selected!=clone.Id&&!clone.Player&&clone.Color==draft.Entities[1].Color,"Duplicate identity and single-player invariant");
  edits.Record(draft,selected);draft.Entities.Insert(2,clone);Scenes.Validate(draft);
  Check(edits.IsDirty&&edits.CanUndo&&!edits.CanRedo,"New edit history");
  edits.MarkSaved();Check(!edits.IsDirty,"Saved revision clean");
  var prior=edits.Undo(draft,clone.Id)!;
  Check(prior.Selection==selected&&prior.Scene.Entities.Count+1==draft.Entities.Count&&edits.IsDirty,"Undo duplicate and restore selection");
  var again=edits.Redo(prior.Scene,prior.Selection)!;
  Check(again.Selection==clone.Id&&again.Scene.Entities.Count==draft.Entities.Count&&!edits.IsDirty,"Redo reaches saved revision");
  var beforeBranch=edits.Undo(again.Scene,again.Selection)!;
  edits.Record(beforeBranch.Scene,beforeBranch.Selection);Check(!edits.CanRedo&&edits.IsDirty,"New branch clears redo");
  for(int i=0;i<60;i++)edits.Record(beforeBranch.Scene,beforeBranch.Selection);
  int retained=0;
  while(edits.Undo(beforeBranch.Scene,beforeBranch.Selection) is not null)retained++;
  Check(retained==48,"Undo memory is bounded");
  edits.Reset();Check(!edits.CanUndo&&!edits.CanRedo&&!edits.IsDirty,"New project resets history");
  var template=Path.Combine(folder,"kit.scene.json");
  File.WriteAllText(template,"{\"version\":1,\"entities\":[{\"name\":\"Shop Beacon\",\"shape\":\"Pyramid\",\"color\":\"#AA8811\",\"goal\":true}]}");
  var imported=Scenes.ImportFile(template);
  Check(imported.Entities.Count==1&&imported.Entities[0].Goal&&imported.Entities[0].Name=="Shop Beacon","Store template JSON imports");
  var importHistory=new SceneHistory();
  var originalScene=Scenes.Load(folder);
  importHistory.Record(originalScene,originalScene.Entities[0].Id);
  Check(importHistory.Undo(imported,null)!.Scene.Entities.Count==originalScene.Entities.Count,"Import undo retains original");
  Check(Scenes.Load(folder).Entities[0].Name=="new ground","Import does not write active project");
  foreach(var bad in new[]{"{\"version\":1,\"entities\":[],\"script\":\"ignore\"}","{\"version\":1,\"Version\":1,\"entities\":[]}","{}"})
  {
      File.WriteAllText(template,bad);
      try{Scenes.ImportFile(template);throw new Exception("Imported unsupported JSON");}
      catch(Exception error) when (error is InvalidDataException or System.Text.Json.JsonException){}
  }
  File.WriteAllBytes(template,new byte[4_000_001]);
  try{Scenes.ImportFile(template);throw new Exception("Imported oversized file");}
  catch(InvalidDataException){}
  var drag=TopMove.Project(1,2,80,-40,10,800,false);
  Check(Math.Abs(drag.X-2)<.0001&&Math.Abs(drag.Z-1.5)<.0001,"Top drag projects DIPs into X/Z world coordinates");
  Check(TopMove.Project(.1,-.1,18,-18,10,800,true)==(.25,-.25),"Shift snaps absolute positions to quarter units");
  Check(TopMove.Project(.1,-.1,1,-1,10,800,true)==(.1,-.1),"Click jitter does not snap or move");
  Check(TopMove.Project(7,8,40,20,10,0,false)==(7d,8d),"Invalid viewport cannot move scene");
  Check(TopMove.Project(99999,-99999,100,-100,40,100,false)==(100000d,-100000d),"Motion clamps to scene validator bounds");
  var dragBefore=Scenes.Demo();var dragAfter=Scenes.Clone(dragBefore);var moved=dragAfter.Entities[1];
  (moved.X,moved.Z)=drag;
  var dragJournal=new SceneHistory();dragJournal.Record(dragBefore,moved.Id);
  var restored=dragJournal.Undo(dragAfter,moved.Id)!;
  Check(restored.Scene.Entities[1].X==dragBefore.Entities[1].X&&!dragJournal.CanUndo,"A drag uses a single undo entry");
  Console.WriteLine("Scene persistence, reversible Play, real player movement, blockers and collectible win passed.");
}finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}

if(Environment.GetEnvironmentVariable("JELLBELL_STARTER_TEST_DIR") is { Length: > 0 } templates)
{
    var paths=Directory.GetFiles(templates,"*.json");
    if(paths.Length!=3)throw new Exception("Expected three published starter scenes");
    foreach(var template in paths)
    {
        var scene=Scenes.ImportFile(template);
        if(scene.Entities.Count(x=>x.Player)!=1||scene.Entities.Count(x=>x.Goal)<3)throw new Exception("Not playable: "+template);
    }
    Console.WriteLine("All three published starter scenes passed strict native import.");
}

var settingsDir=Directory.CreateTempSubdirectory("jellbell-settings-test-").FullName;
try
{
    var config=new GameSettings("Test arena",1280,720,6.5);
    config.Save(settingsDir);
    if(GameSettings.Load(settingsDir)!=config)throw new Exception("Game settings roundtrip failed");
    try { new GameSettings("bad",400,200,double.NaN).Validate();throw new Exception("Invalid settings accepted"); }
    catch(InvalidDataException){}
    var empty=new SceneDocument {Entities=[new Entity { Name="Test mover",Player=true }]};
    var slow=new GameSession(empty,new GameSettings(PlayerSpeed:1));
    var fast=new GameSession(empty,config);
    slow.Step(.05,1,0);fast.Step(.05,1,0);
    if(fast.Scene.Entities.Single().X<=slow.Scene.Entities.Single().X)throw new Exception("Movement speed setting not applied");
    Console.WriteLine("Game settings persistence, validation, and movement speed passed.");
}
finally { Directory.Delete(settingsDir,true); }

var browserDir=Path.Combine(Path.GetTempPath(),"jellbell-browser-"+Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(Path.Combine(browserDir,"Packages","starter","1.0"));
    Directory.CreateDirectory(Path.Combine(browserDir,"Assets"));
    Directory.CreateDirectory(Path.Combine(browserDir,"Private"));
    File.WriteAllText(Path.Combine(browserDir,"private-session.json"),"{}");
    var packageRel=Path.Combine("Packages","starter","1.0");
    var sceneRelative=Path.Combine(packageRel,"starter.scene.json");
    File.WriteAllText(Path.Combine(browserDir,sceneRelative),"{\"version\":1,\"entities\":[]}");
    var roots=ProjectFiles.List(browserDir,"").Entries;
    if(roots.Count!=2||roots.Any(e=>!e.Folder))throw new Exception("Project roots exposed unexpected files");
    var entries=ProjectFiles.List(browserDir,packageRel).Entries;
    if(entries.Count!=1||!entries[0].SceneJson||entries[0].RelativePath!=sceneRelative)throw new Exception("Project listing did not find scene");
    if(Scenes.ImportFile(ProjectFiles.ScenePath(browserDir,sceneRelative)).Entities.Count!=0)throw new Exception("Project scene path invalid");
    foreach(var reject in new[]{"private-session.json",Path.Combine("..","anything.json"),Path.Combine("Packages","..","private-session.json"),Path.Combine(browserDir,sceneRelative)})
    {
        try{ProjectFiles.ScenePath(browserDir,reject);throw new Exception("Unsafe project path accepted");}
        catch(InvalidDataException){}
    }
    for(int i=0;i<401;i++)File.WriteAllText(Path.Combine(browserDir,"Assets",$"test-{i}.txt"),"");
    var capped=ProjectFiles.List(browserDir,"Assets");
    if(!capped.Limited||capped.Entries.Count!=400)throw new Exception("Project listing exceeded safe bound");
    Console.WriteLine("Project pane approved roots, path guards, template selection, and bounded enumeration passed.");
}
finally { Directory.Delete(browserDir,true); }

var luaProject=Directory.CreateTempSubdirectory("jellbell-lua-trusted-").FullName;
try
{
    var luaScripts=Directory.CreateDirectory(Path.Combine(luaProject,"Scripts")).FullName;
    var source=Path.Combine(luaScripts,"test.lua");
    File.WriteAllText(source,"function start()\nscene_color(scene_find('Actor'), 0, 0.5, 1)\nend\nfunction update(dt)\nscene_translate(scene_find('Actor'), dt, 0, 0)\nend");
    var scene=new SceneDocument{Entities=[new Entity{Name="Actor",Player=true}]};
    var script=new LuaGameHooks(ProjectLuaSource.ReadAuthored(luaProject,source));
    script.Start(scene);script.Tick(scene,.105);
    if(script.Error is not null||scene.Entities[0].Color!="#0080FF"||scene.Entities[0].X<=0)throw new Exception("Lua did not apply real game changes");
    var blocked=new LuaGameHooks("function start()\nscene_translate(scene_find('Actor'), 1, 0, 0)\nscene_rotate(scene_find('Actor'), 10, 0, 0)\nend");
    var before=scene.Entities[0].X;blocked.Start(scene);
    if(blocked.Error is null||scene.Entities[0].X!=before)throw new Exception("Invalid script changes were partially applied");
    var noIo=new LuaGameHooks("function start()\nio.open('example.txt')\nend");
    noIo.Start(scene);
    if(noIo.Error is null)throw new Exception("Lua unexpectedly exposed filesystem I/O");
    var imported=Path.Combine(luaProject,"untrusted.lua");File.Copy(source,imported);
    try{ProjectLuaSource.ReadAuthored(luaProject,imported);throw new Exception("Outside Lua source was accepted");}
    catch(InvalidDataException){}
    Console.WriteLine("Real local Lua hooks, atomic rejection and source confinement passed.");
}
finally { Directory.Delete(luaProject,true); }

var createLuaRoot=Path.Combine(Path.GetTempPath(),"jellbell-create-lua-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(createLuaRoot);
try
{
    var script=ProjectLuaSource.CreateAuthored(createLuaRoot,"my-beacon.lua","function start() end\n");
    var relative=Path.GetRelativePath(createLuaRoot,script);
    Check(ProjectFiles.List(createLuaRoot,"").Entries.Any(e=>e.Folder&&e.RelativePath=="Scripts"),"Scripts visible in Project root");
    Check(ProjectFiles.List(createLuaRoot,"Scripts").Entries.Single().LuaSource,"Project recognizes locally authored Lua");
    Check(ProjectFiles.LuaPath(createLuaRoot,relative)==script,"Lua browser path confinement");
    try{ProjectLuaSource.CreateAuthored(createLuaRoot,"my-beacon","not the original");throw new Exception("Existing script overwritten");}
    catch(IOException){}
    Check(ProjectLuaSource.ReadAuthored(createLuaRoot,script)=="function start() end\n","Existing Lua source unchanged");
    foreach(var unsafeName in new[]{"../outside","CON","assets/other","hello.exe","foo:bar"})
    {
        try{ProjectLuaSource.CreateAuthored(createLuaRoot,unsafeName,"function start() end");throw new Exception("Accepted unsafe script name");}
        catch(InvalidDataException){}
    }
    Directory.CreateDirectory(Path.Combine(createLuaRoot,"Packages"));
    var fromStore=Path.Combine(createLuaRoot,"Packages","store.lua");
    File.WriteAllText(fromStore,"function start() end");
    Check(!ProjectFiles.List(createLuaRoot,"Packages").Entries.Single().LuaSource,"Store scripts never offered review-run");
    try{ProjectFiles.LuaPath(createLuaRoot,Path.Combine("Packages","store.lua"));throw new Exception("Package Lua approved");}
    catch(InvalidDataException){}
    Console.WriteLine("Lua authoring, no-overwrite, Scripts browser and explicit-play origin tests passed.");
}
finally{Directory.Delete(createLuaRoot,true);}

if(Environment.GetEnvironmentVariable("JELLBELL_EXAMPLES_ARCHIVE") is {Length:>0} exampleZip)
{
    using var library=ExampleCatalog.Open(File.OpenRead(exampleZip),1000);
    if(library.Entries.Select(x=>x.Category).Distinct().Count()!=25)
        throw new Exception("Expected 25 named example categories.");
    foreach(var entry in library.Entries)
    {
        var example=library.Load(entry);
        if(example.Entities.Count(x=>x.Player)!=1||example.Entities.Count(x=>x.Goal)<3)
            throw new Exception("Not a playable example: "+entry.Title);
        _=new GameSession(example);
    }
    Console.WriteLine("All 1,000 exact bundled examples loaded into the native gameplay path.");
}
var scripted=new SceneDocument {Entities=[new Entity{Name="Actor",Player=true}]};
var afterScript=ApplyScriptScene.Build(scripted,ScriptSceneCommands.Parse("""
    {"commands":[
      {"op":"translate","name":"Actor","x":0.5,"y":0,"z":1},
      {"op":"rotate","name":"Actor","degrees":45},
      {"op":"color","name":"Actor","color":"#4477DD"},
      {"op":"spawn","name":"Marker","shape":"Pyramid","x":2,"y":0.5,"z":3,"scale":1,"color":"#11CCDD"}]}
    """));
if(afterScript.Entities.Count!=2||afterScript.Entities[0].X!=.5||afterScript.Entities[0].Rotation!=45||
    afterScript.Entities[0].Color!="#4477DD"||scripted.Entities.Count!=1||scripted.Entities[0].X!=0)
    throw new Exception("C# commands did not form a single isolated scene operation.");
Console.WriteLine("C# result patches apply without mutating the source scene.");

BehaviorComponentsChecks.Run();

var workspace=Directory.CreateTempSubdirectory("jellbell-workspace-").FullName;
try
{
    File.WriteAllText(Path.Combine(workspace,"project.jellbell.json"),"""{"templateId":"top-down"}""");
    if(!ProjectWorkspace.UsesTopView(workspace))throw new Exception("Top-down template did not opt into its starting view.");
    var assets=ProjectWorkspace.AddFolder(workspace,"Assets","Models");
    if(!Directory.Exists(assets))throw new Exception("Project folder was not actually created.");
    try {ProjectWorkspace.AddFolder(workspace,"Assets","Models");throw new Exception("Existing folder was unexpectedly accepted.");}
    catch(IOException){}
    foreach(var area in new[]{"Packages","Assets/../Elsewhere","../Outside"})
    {
        try {ProjectWorkspace.AddFolder(workspace,area,"Stop");throw new Exception("Unsafe folder was accepted.");}
        catch(InvalidDataException){}
    }
    var path=ProjectWorkspace.SaveCopy(workspace,"Test Scene",Scenes.Demo());
    _=Scenes.ImportFile(path);
    if(File.Exists(Path.Combine(workspace,Scenes.FileName)))throw new Exception("Scene copies changed the active file.");
    Console.WriteLine("Template view, project folders, collision refusal, and non-destructive scene copies passed.");
}
finally{Directory.Delete(workspace,true);}
