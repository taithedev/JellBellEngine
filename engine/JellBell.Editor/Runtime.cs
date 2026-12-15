using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace JellBell.Editor;
public sealed class GameWindow : Window
{
    readonly SceneDocument original;
    readonly GameSettings settings;
    readonly string? luaSource;
    LuaGameHooks? lua;
    readonly Dictionary<Guid,string> colors=new();
    GameSession game;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Model3DGroup model=new();
    readonly Dictionary<Guid,(GeometryModel3D geometry,Transform3DGroup pose)> objects=new();
    readonly TextBlock progress=new(){FontSize=18,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,8,16,8)};
    double previous;
    bool paused, fullscreen;
    readonly Button pauseButton = new() { Padding=new Thickness(12,7,12,7),Margin=new Thickness(8),Content="Pause (P)" };
    public GameWindow(SceneDocument scene,GameSettings? gameSettings=null,string? trustedLua=null)
    {
        original=Scenes.Clone(scene);settings=(gameSettings??new GameSettings()).Validate();game=new GameSession(original,settings);
        luaSource=trustedLua; ResetLua();
        Title=settings.Title;Width=settings.Width;Height=settings.Height;MinWidth=540;MinHeight=400;
        Background=new SolidColorBrush(Color.FromRgb(21,29,46));
        var root=new DockPanel();Content=root;
        var bar=new DockPanel{Background=new SolidColorBrush(Color.FromRgb(28,37,56)),LastChildFill=true};
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var restart=new Button{Content="Restart (R)",Padding=new Thickness(12,7,12,7),Margin=new Thickness(8)};
        restart.Click+=(_,_)=>Restart();DockPanel.SetDock(restart,Dock.Right);bar.Children.Add(restart);
        pauseButton.Click+=(_,_)=>TogglePause();DockPanel.SetDock(pauseButton,Dock.Right);bar.Children.Add(pauseButton);bar.Children.Add(progress);
        var hint=new TextBlock{Text="WASD / arrows: move  ·  P: pause  ·  R: restart  ·  F11: fullscreen  ·  Esc: close",Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(12)};
        DockPanel.SetDock(hint,Dock.Bottom);root.Children.Add(hint);
        var floor=game.Scene.Entities.Where(e=>e.Shape=="Plane").OrderByDescending(e=>e.Scale).FirstOrDefault();
        var player=game.Scene.Entities.Single(e=>e.Player);
        var distance=Math.Clamp((floor?.Scale??10)*1.2,6,70);
        var cameraCenter=floor is null?new Point3D(player.X,0,player.Z):new Point3D(game.CenterX,0,game.CenterZ);
        var eye=cameraCenter+new Vector3D(0,distance,distance*.62);
        var camera=new OrthographicCamera(eye,cameraCenter-eye,new Vector3D(0,1,0),distance*1.22);
        var viewport=new Viewport3D{Camera=camera};viewport.Children.Add(new ModelVisual3D{Content=model});root.Children.Add(viewport);
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.R&&!e.IsRepeat){Restart();e.Handled=true;}
            else if(e.Key==Key.P&&!e.IsRepeat){TogglePause();e.Handled=true;}
            else if(e.Key==Key.F11&&!e.IsRepeat){ToggleFullscreen();e.Handled=true;}
            else if(e.Key==Key.Escape){if(fullscreen)ToggleFullscreen();else Close();e.Handled=true;}
            else if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down)e.Handled=true;
        };
        CompositionTarget.Rendering+=Frame;Closed+=(_,_)=>CompositionTarget.Rendering-=Frame;
        Rebuild();
    }
    void Restart()
    {
        game=new GameSession(original,settings);previous=clock.Elapsed.TotalSeconds;
        paused=false;pauseButton.Content="Pause (P)";ResetLua();Rebuild();
    }
    void ResetLua()
    {
        lua=luaSource is null?null:new LuaGameHooks(luaSource);
        lua?.Start(game.Scene);
    }
    void TogglePause()
    {
        paused=!paused; pauseButton.Content=paused?"Resume (P)":"Pause (P)";
    }
    void ToggleFullscreen()
    {
        if(!fullscreen)
        {
            WindowState=WindowState.Normal;WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;
        }
        else
        {
            WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;
        }
        fullscreen=!fullscreen;
    }
    void Rebuild()
    {
        model.Children.Clear();objects.Clear();colors.Clear();
        model.Children.Add(new AmbientLight(Color.FromRgb(111,128,154)));
        model.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-2,-5,-2)));
        foreach(var e in game.Scene.Entities)
        {
            var material=EntityMaterial(e);
            colors[e.Id]=e.Color;
            var t=new Transform3DGroup();
            t.Children.Add(new ScaleTransform3D());t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,1,0),e.Rotation)));t.Children.Add(new TranslateTransform3D());
            var geo=new GeometryModel3D(EditorWindow.Mesh(e.Shape),material){Transform=t,BackMaterial=material};
            model.Children.Add(geo);objects[e.Id]=(geo,t);EditorWindow.ApplyPose(e,t);
        }
    }
    static MaterialGroup EntityMaterial(Entity e)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(e.Color));
        var material=new MaterialGroup();material.Children.Add(new DiffuseMaterial(brush));
        if(Behaviors.IsGoal(e))material.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(100,255,210,116))));
        return material;
    }
    static bool KeyOn(Key first,Key second)=>Keyboard.IsKeyDown(first)||Keyboard.IsKeyDown(second);
    void Frame(object? sender,EventArgs args)
    {
        var now=clock.Elapsed.TotalSeconds;var dt=Math.Clamp(now-previous,0,.05);previous=now;
        if(IsActive&&!paused)
        {
            var x=(KeyOn(Key.D,Key.Right)?1:0)-(KeyOn(Key.A,Key.Left)?1:0);
            var z=(KeyOn(Key.S,Key.Down)?1:0)-(KeyOn(Key.W,Key.Up)?1:0);
            if(!game.Won)lua?.Tick(game.Scene,dt);
            game.Step(dt,x,z);
            foreach(var e in game.Scene.Entities)
            {
                var (g,t)=objects[e.Id];
                if(game.Collected.Contains(e.Id)){model.Children.Remove(g);continue;}
                if(colors[e.Id]!=e.Color){colors[e.Id]=e.Color;g.Material=g.BackMaterial=EntityMaterial(e);}
                EditorWindow.ApplyPose(e,t);
            }
        }
        var heading=paused?"Paused. Press P to continue.":game.Won?$"All beacons collected in {game.Seconds:F1}s. Press R to replay."
            :game.GoalCount>0?$"Beacons {game.Collected.Count}/{game.GoalCount}  ·  {game.Seconds:F1}s":"Free movement · Add Goal objects in the editor to make a beacons game.";
        if(lua?.Error is { } reason)
            heading+="  ·  Lua stopped: "+(reason.Length>110?reason[..110]+"…":reason);
        if(progress.Text!=heading)progress.Text=heading;
    }
}
public static class GameExport
{
    public static string Export(string parent,string label,SceneDocument scene,GameSettings? gameSettings=null)
    {
        var settings=(gameSettings??new GameSettings()).Validate();
        _=new GameSession(scene,settings);
        var clean=new string(label.Where(c=>char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_').ToArray());
        if(string.IsNullOrEmpty(clean))clean="JellBell";
        var result=Path.Combine(parent,clean+"-Game");
        if(Directory.Exists(result)||File.Exists(result))throw new IOException("Export folder already exists; choose a different parent folder.");
        string[] names=["JellBell.Editor.exe","JellBell.Editor.dll","JellBell.Editor.deps.json","JellBell.Editor.runtimeconfig.json","jellbell_physics.dll","MoonSharp.Interpreter.dll","MoonSharp-NOTICE.txt"];
        foreach(var name in names)
            if(!File.Exists(Path.Combine(AppContext.BaseDirectory,name)))throw new FileNotFoundException($"Cannot export; missing {name} from the Windows editor build.");
        var staging=Path.Combine(parent,$".{Guid.NewGuid():N}.jellbell-export");
        Directory.CreateDirectory(staging);
        try
        {
            foreach(var name in names)File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(staging,name));
            Scenes.Save(staging,scene);
            settings.Save(staging);
            File.WriteAllText(Path.Combine(staging,"Play.cmd"),"@echo off\r\nstart \"JellBell Game\" \"%~dp0JellBell.Editor.exe\" --play \"%~dp0.\"\r\n");
            File.WriteAllText(Path.Combine(staging,"README.txt"),"Requires Windows and the .NET 10 Desktop Runtime. Double-click Play.cmd. Move with WASD or arrow keys. P pauses, R restarts, F11 toggles fullscreen, and Esc exits. Keep all files together.");
            Directory.Move(staging,result);
            return result;
        }
        finally {if(Directory.Exists(staging))Directory.Delete(staging,true);}
    }
}
