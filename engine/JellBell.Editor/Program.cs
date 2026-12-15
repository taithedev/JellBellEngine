using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace JellBell.Editor;
public static class Program
{
    [STAThread] public static void Main(string[] args)
    {
        var app = new Application();
        string? path = args.Length == 2 && args[0]=="--project" ? args[1] : null;
        try
        {
            if(args is ["--smoke-test"])
            {
                var editor=new EditorWindow(null);
                editor.ContentRendered+=(_,_)=>app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    editor.VerifyComponentInspectorForSmoke();
                    using var fixture=new SmokeDirectory();
                    using var examples=ExampleCatalog.OpenEmbedded();
                    if(examples.Entries.Count!=1000)throw new IOException("The bundled example library is incomplete.");
                    _=new GameSession(examples.Load(examples.Entries[0]));
                    var demo=Scenes.Demo();
                    var settings=new GameSettings("Smoke title",800,500,5);
                    var exported=GameExport.Export(fixture.Path,"Smoke game",demo,settings);
                    if(GameSettings.Load(exported)!=settings)throw new IOException("Game settings were not included in the export");
                    if(!File.Exists(System.IO.Path.Combine(exported,"Play.cmd")))throw new IOException("Game export missing");
                    var game=new GameWindow(Scenes.Load(exported),GameSettings.Load(exported));game.Show();game.Close();editor.Close();
                }));
                app.DispatcherUnhandledException+=(_,e)=>{e.Handled=true;app.Shutdown(1);};
                Environment.ExitCode=app.Run(editor);return;
            }
            if(args.Length==2 && args[0]=="--play")
            {
                var folder=Path.GetFullPath(args[1]);
                if(!File.Exists(Path.Combine(folder,Scenes.FileName)))throw new FileNotFoundException("No exported scene.jellbell.json found.");
                app.Run(new GameWindow(Scenes.Load(folder),GameSettings.Load(folder)));
            }
            else app.Run(new EditorWindow(path));
        }
        catch(Exception e) { if(args is ["--smoke-test"]){Environment.ExitCode=1;return;} MessageBox.Show(e.Message,"JellBell Editor",MessageBoxButton.OK,MessageBoxImage.Error); }
    }
    private sealed class SmokeDirectory:IDisposable
    {
        public string Path { get; }=Directory.CreateTempSubdirectory("jellbell-smoke-").FullName;
        public void Dispose()=>Directory.Delete(Path,true);
    }
}
public sealed partial class EditorWindow : Window
{
    readonly ListBox hierarchy=new(){Background=Ink("#131823"),BorderThickness=new Thickness(0),Foreground=Brushes.White};
    readonly StackPanel inspector=new(){Margin=new Thickness(14)};
    readonly TextBlock status=new(){Foreground=Ink("#C1CDDB"),Margin=new Thickness(10,6,10,6)};
    readonly Viewport3D viewport=new(){Focusable=true,ClipToBounds=true};
    readonly Model3DGroup render=new();
    readonly Dictionary<GeometryModel3D,Guid> hits=new();
    readonly Dictionary<Guid,Transform3DGroup> poses=new();
    readonly Dictionary<Guid,double> velocities=new();
    readonly Stopwatch time=Stopwatch.StartNew();
    readonly ObservableCollection<string> output=new();
    readonly ListBox consolePane=new(){Background=Ink("#101622"),Foreground=Ink("#D7E2EF"),BorderThickness=new Thickness(0)};
    readonly ListBox projectPane=new(){Background=Ink("#101622"),Foreground=Ink("#D7E2EF"),BorderThickness=new Thickness(0)};
    readonly TextBlock breadcrumb=Text("Project",12);
    Button upProject=null!,importProject=null!,newLua=null!,newCSharp=null!,editLua=null!,runLua=null!;
    string assetPath="";
    double last;
    SceneDocument scene;
    SceneDocument? playing;
    Guid? selected;
    readonly SceneHistory history=new();
    bool updating,top;
    double orbit=38,zoom=8;
    Point3D cameraTarget=new(0,.55,0);
    BehaviorRuntime? behaviorPreview;
    ObjectDrag? objectDrag;
    TextBlock viewportHint=null!;
    sealed record ObjectDrag(Entity Target, Point Start, double X, double Z, double ViewWidth, double ViewportPixels, SceneDocument Before);
    string? folder;
    Button playButton=null!, viewButton=null!;
    MenuItem undoMenu=null!,redoMenu=null!,duplicateMenu=null!,deleteMenu=null!;
    static string BuildVersion => typeof(EditorWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "development";
    static SolidColorBrush Ink(string color)=>new((Color)ColorConverter.ConvertFromString(color));
    static GridLength Flex(double n)=>new(n,GridUnitType.Star);
    static TextBlock Text(string text,double size=13)=>new(){Text=text,FontSize=size,Foreground=Ink("#EDF1F9")};
    Entity? Current => scene.Entities.FirstOrDefault(e=>e.Id==selected);
    public EditorWindow(string? path)
    {
        folder=path is null?null:Path.GetFullPath(path);
        top=ProjectWorkspace.UsesTopView(folder);
        scene=folder is null?Scenes.Demo():Scenes.Load(folder);
        Background=Ink("#0F131C");Foreground=Brushes.White;Width=1240;Height=760;MinWidth=840;MinHeight=540;
        Title=$"JellBell Engine {BuildVersion} · Scene Editor";
        var root=new DockPanel();
        Content=root;
        var menu=new Menu{Background=Ink("#DAE2F0"),Foreground=Ink("#172235"),Padding=new Thickness(8,3,8,3)};
        DockPanel.SetDock(menu,Dock.Top);root.Children.Add(menu);
        MenuItem Group(string label){var item=new MenuItem{Header=label};menu.Items.Add(item);return item;}
        MenuItem Item(MenuItem parent,string label,string shortcut,Action action)
        {
            var item=new MenuItem{Header=label,InputGestureText=shortcut};
            item.Click+=(_,_)=>action();parent.Items.Add(item);return item;
        }
        var file=Group("_File");
        Item(file,"_New Scene","",NewWorkspaceScene);Item(file,"Save Scene _Copy…","",SaveWorkspaceSceneCopy);
        Item(file,"Browse _Examples…","",BrowseExamples);
        Item(file,"_Open Project","Ctrl+O",Open);Item(file,"_Save Scene","Ctrl+S",Save);
        Item(file,"_Import Scene…","Ctrl+I",ImportScene);Item(file,"_Game Settings…","",EditGameSettings);Item(file,"_Export Game","",ExportGame);
        var edit=Group("_Edit");
        undoMenu=Item(edit,"_Undo","Ctrl+Z",Undo);redoMenu=Item(edit,"_Redo","Ctrl+Y / Ctrl+Shift+Z",Redo);
        edit.Items.Add(new Separator());
        duplicateMenu=Item(edit,"_Duplicate Selected","Ctrl+D",Duplicate);deleteMenu=Item(edit,"_Delete Selected","Delete",Remove);
        var sim=Group("_Game");
        Item(sim,"Toggle _Play Preview","F5",TogglePlay);Item(sim,"Run _Playable Game","F6",RunGame);
        Item(sim,"Run With _Local Lua…","",RunGameWithLua);Item(sim,"Create Lua _Example…","",CreateLuaSample);Item(sim,"_Edit Local Lua…","",EditLuaSource);
        sim.Items.Add(new Separator());
        Item(sim,"New _C# Scene Script…","",NewCSharpScript);Item(sim,"_Edit Local C#…","",EditCSharpScript);
        Item(sim,"Review and _Apply C#…","",()=>RunCSharp(false));Item(sim,"Review C# and _Preview Game…","",()=>RunCSharp(true));
        Item(sim,"_Starter Scripts…","",AddStarterScript);
        var projectMenu=Group("_Project");Item(projectMenu,"_New Folder…","",AddWorkspaceFolder);
        var help=Group("_Help");Item(help,"_About JellBell","",About);
        var tool=new Grid{Background=Ink("#202637"),Height=53};
        tool.ColumnDefinitions.Add(new(){Width=Flex(1)});
        tool.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        tool.ColumnDefinitions.Add(new(){Width=Flex(1)});
        DockPanel.SetDock(tool,Dock.Top);root.Children.Add(tool);
        var brand=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        var name=Text("JELLBELL",15);name.FontWeight=FontWeights.Bold;brand.Children.Add(name);
        var version=Text(BuildVersion,11);version.Foreground=Ink("#B9AEDC");version.Margin=new Thickness(8,4,0,0);brand.Children.Add(version);
        Put(tool,brand,0);
        var transport=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        playButton=Add(transport,"▶ Play Preview",TogglePlay);playButton.ToolTip="Simulate a temporary edit-scene copy (F5)";
        Add(transport,"Run Game ↗",RunGame).ToolTip="Open the playable scene in a separate game window (F6)";
        Put(tool,transport,1);
        var files=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,10,0)};
        Add(files,"Save",Save).ToolTip="Save scene (Ctrl+S)";Add(files,"Export",ExportGame).ToolTip="Export a standalone project launcher";
        Put(tool,files,2);
        DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
        var shell=new Grid{Margin=new Thickness(6,4,6,0)};
        shell.RowDefinitions.Add(new(){Height=Flex(1),MinHeight=255});
        shell.RowDefinitions.Add(new(){Height=new GridLength(6)});
        shell.RowDefinitions.Add(new(){Height=new GridLength(198),MinHeight=104});
        root.Children.Add(shell);
        var work=new Grid();
        work.ColumnDefinitions.Add(new(){Width=new GridLength(204),MinWidth=145});
        work.ColumnDefinitions.Add(new(){Width=new GridLength(6)});
        work.ColumnDefinitions.Add(new(){Width=Flex(1),MinWidth=280});
        work.ColumnDefinitions.Add(new(){Width=new GridLength(6)});
        work.ColumnDefinitions.Add(new(){Width=new GridLength(270),MinWidth=195});
        shell.Children.Add(work);
        var splitBottom=new GridSplitter{Height=6,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext,Background=Ink("#273348")};
        Grid.SetRow(splitBottom,1);shell.Children.Add(splitBottom);
        var tabs=WorkspaceTabs();Grid.SetRow(tabs,2);shell.Children.Add(tabs);
        var tree=new DockPanel();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,0,6,0)};
        var add=Add(actions,"+ Object",()=>{});var addMenu=new ContextMenu();
        foreach(var shape in new[]{"Cube","Pyramid","Plane"})
        {
            var item=new MenuItem{Header=shape};item.Click+=(_,_)=>Create(shape);addMenu.Items.Add(item);
        }
        add.ContextMenu=addMenu;add.Click+=(_,_)=>{addMenu.PlacementTarget=add;addMenu.IsOpen=true;};
        Add(actions,"Copy",Duplicate).ToolTip="Duplicate selected object (Ctrl+D)";
        DockPanel.SetDock(actions,Dock.Top);tree.Children.Add(actions);tree.Children.Add(hierarchy);
        var hPanel=Panel("Hierarchy",tree);
        var iPanel=Panel("Inspector",new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=inspector});
        var scenePane=new DockPanel{Background=Ink("#131B29")};
        var sceneHeader=new DockPanel{Background=Ink("#181F2D"),Height=44};
        var cameraTools=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,6,0)};
        Add(cameraTools,"Frame",FrameSelected).ToolTip="Frame selected object (F)";
        Add(cameraTools,"Reset",ResetCamera).ToolTip="Reset editor camera";
        viewButton=Add(cameraTools,top?"3D Orbit":"2D Top",()=>{CancelObjectDrag();top=!top;viewButton.Content=top?"3D Orbit":"2D Top";PositionCamera();UpdateViewportHint();});
        DockPanel.SetDock(cameraTools,Dock.Right);sceneHeader.Children.Add(cameraTools);
        var sceneTitle=Text("Scene",15);sceneTitle.FontWeight=FontWeights.SemiBold;sceneTitle.Margin=new Thickness(10,0,0,0);
        sceneTitle.VerticalAlignment=VerticalAlignment.Center;sceneHeader.Children.Add(sceneTitle);
        DockPanel.SetDock(sceneHeader,Dock.Top);scenePane.Children.Add(sceneHeader);
        var stage=new Grid{Background=Ink("#131B29")};scenePane.Children.Add(stage);
        stage.Children.Add(viewport);
        var hint=viewportHint=Text("",12);UpdateViewportHint();
        hint.HorizontalAlignment=HorizontalAlignment.Center;hint.VerticalAlignment=VerticalAlignment.Bottom;hint.Margin=new Thickness(8);
        hint.IsHitTestVisible=false;stage.Children.Add(hint);
        Put(work,hPanel,0);Put(work,Splitter(),1);Put(work,scenePane,2);Put(work,Splitter(),3);Put(work,iPanel,4);
        var visual=new ModelVisual3D{Content=render};viewport.Children.Add(visual);
        hierarchy.SelectionChanged+=(_,_)=>{if(!updating&&playing is null){selected=(hierarchy.SelectedItem as Row)?.Id;RefreshInspector();RenderScene();RefreshCommands();}};
        viewport.MouseLeftButtonDown+=SelectVisual;
        viewport.MouseLeftButtonUp+=EndObjectDrag;
        Deactivated+=(_,_)=>CancelObjectDrag();
        viewport.MouseWheel+=(_,e)=>{if(objectDrag is not null){e.Handled=true;return;}zoom=Math.Clamp(zoom*Math.Pow(.9,e.Delta/120d),2,30);PositionCamera();e.Handled=true;};
        Point? drag=null;
        viewport.MouseRightButtonDown+=(_,e)=>{if(!top){drag=e.GetPosition(viewport);viewport.CaptureMouse();e.Handled=true;}};
        viewport.MouseRightButtonUp+=(_,e)=>{if(drag is null)return;drag=null;viewport.ReleaseMouseCapture();e.Handled=true;};
        viewport.LostMouseCapture+=(_,_)=>{drag=null;CancelObjectDrag();};
        viewport.MouseMove+=(_,e)=>{if(objectDrag is not null){UpdateObjectDrag(e.GetPosition(viewport));e.Handled=true;return;}if(drag is Point p){var q=e.GetPosition(viewport);orbit+=(q.X-p.X)*.32;drag=q;PositionCamera();}};
        PreviewKeyDown+=Shortcuts;
        Closing+=(_,e)=>{if(history.IsDirty&&!Discard())e.Cancel=true;};
        CompositionTarget.Rendering+=Frame;
        Closed+=(_,_)=>CompositionTarget.Rendering-=Frame;
        PositionCamera();Refresh();RefreshProject();
        Say(folder is null?"Demo scene. Save to a project folder to keep your changes.":$"Project: {folder}");
    }
    sealed record Row(Guid Id,string Name) {public override string ToString()=>Name;}
    static GridSplitter Splitter()=>new(){Width=6,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,Background=Ink("#273348")};
    static void Put(Grid g,UIElement e,int i){Grid.SetColumn(e,i);g.Children.Add(e);}
    static Border Panel(string header,UIElement body)
    {
        var d=new DockPanel();
        var t=Text(header,15);t.Margin=new Thickness(12,10,10,8);t.FontWeight=FontWeights.Bold;
        DockPanel.SetDock(t,Dock.Top);d.Children.Add(t);d.Children.Add(body);
        return new Border{Background=Ink("#181F2D"),Child=d};
    }
    static Button Add(Panel panel,string title,Action action)
    {
        var b=new Button{Content=title,Padding=new Thickness(10,4,10,4),Margin=new Thickness(3,5,3,5),
            MinHeight=31,Background=Ink("#313C54"),Foreground=Brushes.White,BorderBrush=Ink("#647793")};
        b.Click+=(_,_)=>action();panel.Children.Add(b);return b;
    }
    TabControl WorkspaceTabs()
    {
        var tabs=new TabControl{Background=Ink("#181F2D"),BorderBrush=Ink("#43516A"),Padding=new Thickness(0)};
        var browser=new DockPanel();
        var controls=new DockPanel{Background=Ink("#1A2435")};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,0,0,0)};
        upProject=Add(buttons,"Up",UpProject);
        Add(buttons,"Refresh",RefreshProject);
        importProject=Add(buttons,"Import Scene",ImportSelected);
        newLua=Add(buttons,"+ Lua",()=>CreateLua(false));newLua.ToolTip="Create a new file in this project’s Scripts";
        newCSharp=Add(buttons,"+ C#",NewCSharpScript);newCSharp.ToolTip="Create a local C# scene script";
        editLua=Add(buttons,"Edit Lua",EditSelectedLua);editLua.ToolTip="Edit the selected project-local Lua file";
        runLua=Add(buttons,"Review & Run",RunSelectedLua);runLua.ToolTip="Review the selected source before running this game session";
        DockPanel.SetDock(buttons,Dock.Left);controls.Children.Add(buttons);
        breadcrumb.Margin=new Thickness(8);breadcrumb.VerticalAlignment=VerticalAlignment.Center;
        breadcrumb.TextTrimming=TextTrimming.CharacterEllipsis;controls.Children.Add(breadcrumb);
        DockPanel.SetDock(controls,Dock.Top);browser.Children.Add(controls);browser.Children.Add(projectPane);
        projectPane.SelectionChanged+=(_,_)=>RefreshProjectActions();
        projectPane.MouseDoubleClick+=(_,e)=>{if(e.OriginalSource is DependencyObject target&&ItemsControl.ContainerFromElement(projectPane,target) is ListBoxItem)ActivateProjectEntry();};
        projectPane.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&ActivateProjectEntry())e.Handled=true;};
        tabs.Items.Add(new TabItem{Header="Project",Content=browser});
        var console=new DockPanel();
        var row=new StackPanel{Orientation=Orientation.Horizontal,Background=Ink("#1A2435")};
        Add(row,"Clear Log",()=>output.Clear());DockPanel.SetDock(row,Dock.Top);console.Children.Add(row);
        consolePane.ItemsSource=output;console.Children.Add(consolePane);
        tabs.Items.Add(new TabItem{Header="Console",Content=console});
        return tabs;
    }
    void UpProject()
    {
        if(assetPath.Length==0)return;
        assetPath=Path.GetDirectoryName(assetPath)??"";
        RefreshProject();
    }
    void RefreshProjectActions()
    {
        var usable=folder is not null&&playing is null;
        var canScript=usable&&projectPane.SelectedItem is ProjectFiles.Entry{LuaSource:true};
        importProject.IsEnabled=usable&&projectPane.SelectedItem is ProjectFiles.Entry{SceneJson:true};
        newLua.IsEnabled=newCSharp.IsEnabled=usable;
        editLua.IsEnabled=runLua.IsEnabled=canScript;
    }
    bool ActivateProjectEntry()
    {
        if(OpenSelectedFolder())return true;
        if(editLua.IsEnabled){EditSelectedLua();return true;}
        if(playing is null&&folder is string project&&projectPane.SelectedItem is ProjectFiles.Entry{CSharpSource:true} entry)
        {
            EditCSharpPath(project,Path.Combine(project,entry.RelativePath));return true;
        }
        return false;
    }
    bool OpenSelectedFolder()
    {
        if(projectPane.SelectedItem is not ProjectFiles.Entry{Folder:true} entry)return false;
        assetPath=entry.RelativePath;RefreshProject();return true;
    }
    void ImportSelected()
    {
        if(folder is null||projectPane.SelectedItem is not ProjectFiles.Entry{SceneJson:true} entry)return;
        if(playing is not null){Say("Stop Play to import a scene.");return;}
        try{ImportFromPath(ProjectFiles.ScenePath(folder,entry.RelativePath));}
        catch(Exception e){Say($"Scene not imported: {e.Message}");}
    }
    void RefreshProject()
    {
        RefreshProjectActions();
        upProject.IsEnabled=folder is not null&&assetPath.Length>0;
        if(folder is null){projectPane.ItemsSource=null;breadcrumb.Text="Demo · open or save a project to browse files";return;}
        try
        {
            var listing=ProjectFiles.List(folder,assetPath);
            projectPane.ItemsSource=listing.Entries;
            breadcrumb.Text=(assetPath.Length==0?"Project":$"Project / {assetPath}")+
                $"  ·  {listing.Entries.Count} entries"+(listing.Limited?" (limited)":"");
        }
        catch(Exception e){projectPane.ItemsSource=null;breadcrumb.Text="Project folder unavailable";Say(e.Message);}
    }
    void Say(string message)
    {
        status.Text=message;
        if(output.Count>=200)output.RemoveAt(0);
        var entry=$"{DateTime.Now:HH:mm:ss}  {message}";
        output.Add(entry);
        consolePane.ScrollIntoView(entry);
    }
    bool Discard()=>MessageBox.Show(this,"Discard unsaved scene changes?","Unsaved scene",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes;
    void Open()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play before opening a project.");return;}
        if(history.IsDirty&&!Discard())return;
        var dialog=new OpenFolderDialog{Title="Choose a JellBell project folder"};
        if(dialog.ShowDialog(this)!=true)return;
        try{var loaded=Scenes.Load(dialog.FolderName);folder=dialog.FolderName;scene=loaded;top=ProjectWorkspace.UsesTopView(folder);viewButton.Content=top?"3D Orbit":"2D Top";UpdateViewportHint();ResetCamera();selected=null;history.Reset();assetPath="";Refresh();RefreshProject();Say($"Opened {folder}");}
        catch(Exception e){Say($"Open failed: {e.Message}");}
    }
    void ImportScene()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play to import a scene.");return;}
        var dialog=new OpenFileDialog{Title="Import a JellBell scene template", Filter="JellBell scene JSON (*.json)|*.json",
            CheckFileExists=true,CheckPathExists=true,Multiselect=false};
        if(folder is not null)
        {
            var packages=Path.Combine(folder,"Packages");
            dialog.InitialDirectory=Directory.Exists(packages)?packages:folder;
        }
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            ImportFromPath(dialog.FileName);
        }
        catch(Exception e){Say($"Scene not imported: {e.Message}");}
    }
    void ImportFromPath(string path)
    {
        CancelObjectDrag();
        var incoming=Scenes.ImportFile(path);
        history.Record(scene,selected);
        scene=incoming;selected=null;Refresh();
        Say($"Imported {Path.GetFileName(path)}. Ctrl+Z to undo; Save to write to the project.");
    }
    void Save()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play to save the editable scene.");return;}
        try
        {
            if(folder is null)
            {
                var dialog=new OpenFolderDialog{Title="Choose a folder for the scene"};
                if(dialog.ShowDialog(this)!=true)return;
                var destination=Path.Combine(dialog.FolderName,Scenes.FileName);
                if(File.Exists(destination) && MessageBox.Show(this,"Replace the scene already in that folder?","Replace existing scene",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
                folder=dialog.FolderName;
            }
            Scenes.Save(folder,scene);history.MarkSaved();RefreshProject();RefreshCommands();Say($"Saved {Path.Combine(folder,Scenes.FileName)}");
        }
        catch(Exception e){Say($"Save failed: {e.Message}");}
    }
    void EditGameSettings()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play before changing game settings.");return;}
        if(folder is null){Say("Save the scene to a project folder before changing game settings.");return;}
        GameSettings current;
        try{current=GameSettings.Load(folder);}
        catch(Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException){Say(ex.Message);return;}
        var settings=new GameSettingsDialog(current){Owner=this};
        if(settings.ShowDialog()!=true||settings.Settings is null)return;
        try{settings.Settings.Save(folder);Say("Game settings saved. Run or export your game to use them.");}
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException){Say(ex.Message);}
    }
    void RunGame()
    {
        CancelObjectDrag();
        try{new GameWindow(scene,GameSettings.Load(folder)){Owner=this}.ShowDialog();}
        catch(Exception e){Say(e.Message);}
    }
    void RunGameWithLua()=>ChooseLua(true);
    void EditLuaSource()=>ChooseLua(false);
    void ChooseLua(bool run)
    {
        if(!LuaReady())return;
        var scripts=Path.Combine(folder!,ProjectLuaSource.ScriptsFolder);
        if(!Directory.Exists(scripts)){Say("Create a Lua file using Project → + Lua first.");return;}
        var pick=new OpenFileDialog{Title=run?"Choose a local script to review":"Edit a local project script",
            Filter="Lua source (*.lua)|*.lua",InitialDirectory=scripts,CheckFileExists=true};
        if(pick.ShowDialog(this)==true)OpenLua(pick.FileName,run);
    }
    bool LuaReady()
    {
        if(playing is not null||folder is null){Say("Open or save a project, and stop Play Preview before working with Lua.");return false;}
        return true;
    }
    void EditSelectedLua()=>OpenSelectedLua(false);
    void RunSelectedLua()=>OpenSelectedLua(true);
    void OpenSelectedLua(bool run)
    {
        if(!LuaReady()||projectPane.SelectedItem is not ProjectFiles.Entry{LuaSource:true} entry)return;
        try{OpenLua(ProjectFiles.LuaPath(folder!,entry.RelativePath),run);}
        catch(Exception e){Say($"Lua could not open: {e.Message}");}
    }
    void OpenLua(string path,bool run)
    {
        CancelObjectDrag();
        try
        {
            var source=ProjectLuaSource.ReadAuthored(folder!,path);
            var dialog=new LuaTextDialog(Path.GetFileName(path),source,review:run){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            if(run)
            {
                // Run the same in-memory source shown during review, never re-read a changed file.
                new GameWindow(scene,GameSettings.Load(folder),source){Owner=this}.ShowDialog();
                Say($"Closed reviewed Lua session: {Path.GetFileName(path)}.");
            }
            else
            {
                ProjectLuaSource.WriteAuthored(folder!,path,dialog.Source);
                Say("Lua source saved. Use Review & Run to run it in a single game session.");
            }
        }
        catch(Exception e){Say($"Lua could not {(run?"run":"save")}: {e.Message}");}
    }
    void CreateLuaSample()=>CreateLua(true);
    void CreateLua(bool example)
    {
        if(!LuaReady())return;
        CancelObjectDrag();
        try
        {
            var source=example?"-- Change the object name to match one in your Hierarchy.\nfunction start()\n  local beacon = scene_find(\"Mint Beacon\")\n  if beacon then scene_color(beacon, 0.2, 0.8, 1) end\nend\n"
                :"-- Runs only after you review this file and choose Run.\nfunction start()\nend\n\nfunction update(dt)\nend\n";
            var dialog=new LuaTextDialog(example?"beacon-example":"scene-script",source,create:true){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            var path=ProjectLuaSource.CreateAuthored(folder!,dialog.FileStem,dialog.Source);
            assetPath=ProjectLuaSource.ScriptsFolder;RefreshProject();
            var relative=Path.GetRelativePath(folder!,path);
            projectPane.SelectedItem=projectPane.Items.Cast<ProjectFiles.Entry>().FirstOrDefault(x=>x.RelativePath==relative);
            Say($"Created {relative}. Saving did not run the script.");
        }
        catch(Exception e){Say($"Could not create Lua: {e.Message}");}
    }
    void ExportGame()
    {
        CancelObjectDrag();
        try
        {
            var settings=GameSettings.Load(folder);
            _=new GameSession(scene,settings);
            var dialog=new OpenFolderDialog{Title="Choose a parent folder for the Windows game export"};
            if(dialog.ShowDialog(this)!=true)return;
            var path=GameExport.Export(dialog.FolderName,folder is null?"JellBellDemo":Path.GetFileName(folder),scene,settings);
            Say($"Exported local Windows game to {path}. Launch with Play.cmd.");
        }
        catch(Exception e){Say($"Export failed: {e.Message}");}
    }
    void Create(string shape)
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play to edit the scene.");return;}
        if(scene.Entities.Count>=1024){Say("This preview supports 1,024 scene objects.");return;}
        var e=new Entity{Name=$"{shape} {scene.Entities.Count+1}",Shape=shape,Y=shape=="Plane"?-.07:.5};
        history.Record(scene,selected);scene.Entities.Add(e);selected=e.Id;Refresh();Say($"Added {e.Name}.");
    }
    void Remove()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play to edit the scene.");return;}
        if(Current is not Entity e)return;
        history.Record(scene,selected);scene.Entities.Remove(e);selected=null;Refresh();Say($"Removed {e.Name}.");
    }
    void Refresh()
    {
        updating=true;
        hierarchy.ItemsSource=scene.Entities.Select(e=>new Row(e.Id,e.Name)).ToList();
        hierarchy.SelectedItem=hierarchy.Items.Cast<Row>().FirstOrDefault(r=>r.Id==selected);
        hierarchy.IsEnabled=playing is null;
        updating=false;
        RefreshInspector();RenderScene();RefreshCommands();RefreshProjectActions();
    }
    TextBox Field(string label,string value,Panel? parent=null)
    {
        parent??=inspector;
        var caption=Text(label,12);caption.Foreground=Ink("#C8D3E5");caption.Margin=new Thickness(0,5,0,3);parent.Children.Add(caption);
        var box=new TextBox{Text=value,Padding=new Thickness(6,4,6,4),MinHeight=29,Background=Ink("#0E141F"),Foreground=Brushes.White,BorderBrush=Ink("#5B6C87")};
        System.Windows.Automation.AutomationProperties.SetName(box,label);
        parent.Children.Add(box);return box;
    }
    static string Number(double n)=>n.ToString("G",CultureInfo.InvariantCulture);
    StackPanel InspectorSection(string title,bool expanded=true)
    {
        var panel=new StackPanel{Margin=new Thickness(7,5,7,8)};
        var header=Text(title,13);header.FontWeight=FontWeights.SemiBold;
        var group=new Expander{IsExpanded=expanded,Header=header,Foreground=Brushes.White,
            Background=Ink("#222D42"),Padding=new Thickness(4),Margin=new Thickness(0,6,0,2),Content=panel};
        inspector.Children.Add(group);
        return panel;
    }
    void InspectorHint(Panel parent,string text)
    {
        var hint=Text(text,11);hint.TextWrapping=TextWrapping.Wrap;hint.Foreground=Ink("#B2C0D5");hint.Margin=new Thickness(0,3,0,4);
        parent.Children.Add(hint);
    }
    bool ApplyObject(string operation,Action<Entity> change)
    {
        if(playing is not null||selected is not Guid id)return false;
        try
        {
            var updated=Scenes.Clone(scene);
            var target=updated.Entities.First(x=>x.Id==id);
            change(target);Scenes.Validate(updated);
            history.Record(scene,selected);scene=updated;
            Refresh();Say(operation);return true;
        }
        catch(Exception ex){Say($"Edit not applied: {ex.Message}");return false;}
    }
    static CheckBox InspectorToggle(Panel parent,string title,bool value)
    {
        var box=new CheckBox{Content=title,IsChecked=value,Foreground=Brushes.White,Margin=new Thickness(0,5,0,3)};
        parent.Children.Add(box);return box;
    }
    void RefreshInspector()
    {
        inspector.Children.Clear();
        if(playing is not null){InspectorHint(inspector,"Play Preview uses a temporary scene. Stop preview to edit.");return;}
        if(Current is not Entity e){InspectorHint(inspector,"Select an object in the Hierarchy or Scene to edit its transform and components.");return;}
        var heading=Text(e.Name,17);heading.FontWeight=FontWeights.SemiBold;heading.TextTrimming=TextTrimming.CharacterEllipsis;
        inspector.Children.Add(heading);InspectorHint(inspector,$"{e.Shape} · Scene object");
        var transform=InspectorSection("Transform");
        InspectorHint(transform,"World position · units");
        var xyz=new Grid();
        TextBox Axis(string caption,double value,int index)
        {
            xyz.ColumnDefinitions.Add(new(){Width=Flex(1)});
            var cell=new StackPanel{Margin=new Thickness(index==0?0:3,0,index==2?0:3,0)};
            Put(xyz,cell,index);
            return Field(caption,Number(value),cell);
        }
        var x=Axis("X",e.X,0);var y=Axis("Y",e.Y,1);var z=Axis("Z",e.Z,2);transform.Children.Add(xyz);
        var angle=Field("Y rotation (degrees)",Number(e.Rotation),transform);
        var scale=Field("Uniform scale",Number(e.Scale),transform);
        var applyTransform=new StackPanel{Orientation=Orientation.Horizontal};transform.Children.Add(applyTransform);
        Add(applyTransform,"Apply",()=>{
            if(!Parse(x,out var px)||!Parse(y,out var py)||!Parse(z,out var pz)||!Parse(scale,out var ps)||!Parse(angle,out var a))
            {Say("Enter finite numbers for position, rotation, and scale.");return;}
            if((px,py,pz,ps,a)==(e.X,e.Y,e.Z,e.Scale,e.Rotation)){Say("Transform unchanged.");return;}
            ApplyObject("Transform updated. Ctrl+Z to undo.",item=>(item.X,item.Y,item.Z,item.Scale,item.Rotation)=(px,py,pz,ps,a));
        });
        Add(applyTransform,"Reset",()=>{
            if((e.X,e.Y,e.Z,e.Scale,e.Rotation)==(0d,0d,0d,1d,0d))return;
            ApplyObject("Transform reset. Ctrl+Z to undo.",item=>(item.X,item.Y,item.Z,item.Scale,item.Rotation)=(0,0,0,1,0));
        });
        var visual=InspectorSection("Object & Appearance",false);
        var name=Field("Object name",e.Name,visual);var color=Field("Color (#RRGGBB)",e.Color,visual);
        Add(visual,"Apply Appearance",()=>{
            var nextName=name.Text.Trim();var nextColor=color.Text.Trim();
            if((nextName,nextColor)==(e.Name,e.Color)){Say("Appearance unchanged.");return;}
            ApplyObject("Appearance updated. Ctrl+Z to undo.",item=>(item.Name,item.Color)=(nextName,nextColor));
        });
        var roles=InspectorSection("Gameplay Roles & Gravity",false);
        var player=InspectorToggle(roles,"Player (keyboard control)",e.Player);
        var goal=InspectorToggle(roles,"Goal (legacy collectible)",e.Goal);
        var solid=InspectorToggle(roles,"Solid (blocks movement)",e.Solid);
        var gravity=InspectorToggle(roles,"Apply gravity",e.Gravity);
        var spin=InspectorToggle(roles,"Legacy spin",e.Spin);
        InspectorHint(roles,"New behaviors can be added below. Existing roles still work in older scenes.");
        Add(roles,"Apply Roles",()=>{
            var next=(player.IsChecked==true,goal.IsChecked==true,solid.IsChecked==true,gravity.IsChecked==true,spin.IsChecked==true);
            if(next==(e.Player,e.Goal,e.Solid,e.Gravity,e.Spin)){Say("Gameplay roles unchanged.");return;}
            ApplyObject("Gameplay roles updated. Ctrl+Z to undo.",item=>(item.Player,item.Goal,item.Solid,item.Gravity,item.Spin)=next);
        });
        for(var k=0;k<e.Components.Count;k++)ComponentInspector(e.Components[k],k);
        var add=InspectorSection("Add Component");
        InspectorHint(add,"Choose a built-in behavior. Built-ins require no script files or network access.");
        var choices=Enum.GetValues<BehaviorKind>().Where(k=>Behaviors.CanAttach(e,k)).ToArray();
        var types=new ComboBox{ItemsSource=choices,SelectedIndex=choices.Length==0?-1:0,MinHeight=30};
        System.Windows.Automation.AutomationProperties.SetName(types,"Component type");
        add.Children.Add(types);
        var attach=Add(add,"Add Selected",()=>{
            if(types.SelectedItem is not BehaviorKind kind)return;
            ApplyObject($"{BehaviorTitle(kind)} added. Ctrl+Z to undo.",item=>item.Components.Add(Behaviors.Create(kind)));
        });
        attach.IsEnabled=choices.Length!=0;
        if(choices.Length==0)InspectorHint(add,"No built-ins are compatible with this object’s current roles or components.");
    }
    internal void VerifyComponentInspectorForSmoke()
    {
        selected=scene.Entities.First(x=>x.Name=="Mint Beacon").Id;
        Refresh();
        bool Shows(string name)=>inspector.Children.OfType<Expander>().Any(x=>x.Header is TextBlock text&&text.Text==name);
        if(!Shows("Add Component")||!ApplyObject("Test add component.",e=>e.Components.Add(Behaviors.Create(BehaviorKind.Bob)))||
           !Shows("Bob Component"))throw new InvalidOperationException("The component Inspector did not present a working component.");
        Undo();
        if(Current is not { Components.Count:0 }||Shows("Bob Component"))
            throw new InvalidOperationException("The component change did not undo cleanly.");
    }
    static string BehaviorTitle(BehaviorKind kind)=>kind==BehaviorKind.PickUp?"Pick Up":kind.ToString();
    void ComponentInspector(BehaviorComponent component,int index)
    {
        var box=InspectorSection(BehaviorTitle(component.Kind)+" Component");
        var enabled=InspectorToggle(box,"Enabled",component.Enabled);
        var options=new List<(TextBox Text,Func<BehaviorComponent,double,BehaviorComponent> Set)>();
        void Option(string label,double value,Func<BehaviorComponent,double,BehaviorComponent> set)=>options.Add((Field(label,Number(value),box),set));
        switch(component.Kind)
        {
            case BehaviorKind.Spin:
                Option("Speed (−360 to 360°/s)",component.Speed,(c,n)=>c with {Speed=n});
                break;
            case BehaviorKind.Bob:
                Option("Amplitude (0–10 units)",component.Amplitude,(c,n)=>c with {Amplitude=n});
                Option("Period (0.1–60s)",component.Period,(c,n)=>c with {Period=n});
                break;
            case BehaviorKind.Patrol:
                Option("End offset X (−100 to 100)",component.OffsetX,(c,n)=>c with {OffsetX=n});
                Option("End offset Z (−100 to 100)",component.OffsetZ,(c,n)=>c with {OffsetZ=n});
                Option("Period (0.1–60s)",component.Period,(c,n)=>c with {Period=n});
                break;
            case BehaviorKind.PickUp:
                Option("Overlap radius multiplier (0.25–3)",component.Radius,(c,n)=>c with {Radius=n});
                break;
        }
        var actions=new StackPanel{Orientation=Orientation.Horizontal};box.Children.Add(actions);
        Add(actions,"Apply",()=>{
            var updated=component with {Enabled=enabled.IsChecked==true};
            foreach(var option in options)
            {
                if(!Parse(option.Text,out var n)){Say("Enter a finite number in each component field.");return;}
                updated=option.Set(updated,n);
            }
            if(updated==component){Say("Component unchanged.");return;}
            ApplyObject($"{BehaviorTitle(component.Kind)} updated. Ctrl+Z to undo.",item=>item.Components[index]=updated);
        });
        Add(actions,"Remove",()=>ApplyObject($"{BehaviorTitle(component.Kind)} removed. Ctrl+Z to undo.",item=>item.Components.RemoveAt(index)));
    }
    static bool Parse(TextBox t,out double n)=>double.TryParse(t.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&double.IsFinite(n);
    void RefreshCommands()
    {
        var editable=playing is null;
        undoMenu.IsEnabled=editable&&history.CanUndo;
        redoMenu.IsEnabled=editable&&history.CanRedo;
        deleteMenu.IsEnabled=editable&&Current is not null;
        duplicateMenu.IsEnabled=editable&&Current is not null&&scene.Entities.Count<1024;
        var project=folder is null?"Demo":Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        Title=$"{(history.IsDirty?"*":"")}{project} · JellBell Editor {BuildVersion}";
    }
    void Undo()=>Restore(false);
    void Redo()=>Restore(true);
    void Restore(bool redo)
    {
        CancelObjectDrag();
        if(playing is not null)return;
        var result=redo?history.Redo(scene,selected):history.Undo(scene,selected);
        if(result is null)return;
        (scene,selected)=(result.Scene,result.Selection);
        Refresh();Say(redo?"Redid scene edit.":"Undid scene edit.");
    }
    void Duplicate()
    {
        CancelObjectDrag();
        if(playing is not null||Current is not Entity original||scene.Entities.Count>=1024)return;
        history.Record(scene,selected);
        var copy=SceneHistory.Duplicate(original);
        scene.Entities.Insert(scene.Entities.IndexOf(original)+1,copy);selected=copy.Id;
        Refresh();Say($"Duplicated {original.Name}. The duplicate is offset slightly in X/Z.");
    }
    void About()
    {
        MessageBox.Show(this,$"JellBell Editor {BuildVersion}\n\nNative Windows scene editor and local game runtime.\n\nCtrl+O Open  ·  Ctrl+I Import  ·  Ctrl+S Save  ·  Ctrl+D Duplicate\nCtrl+Z Undo  ·  Ctrl+Y Redo  ·  F5 Preview  ·  F6 Run Game\n\nPlay is isolated from edit state; exports require .NET 10 Desktop Runtime.",
            "About JellBell",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    void Shortcuts(object sender,KeyEventArgs e)
    {
        if(objectDrag is not null&&e.Key==Key.Escape){CancelObjectDrag();e.Handled=true;return;}
        if(e.IsRepeat)return;
        var modifiers=Keyboard.Modifiers;
        var textEditing=Keyboard.FocusedElement is TextBox;
        var key=e.Key;
        Action? action=key switch
        {
            Key.S when modifiers==ModifierKeys.Control=>Save,
            Key.O when modifiers==ModifierKeys.Control=>Open,
            Key.I when modifiers==ModifierKeys.Control=>ImportScene,
            Key.Z when !textEditing&&modifiers==ModifierKeys.Control=>Undo,
            Key.Z when !textEditing&&modifiers==(ModifierKeys.Control|ModifierKeys.Shift)=>Redo,
            Key.Y when !textEditing&&modifiers==ModifierKeys.Control=>Redo,
            Key.D when !textEditing&&modifiers==ModifierKeys.Control=>Duplicate,
            Key.Delete when !textEditing&&modifiers==ModifierKeys.None=>Remove,
            Key.F when !textEditing&&modifiers==ModifierKeys.None=>FrameSelected,
            Key.F5 when modifiers==ModifierKeys.None=>TogglePlay,
            Key.F6 when modifiers==ModifierKeys.None=>RunGame,
            _=>null
        };
        if(action is not null){action();e.Handled=true;}
    }
    void SelectVisual(object sender,MouseButtonEventArgs e)
    {
        if(playing is not null)return;
        Guid? found=null;double dist=double.MaxValue;
        VisualTreeHelper.HitTest(viewport,null,result=>{
            if(result is RayMeshGeometry3DHitTestResult hit && hit.ModelHit is GeometryModel3D geo && hits.TryGetValue(geo,out var id) && hit.DistanceToRayOrigin<dist)
            {found=id;dist=hit.DistanceToRayOrigin;}
            return HitTestResultBehavior.Continue;
        },new PointHitTestParameters(e.GetPosition(viewport)));
        if(found.HasValue){selected=found;Refresh();}
        viewport.Focus();
        if(top&&found.HasValue&&Current is Entity target&&target.Shape!="Plane"&&viewport.Camera is OrthographicCamera camera&&viewport.ActualWidth>1)
        {
            var drag=new ObjectDrag(target,e.GetPosition(viewport),target.X,target.Z,camera.Width,viewport.ActualWidth,Scenes.Clone(scene));
            if(viewport.CaptureMouse()){objectDrag=drag;e.Handled=true;}
        }
    }
    void UpdateViewportHint()
    {
        viewportHint.Text=top?"Drag an object to move in X/Z  ·  Shift: 0.25-unit snap  ·  Esc: cancel"
            :"Drag right mouse to orbit  ·  Scroll to zoom  ·  Click a shape to select";
    }
    void UpdateObjectDrag(Point position)
    {
        if(objectDrag is not ObjectDrag d)return;
        var delta=position-d.Start;
        var snap=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
        var (x,z)=TopMove.Project(d.X,d.Z,delta.X,delta.Y,d.ViewWidth,d.ViewportPixels,snap);
        (d.Target.X,d.Target.Z)=(x,z);
        if(poses.TryGetValue(d.Target.Id,out var transform))ApplyPose(d.Target,transform);
        if(x!=d.X||z!=d.Z)status.Text=$"Moving {d.Target.Name}: X {x:F2}  Z {z:F2}{(snap?"  ·  Snapping":"")}.";
    }
    void EndObjectDrag(object sender,MouseButtonEventArgs e)
    {
        if(objectDrag is not ObjectDrag d)return;
        UpdateObjectDrag(e.GetPosition(viewport));
        var changed=d.Target.X!=d.X||d.Target.Z!=d.Z;
        objectDrag=null;viewport.ReleaseMouseCapture();e.Handled=true;
        if(!changed)return;
        history.Record(d.Before,d.Target.Id);
        RefreshInspector();RefreshCommands();
        Say($"Moved {d.Target.Name}. Ctrl+Z to undo.");
    }
    void CancelObjectDrag()
    {
        if(objectDrag is not ObjectDrag d)return;
        objectDrag=null;
        (d.Target.X,d.Target.Z)=(d.X,d.Z);
        if(poses.TryGetValue(d.Target.Id,out var transform))ApplyPose(d.Target,transform);
        if(viewport.IsMouseCaptured)viewport.ReleaseMouseCapture();
        Say($"Move cancelled for {d.Target.Name}.");
    }
    void TogglePlay()
    {
        CancelObjectDrag();
        playing=playing is null?Scenes.Clone(scene):null;
        behaviorPreview=playing is null?null:new BehaviorRuntime(playing);
        velocities.Clear();last=time.Elapsed.TotalSeconds;playButton.Content=playing is null?"▶ Play Preview":"■ Stop Preview";
        playButton.Background=Ink(playing is null?"#313C54":"#633D80");
        Refresh();Say(playing is null?"Stopped. Edit scene unchanged.":"Playing a temporary copy. Built-in behaviors reset when you stop.");
    }
    void FrameSelected()
    {
        if(Current is not Entity item){Say("Select an object to frame.");return;}
        CancelObjectDrag();
        cameraTarget=new Point3D(item.X,item.Y,item.Z);
        zoom=Math.Clamp(item.Scale*3.3,2,30);
        PositionCamera();Say($"Framed {item.Name}.");
    }
    void ResetCamera()
    {
        CancelObjectDrag();orbit=38;zoom=8;cameraTarget=new Point3D(0,.55,0);PositionCamera();
    }
    void PositionCamera()
    {
        if(top){viewport.Camera=new OrthographicCamera(new Point3D(cameraTarget.X,cameraTarget.Y+zoom+2,cameraTarget.Z),new Vector3D(0,-1,0),new Vector3D(0,0,-1),zoom*1.65);return;}
        var r=orbit*Math.PI/180;
        var p=cameraTarget+new Vector3D(Math.Sin(r)*zoom,zoom*.61+.55,Math.Cos(r)*zoom);
        var aim=cameraTarget-p;
        viewport.Camera=new PerspectiveCamera(p,aim,new Vector3D(0,1,0),52);
    }
    void RenderScene()
    {
        render.Children.Clear();hits.Clear();poses.Clear();
        render.Children.Add(new AmbientLight(Color.FromRgb(109,119,142)));
        render.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-2,-5,-3)));
        render.Children.Add(new DirectionalLight(Color.FromRgb(103,139,220),new Vector3D(3,-2,4)));
        foreach(var e in (playing??scene).Entities)
        {
            var brush=Ink(e.Color);
            var mat=new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(brush));
            if(e.Id==selected)mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(95,134,151,245))));
            var pose=new Transform3DGroup();
            pose.Children.Add(new ScaleTransform3D());pose.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,1,0),0)));pose.Children.Add(new TranslateTransform3D());
            var geo=new GeometryModel3D(Mesh(e.Shape),mat){BackMaterial=mat,Transform=pose};
            poses[e.Id]=pose;hits[geo]=e.Id;ApplyPose(e,pose);render.Children.Add(geo);
        }
    }
    internal static void ApplyPose(Entity e,Transform3DGroup t)
    {
        var scale=(ScaleTransform3D)t.Children[0];scale.ScaleX=scale.ScaleZ=e.Scale;scale.ScaleY=e.Shape=="Plane"?.04:e.Scale;
        ((AxisAngleRotation3D)((RotateTransform3D)t.Children[1]).Rotation).Angle=e.Rotation;
        var pos=(TranslateTransform3D)t.Children[2];(pos.OffsetX,pos.OffsetY,pos.OffsetZ)=(e.X,e.Y,e.Z);
    }
    internal static MeshGeometry3D Mesh(string shape)
    {
        var mesh=new MeshGeometry3D();
        void Triangle(Point3D a,Point3D b,Point3D c)
        {
            var n=Vector3D.CrossProduct(b-a,c-a);n.Normalize();
            foreach(var p in new[]{a,b,c}){mesh.TriangleIndices.Add(mesh.Positions.Count);mesh.Positions.Add(p);mesh.Normals.Add(n);}
        }
        void Quad(Point3D a,Point3D b,Point3D c,Point3D d){Triangle(a,b,c);Triangle(a,c,d);}
        var a=new Point3D(-.5,-.5,-.5);var b=new Point3D(.5,-.5,-.5);var c=new Point3D(.5,-.5,.5);var d=new Point3D(-.5,-.5,.5);
        Quad(a,b,c,d);
        if(shape=="Pyramid")
        {
            var p=new Point3D(0,.5,0);
            Triangle(b,a,p);Triangle(c,b,p);Triangle(d,c,p);Triangle(a,d,p);
        }
        else
        {
            var aa=new Point3D(-.5,.5,-.5);var bb=new Point3D(.5,.5,-.5);var cc=new Point3D(.5,.5,.5);var dd=new Point3D(-.5,.5,.5);
            Quad(dd,cc,bb,aa);Quad(b,a,aa,bb);Quad(c,b,bb,cc);Quad(d,c,cc,dd);Quad(a,d,dd,aa);
        }
        mesh.Freeze();return mesh;
    }
    void Frame(object? sender,EventArgs e)
    {
        var now=time.Elapsed.TotalSeconds;var dt=Math.Clamp(now-last,0,.05);last=now;
        if(playing is null)return;
        behaviorPreview?.Step(dt);
        foreach(var obj in playing.Entities){Scenes.Tick(obj,dt,velocities);if(poses.TryGetValue(obj.Id,out var t))ApplyPose(obj,t);}
    }
}
