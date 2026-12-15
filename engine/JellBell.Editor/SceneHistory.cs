namespace JellBell.Editor;
public sealed class SceneHistory
{
    public sealed record Snapshot(SceneDocument Scene,Guid? Selection,long Revision);
    const int Limit=48;
    readonly List<Snapshot> undo=[];
    readonly List<Snapshot> redo=[];
    long next,current,saved;
    public bool IsDirty=>current!=saved;
    public bool CanUndo=>undo.Count>0;
    public bool CanRedo=>redo.Count>0;
    public void MarkSaved()=>saved=current;
    public void Reset(){undo.Clear();redo.Clear();next=current=saved=0;}
    public void Record(SceneDocument scene,Guid? selection)
    {
        Add(undo,new(Scenes.Clone(scene),selection,current));
        redo.Clear();current=++next;
    }
    public Snapshot? Undo(SceneDocument scene,Guid? selection)=>Restore(undo,redo,scene,selection);
    public Snapshot? Redo(SceneDocument scene,Guid? selection)=>Restore(redo,undo,scene,selection);
    Snapshot? Restore(List<Snapshot> from,List<Snapshot> to,SceneDocument scene,Guid? selection)
    {
        if(from.Count==0)return null;
        Add(to,new(Scenes.Clone(scene),selection,current));
        var result=from[^1];from.RemoveAt(from.Count-1);
        current=result.Revision;return result;
    }
    static void Add(List<Snapshot> list,Snapshot value)
    {
        list.Add(value);if(list.Count>Limit)list.RemoveAt(0);
    }
    public static Entity Duplicate(Entity e)
    {
        var name=e.Name.Length>95?e.Name[..95]:e.Name;
        return new Entity{Name=name+" copy",Shape=e.Shape,Color=e.Color,Scale=e.Scale,
            X=Math.Clamp(e.X+.28,-100000,100000),Y=e.Y,Z=Math.Clamp(e.Z+.28,-100000,100000),
            Rotation=e.Rotation,Spin=e.Spin,Gravity=e.Gravity,Goal=e.Goal,Solid=e.Solid,
            Components=[..e.Components]};
    }
}
