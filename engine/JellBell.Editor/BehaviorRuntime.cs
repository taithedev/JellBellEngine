using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JellBell.Editor;

[JsonConverter(typeof(BehaviorKindConverter))]
public enum BehaviorKind { Spin, Bob, Patrol, PickUp }

internal sealed class BehaviorKindConverter() : JsonStringEnumConverter<BehaviorKind>(allowIntegerValues: false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BehaviorComponent
{
    [JsonRequired] public BehaviorKind Kind { get; init; }
    public bool Enabled { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Speed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Amplitude { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Period { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double OffsetX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double OffsetZ { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Radius { get; init; }
}

public static class Behaviors
{
    public static BehaviorComponent Create(BehaviorKind kind) => kind switch
    {
        BehaviorKind.Spin => new() { Kind = kind, Speed = 60 },
        BehaviorKind.Bob => new() { Kind = kind, Amplitude = 0.35, Period = 2 },
        BehaviorKind.Patrol => new() { Kind = kind, OffsetX = 2, Period = 4 },
        BehaviorKind.PickUp => new() { Kind = kind, Radius = 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static bool CanAttach(Entity entity, BehaviorKind kind) =>
        entity.Components is { Count: < 4 } && !entity.Components.Any(x => x?.Kind == kind) && Allowed(entity,kind);

    public static bool IsGoal(Entity entity) => entity.Goal || Active(entity,BehaviorKind.PickUp) is not null;
    internal static double GoalScale(Entity entity) => Math.Clamp(entity.Scale * (Active(entity,BehaviorKind.PickUp)?.Radius ?? 1),double.Epsilon,512);
    internal static BehaviorComponent? Active(Entity entity, BehaviorKind kind) =>
        entity.Components.FirstOrDefault(x => x.Kind == kind && x.Enabled);
    internal static bool HasSpin(Entity entity) => entity.Components.Any(x => x.Kind == BehaviorKind.Spin);

    public static void Validate(Entity entity)
    {
        if (entity.Components is null || entity.Components.Count > 4)
            throw new InvalidDataException("An object supports at most four built-in behaviors.");
        int seen=0;
        foreach (var component in entity.Components)
        {
            if (component is null || !Allowed(entity,component.Kind))
                throw new InvalidDataException($"A built-in behavior is not compatible with {entity.Name}'s role, shape or gravity.");
            int bit=1<<(int)component.Kind;
            if ((seen&bit)!=0) throw new InvalidDataException("Attach each built-in behavior at most once per object.");
            seen|=bit;
            bool valid = component.Kind switch
            {
                BehaviorKind.Spin => InRange(component.Speed,-360,360) && component.Amplitude==0 && component.Period==0 &&
                    component.OffsetX==0 && component.OffsetZ==0 && component.Radius==0,
                BehaviorKind.Bob => InRange(component.Amplitude,0,10) && InRange(component.Period,.1,60) &&
                    component.Speed==0 && component.OffsetX==0 && component.OffsetZ==0 && component.Radius==0,
                BehaviorKind.Patrol => InRange(component.OffsetX,-100,100) && InRange(component.OffsetZ,-100,100) &&
                    InRange(component.Period,.1,60) && component.Speed==0 && component.Amplitude==0 && component.Radius==0,
                BehaviorKind.PickUp => InRange(component.Radius,.25,3) && component.Speed==0 && component.Amplitude==0 &&
                    component.Period==0 && component.OffsetX==0 && component.OffsetZ==0,
                _ => false
            };
            if (!valid) throw new InvalidDataException($"Built-in behavior {component.Kind} has invalid settings.");
        }
    }

    private static bool InRange(double value,double low,double high) => double.IsFinite(value) && value>=low && value<=high;
    private static bool Allowed(Entity e,BehaviorKind kind) => e.Shape!="Plane" && kind switch
    {
        BehaviorKind.Spin => true,
        BehaviorKind.Bob => !e.Player && !e.Gravity,
        BehaviorKind.Patrol => !e.Player,
        BehaviorKind.PickUp => !e.Player && !e.Solid,
        _ => false
    };
}

// A new instance owns only the animation state of the supplied play-copy scene.
// Each option drives a distinct transform channel using its original editor value.
public sealed class BehaviorRuntime
{
    private readonly Track[] _tracks;

    public BehaviorRuntime(SceneDocument scene)
    {
        Scenes.Validate(scene);
        var tracks=new List<Track>();
        foreach (var e in scene.Entities)
        {
            var spin=Behaviors.Active(e,BehaviorKind.Spin);
            var bob=Behaviors.Active(e,BehaviorKind.Bob);
            var patrol=Behaviors.Active(e,BehaviorKind.Patrol);
            if (spin is not null || bob is not null || patrol is not null) tracks.Add(new(e,spin,bob,patrol));
        }
        _tracks=tracks.ToArray();
    }

    public void Step(double dt)
    {
        if (!double.IsFinite(dt) || dt<=0 || dt>.1) return;
        foreach (var track in _tracks) track.Step(dt);
    }

    private sealed class Track(Entity e,BehaviorComponent? spin,BehaviorComponent? bob,BehaviorComponent? patrol)
    {
        private double _x=e.X,_y=e.Y,_z=e.Z,_rotation=e.Rotation%360;
        private double _previousX=e.X,_previousY=e.Y,_previousZ=e.Z,_previousRotation=e.Rotation;
        private double _spin,_bob,_patrol;

        internal void Step(double dt)
        {
            if (spin is not null)
            {
                _rotation=(_rotation+(e.Rotation%360-_previousRotation%360))%360;
                _spin=(_spin+dt*spin.Speed)%360;
                _previousRotation=e.Rotation=(_rotation+_spin)%360;
            }
            if (bob is not null)
            {
                _y=Limit(_y+(e.Y-_previousY));
                _bob=(_bob+dt)%bob.Period;
                _previousY=e.Y=Limit(_y+Math.Sin(Math.Tau*_bob/bob.Period)*bob.Amplitude);
            }
            if (patrol is not null)
            {
                _x=Limit(_x+(e.X-_previousX)); _z=Limit(_z+(e.Z-_previousZ));
                _patrol=(_patrol+dt)%patrol.Period;
                double fraction=_patrol/patrol.Period;
                double blend=fraction<=.5?fraction*2:(1-fraction)*2;
                _previousX=e.X=Limit(_x+patrol.OffsetX*blend);
                _previousZ=e.Z=Limit(_z+patrol.OffsetZ*blend);
            }
        }

        private static double Limit(double position) => Math.Clamp(position,-100000,100000);
    }
}
