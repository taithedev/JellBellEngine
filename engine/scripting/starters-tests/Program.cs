using System.Security.Cryptography;
using JellBell.Editor;
using JellBell.Scripting;

void Check(bool value,string label)
{
    if(!value)throw new Exception(label);
    Console.WriteLine("PASS "+label);
}
var sdk=args.Length==1?Path.GetFullPath(args[0]):throw new Exception("Pass the official dotnet host's path.");
Check(StarterScriptsCatalog.All.Count==10,"ten example scripts");
Check(StarterScriptsCatalog.All.Select(x=>x.Id).Distinct().Count()==10,"ids unique");
var demo=Scenes.Demo();
foreach(var starter in StarterScriptsCatalog.For(StarterScriptLanguage.Lua))
{
    var scene=Scenes.Clone(demo);
    var before=scene.Entities.Select(x=>(x.Id,x.X,x.Y,x.Z,x.Rotation,x.Color)).ToArray();
    var hooks=new LuaGameHooks(starter.Source);
    hooks.Start(scene);
    for(int i=0;i<6;i++)hooks.Tick(scene,.05);
    Check(hooks.Error is null,starter.Id+" ran through real Lua game hooks: "+hooks.Error);
    Check(!before.SequenceEqual(scene.Entities.Select(x=>(x.Id,x.X,x.Y,x.Z,x.Rotation,x.Color))),starter.Id+" changed scene");
    Scenes.Validate(scene);
}
var scratch=Directory.CreateTempSubdirectory("JellBell-Starters-");
try
{
    var scripts=scratch.CreateSubdirectory("Scripts");
    foreach(var starter in StarterScriptsCatalog.For(StarterScriptLanguage.CSharp))
    {
        var scene=Scenes.Clone(demo);
        var file=Path.Combine(scripts.FullName,starter.FileName);
        await File.WriteAllTextAsync(file,starter.Source);
        var review=await TrustedCSharpRunner.CaptureSourceAsync(sdk,scratch.FullName,file);
        var result=await TrustedCSharpRunner.RunAsync(sdk,scratch.FullName,file,review.Sha256);
        var commands=ScriptSceneCommands.Parse(result);
        var applied=ApplyScriptScene.Build(scene,commands);
        Scenes.Validate(applied);
        Check(commands.Count switch
        {
            5=>starter.Id=="cs-platform-row"&&applied.Entities.Count==scene.Entities.Count+5,
            6=>starter.Id=="cs-blocker-lanes"&&applied.Entities.Count==scene.Entities.Count+6,
            3=>starter.Id=="cs-route-markers"?applied.Entities.Count==scene.Entities.Count+3:
                starter.Id=="cs-edit-object"&&applied.Entities.Single(x=>x.Name=="Stone Barrier").Rotation==45,
            _=>false
        },starter.Id+" compiled, produced validated stdout commands and applied");
    }
}
finally{scratch.Delete(true);}
