using System.IO;

namespace JellBell.Editor;

internal static class ApplyScriptScene
{
    internal static SceneDocument Build(SceneDocument original,IReadOnlyList<ScriptSceneCommand> patch)
    {
        if(patch.Count>128)throw new InvalidDataException("A C# script returned too many scene commands.");
        Scenes.Validate(original);
        var next=Scenes.Clone(original);
        foreach(var command in patch)
        {
            var matches=next.Entities.Where(e=>string.Equals(e.Name,command.Name,StringComparison.Ordinal)).Take(2).ToArray();
            if(command.Op==ScriptSceneOp.Spawn)
            {
                if(matches.Length!=0)throw new InvalidDataException("An object named '"+command.Name+"' already exists.");
                if(next.Entities.Count>=1024)throw new InvalidDataException("The scene reached its object limit.");
                next.Entities.Add(new Entity {Name=command.Name,Shape=command.Shape!,Color=command.Color!,
                    X=command.X,Y=command.Y,Z=command.Z,Scale=command.Scale});
                continue;
            }
            if(matches.Length!=1)throw new InvalidDataException("Name must match exactly one object: "+command.Name);
            var item=matches[0];
            switch(command.Op)
            {
                case ScriptSceneOp.Translate:
                    item.X+=command.X;item.Y+=command.Y;item.Z+=command.Z;break;
                case ScriptSceneOp.Rotate:
                    item.Rotation=command.Degrees%360;break;
                case ScriptSceneOp.Color:
                    item.Color=command.Color!;break;
                default: throw new InvalidDataException("Unknown C# scene command.");
            }
        }
        Scenes.Validate(next);
        return next;
    }
}
