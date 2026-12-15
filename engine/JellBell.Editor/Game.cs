namespace JellBell.Editor;
public sealed class GameSession
{
    readonly Dictionary<Guid,double> velocities=new();
    readonly Entity player;
    readonly Entity[] goals, solids;
    readonly double limit, playerSpeed;
    public SceneDocument Scene {get;}
    public Guid PlayerId => player.Id;
    public HashSet<Guid> Collected {get;}=new();
    public int GoalCount => goals.Length;
    public bool Won => GoalCount>0 && Collected.Count==GoalCount;
    public double Seconds {get;private set;}
    public GameSession(SceneDocument source,GameSettings? settings=null)
    {
        Scenes.Validate(source);
        playerSpeed=(settings??new GameSettings()).Validate().PlayerSpeed;
        Scene=Scenes.Clone(source);
        player=Scene.Entities.SingleOrDefault(e=>e.Player)??throw new InvalidOperationException("Mark one scene object as Player before opening the game.");
        goals=Scene.Entities.Where(e=>e.Goal).ToArray();
        solids=Scene.Entities.Where(e=>e.Solid).ToArray();
        var ground=Scene.Entities.Where(e=>e.Shape=="Plane").OrderByDescending(e=>e.Scale).FirstOrDefault();
        limit=ground?.Scale/2??40;
        CenterX=ground?.X??0;CenterZ=ground?.Z??0;
        if(ground is not null && (Math.Abs(player.X-CenterX)+player.Scale/2>limit || Math.Abs(player.Z-CenterZ)+player.Scale/2>limit))
            throw new InvalidOperationException("The player must start on the largest plane, or remove the plane for an open arena.");
    }
    public double CenterX {get;}
    public double CenterZ {get;}
    public void Step(double dt,double horizontal,double vertical)
    {
        if(Won||dt<=0||dt>.1||!double.IsFinite(dt)||!double.IsFinite(horizontal)||!double.IsFinite(vertical))return;
        Seconds+=dt;
        var magnitude=Math.Max(1,Math.Sqrt(horizontal*horizontal+vertical*vertical));
        var span=Math.Max(0,limit-player.Scale/2);
        var x=Math.Clamp(player.X+dt*playerSpeed*horizontal/magnitude,CenterX-span,CenterX+span);
        var z=Math.Clamp(player.Z+dt*playerSpeed*vertical/magnitude,CenterZ-span,CenterZ+span);
        if(!Blocked(x,player.Z))player.X=x;
        if(!Blocked(player.X,z))player.Z=z;
        foreach(var e in Scene.Entities)Scenes.Tick(e,dt,velocities);
        foreach(var e in goals)
            if(Math.Abs(player.Y-e.Y)<=(player.Scale+e.Scale)*.5 && Touches(e,player.X,player.Z))Collected.Add(e.Id);
    }
    bool Blocked(double x,double z)=>solids.Any(e=>Math.Abs(player.Y-e.Y)<(player.Scale+e.Scale)*.5&&Touches(e,x,z));
    bool Touches(Entity e,double x,double z)=>Math.Abs(x-e.X)<(e.Scale+player.Scale)*.5&&Math.Abs(z-e.Z)<(e.Scale+player.Scale)*.5;
}
