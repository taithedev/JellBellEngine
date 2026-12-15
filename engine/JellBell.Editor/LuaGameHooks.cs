using System.Globalization;
using JellBell.Scripting;

namespace JellBell.Editor;

internal sealed class LuaGameHooks(string trustedLocalSource)
{
    private sealed record Pose(double X,double Y,double Z,double Yaw,string Color);
    private double waiting;
    internal string? Error { get; private set; }
    internal void Start(SceneDocument scene) => Run(scene,LuaPhase.Start,0);
    internal void Tick(SceneDocument scene,double dt)
    {
        if(Error is not null||!double.IsFinite(dt)||dt<=0)return;
        waiting+=dt;
        if(waiting<.1)return;
        var elapsed=Math.Min(.25,waiting);waiting=0;
        Run(scene,LuaPhase.Update,elapsed);
    }

    private void Run(SceneDocument scene,LuaPhase phase,double seconds)
    {
        if(Error is not null)return;
        var targets=scene.Entities.ToDictionary(e=>e.Id.ToString(),StringComparer.Ordinal);
        var entities=targets.Select(x=>new LuaEntity(x.Key,x.Value.Name)).ToArray();
        var result=LuaSceneScript.Run(trustedLocalSource,LuaScriptOrigin.LocalAuthored,true,phase,entities,seconds);
        if(!result.Success){Error=result.Error??"Script rejected.";return;}
        var planned=new Dictionary<string,Pose>(StringComparer.Ordinal);
        foreach(var command in result.Commands)
        {
            if(!targets.TryGetValue(command.EntityId,out var entity)){Error="Lua named an unknown scene object.";return;}
            var state=planned.GetValueOrDefault(command.EntityId)??new Pose(entity.X,entity.Y,entity.Z,entity.Rotation,entity.Color);
            switch(command.Kind)
            {
                case LuaCommandKind.Translate:
                    state=state with { X=state.X+command.X,Y=state.Y+command.Y,Z=state.Z+command.Z };
                    if(!Inside(state.X)||!Inside(state.Y)||!Inside(state.Z)){Error="Lua tried to move an object outside scene bounds.";return;}
                    break;
                case LuaCommandKind.Rotate when command.X==0&&command.Z==0:
                    state=state with { Yaw=(state.Yaw+command.Y)%360 };
                    break;
                case LuaCommandKind.Color:
                    state=state with { Color="#"+Channel(command.X)+Channel(command.Y)+Channel(command.Z) };
                    break;
                default:
                    Error="Lua rotation supports only the Y axis in this version.";return;
            }
            planned[command.EntityId]=state;
        }
        // Apply the whole validated batch or none of it.
        foreach(var (id,state) in planned)
        {
            var entity=targets[id];
            (entity.X,entity.Y,entity.Z,entity.Rotation,entity.Color)=(state.X,state.Y,state.Z,state.Yaw,state.Color);
        }
    }
    private static bool Inside(double value)=>double.IsFinite(value)&&Math.Abs(value)<=100000;
    private static string Channel(double value)=>((int)Math.Round(value*255,MidpointRounding.AwayFromZero)).ToString("X2",CultureInfo.InvariantCulture);
}
