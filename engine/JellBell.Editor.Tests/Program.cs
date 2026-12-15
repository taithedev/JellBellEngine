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
  Console.WriteLine("Scene persistence, reversible Play, real player movement, blockers and collectible win passed.");
}finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
