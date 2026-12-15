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
