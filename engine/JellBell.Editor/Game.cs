namespace JellBell.Editor;
public sealed class GameSession
{
    readonly Dictionary<Guid,double> velocities=new();
    readonly Entity player;
    readonly Entity[] goals, solids;
    readonly NativePhysics.Body[] goalBodies, solidBodies;
    readonly byte[] goalContacts;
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
        NativePhysics.RequireAvailable();
        playerSpeed=(settings??new GameSettings()).Validate().PlayerSpeed;
        Scene=Scenes.Clone(source);
        player=Scene.Entities.SingleOrDefault(e=>e.Player)??throw new InvalidOperationException("Mark one scene object as Player before opening the game.");
        goals=Scene.Entities.Where(e=>e.Goal).ToArray();
        solids=Scene.Entities.Where(e=>e.Solid).ToArray();
        goalBodies=new NativePhysics.Body[goals.Length];solidBodies=new NativePhysics.Body[solids.Length];
        goalContacts=new byte[goals.Length];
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
        for(var i=0;i<solids.Length;i++)solidBodies[i]=ToBody(solids[i]);
        var moved=NativePhysics.Move(ToBody(player),new NativePhysics.Environment(CenterX,CenterZ,limit,playerSpeed),
            dt,horizontal,vertical,solidBodies);
        player.X=moved.X;player.Z=moved.Z;
        foreach(var e in Scene.Entities)Scenes.Tick(e,dt,velocities);
        for(var i=0;i<goals.Length;i++)goalBodies[i]=ToBody(goals[i]);
        NativePhysics.GoalContacts(ToBody(player),goalBodies,goalContacts);
        for(var i=0;i<goals.Length;i++)if(goalContacts[i]!=0)Collected.Add(goals[i].Id);
        Seconds+=dt;
    }
    static NativePhysics.Body ToBody(Entity e)=>new(e.X,e.Y,e.Z,e.Scale);
}
