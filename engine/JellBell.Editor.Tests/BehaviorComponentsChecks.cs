using JellBell.Editor;

internal static class BehaviorComponentsChecks
{
    internal static void Run()
    {
        var entity=new Entity { Name="Mover", X=3, Y=2, Z=-4, Rotation=10, Spin=true,
            Components=[
                Behaviors.Create(BehaviorKind.Spin) with { Speed=90 },
                Behaviors.Create(BehaviorKind.Bob) with { Amplitude=2, Period=1 },
                Behaviors.Create(BehaviorKind.Patrol) with { OffsetX=4, OffsetZ=-2, Period=2 },
            ]};
        var original=new SceneDocument { Entities=[entity] };
        var preview=Scenes.Clone(original);
        var existing=preview.Entities[0];
        var behavior=new BehaviorRuntime(preview);
        var velocities=new Dictionary<Guid,double>();
        for(int i=0;i<5;++i)
        {
            behavior.Step(.05);
            Scenes.Tick(existing,.05,velocities);
        }
        Check(Near(existing.X,4) && Near(existing.Z,-4.5) && Near(existing.Y,4) && Near(existing.Rotation,32.5),"orthogonal composition prevents transform drift and overrides legacy Spin");
        behavior.Step(double.NaN);
        Check(Near(existing.X,4),"ignore invalid step");
        Check(entity.X==3 && entity.Y==2 && entity.Z==-4 && entity.Rotation==10,"edit copy not mutated by playback");
        Check(!ReferenceEquals(entity.Components,existing.Components),"cloned component list is independent");
        var duplicate=SceneHistory.Duplicate(entity);
        Check(duplicate.Components.SequenceEqual(entity.Components) && !ReferenceEquals(duplicate.Components,entity.Components),"duplicate preserves independent built-ins");
        var other=Scenes.Clone(original);
        var differentFrames=new BehaviorRuntime(other);
        for(int i=0;i<25;++i)differentFrames.Step(.01);
        Check(Near(other.Entities[0].X,existing.X) && Near(other.Entities[0].Y,existing.Y),"same elapsed time at different frame rates");
        existing.X+=2;
        behavior.Step(.05);
        Check(Near(existing.X,6.2),"external relative changes are not erased by built-in offsets");
        var settle=Scenes.Clone(original);
        var track=new BehaviorRuntime(settle);
        for(int i=0;i<40;++i)track.Step(.05);
        Check(Near(settle.Entities[0].X,3) && Near(settle.Entities[0].Y,2),"patrol and bob return to their base transform");

        var folder=Directory.CreateTempSubdirectory("JellBell-behavior-tests-").FullName;
        try
        {
            Scenes.Save(folder,original);
            Check(Scenes.Load(folder).Entities[0].Components.SequenceEqual(entity.Components),"components survive save/load");
            Check(Scenes.ImportFile(Path.Combine(folder,Scenes.FileName)).Entities[0].Components.SequenceEqual(entity.Components),"components survive strict scene import");
            var metadata=Path.Combine(folder,"legacy.json");
            File.WriteAllText(metadata,"""{"Version":1,"Entities":[{"Name":"Legacy","Spin":true,"Goal":true}]}""");
            var legacy=Scenes.ImportFile(metadata).Entities[0];
            Check(legacy.Components.Count==0 && legacy.Spin && Behaviors.IsGoal(legacy),"legacy flags work with no Components field");
            foreach (string json in new[]
            {
                """{"Version":1,"Entities":[{"Name":"Invalid","Components":null}]}""",
                """{"Version":1,"Entities":[{"Name":"Invalid","Components":[{"Kind":0,"Speed":60}]}]}""",
                """{"Version":1,"Entities":[{"Name":"Invalid","Components":[{"Kind":"Spin","Speed":60,"Unknown":0}]}]}""",
                """{"Version":1,"Entities":[{"Name":"Invalid","Components":[{"Kind":"Spin","Kind":"Bob"}]}]}""",
                """{"Version":1,"Entities":[{"Name":"Invalid","Components":[{"Speed":60}]}]}"""
            })
            {
                File.WriteAllText(metadata,json);
                try { Scenes.ImportFile(metadata); throw new Exception("Invalid behavior scene accepted."); }
                catch(Exception ex) when(ex is InvalidDataException or System.Text.Json.JsonException) {}
            }
        }
        finally { Directory.Delete(folder,true); }

        var invalid=new Entity { Name="Unsafe", Player=true };
        Check(!Behaviors.CanAttach(invalid,BehaviorKind.Patrol) && !Behaviors.CanAttach(invalid,BehaviorKind.PickUp),"player attachment constraints");
        invalid.Player=false;
        invalid.Gravity=true;
        Check(!Behaviors.CanAttach(invalid,BehaviorKind.Bob),"gravity and bob may not fight");
        invalid.Components.Add(Behaviors.Create(BehaviorKind.Spin) with { Speed=double.NaN });
        ExpectInvalid(invalid);
        invalid.Components=[Behaviors.Create(BehaviorKind.Spin),Behaviors.Create(BehaviorKind.Spin)];
        ExpectInvalid(invalid);
        invalid.Components=[Behaviors.Create(BehaviorKind.Spin) with { Enabled=false }];
        invalid.Spin=true;
        var stopped = Scenes.Clone(new() { Entities=[invalid] });
        var disabled=new BehaviorRuntime(stopped);
        disabled.Step(.1); Scenes.Tick(stopped.Entities[0],.1,velocities);
        Check(stopped.Entities[0].Rotation==0,"disabled explicit Spin suppresses legacy spin override");

        var player=new Entity { Name="Player", Player=true };
        var pickup=new Entity { Name="Pickup",X=1.5,Scale=1,Components=[Behaviors.Create(BehaviorKind.PickUp) with { Radius=3 }] };
        var game=new GameSession(new() { Entities=[player,pickup] });
        Check(game.GoalCount==1 && !game.Won,"attach pickup makes a new native goal");
        game.Step(.05,0,0);
        Check(game.Won && game.Collected.Contains(pickup.Id),"pickup contact distance uses configured multiplier in native engine");
        pickup.Goal=true;
        game=new GameSession(new() { Entities=[player,pickup] });
        Check(game.GoalCount==1,"legacy and attached pickup do not double-count");
        pickup.Goal=false;
        pickup.Components[0]=pickup.Components[0] with { Enabled=false };
        game=new GameSession(new() { Entities=[player,pickup] });
        Check(game.GoalCount==0 && !game.Won,"disabled pickup is not a goal");
        var wall=new Entity { Name="Moving Solid", Solid=true, Z=1.6,
            Components=[Behaviors.Create(BehaviorKind.Patrol) with { OffsetX=0,OffsetZ=-1.6,Period=.2 }] };
        game=new GameSession(new() { Entities=[player,wall] });
        game.Step(.1,1,0);
        Check(game.Scene.Entities[0].X==0 && Near(game.Scene.Entities[1].Z,0),"native collision sees moved solid in same step");
        Console.WriteLine("Component migration, persistence, typed validation, composed animation, and native pickup/moving collisions passed.");
    }

    private static void ExpectInvalid(Entity entity)
    {
        try { Behaviors.Validate(entity); throw new Exception("Accepted invalid behavior configuration."); }
        catch (InvalidDataException) {}
    }

    private static void Check(bool passed,string reason) { if(!passed)throw new Exception(reason); }
    private static bool Near(double x,double y)=>Math.Abs(x-y)<1e-8;
}
