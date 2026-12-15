namespace JellBell.Editor;
public static class TopMove
{
    public const double GridSize=.25;
    public static (double X,double Z) Project(double x,double z,double screenX,double screenY,double worldWidth,double viewportWidth,bool snap)
    {
        if(!double.IsFinite(screenX)||!double.IsFinite(screenY)||!double.IsFinite(worldWidth)||!double.IsFinite(viewportWidth)
            ||worldWidth<=0||viewportWidth<=1||screenX*screenX+screenY*screenY<9)return (x,z);
        var units=worldWidth/viewportWidth;
        var nx=x+screenX*units;
        var nz=z+screenY*units;
        if(snap)
        {
            nx=Math.Round(nx/GridSize,MidpointRounding.AwayFromZero)*GridSize;
            nz=Math.Round(nz/GridSize,MidpointRounding.AwayFromZero)*GridSize;
        }
        return (Math.Clamp(nx,-100000,100000),Math.Clamp(nz,-100000,100000));
    }
}
