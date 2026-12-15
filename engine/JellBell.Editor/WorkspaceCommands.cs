using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JellBell.Editor;

public sealed partial class EditorWindow
{
    private void NewWorkspaceScene()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play Preview before starting a scene.");return;}
        if(history.IsDirty && MessageBox.Show(this,"Start a blank scene? Your current scene stays available through Undo until you save.",
            "New Scene",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        history.Record(scene,selected);scene=new SceneDocument();selected=null;Refresh();ResetCamera();
        Say("Blank scene ready. Add objects, or browse an example. Nothing was written to disk.");
    }

    private void SaveWorkspaceSceneCopy()
    {
        if(playing is not null||folder is not string project){Say("Open a saved project and stop Play Preview before saving a scene copy.");return;}
        var dialog=new WorkspaceNameDialog("Save Scene Copy","This creates a new scene in Scenes without replacing the active scene.","New Scene"){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        try
        {
            var path=ProjectWorkspace.SaveCopy(project,dialog.EntryName,scene);
            assetPath="Scenes";RefreshProject();
            Say("Saved Scenes/"+Path.GetFileName(path)+". The active scene was not replaced.");
        }
        catch(Exception ex){Say("Scene copy was not saved: "+ex.Message);}
    }

    private void AddWorkspaceFolder()
    {
        if(playing is not null||folder is not string project){Say("Open a saved project and stop Play Preview first.");return;}
        var parent=assetPath.Length==0?"Assets":assetPath;
        var root=parent.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)[0];
        if(!new[]{"Assets","Scenes","Scripts"}.Contains(root,StringComparer.OrdinalIgnoreCase))
        {Say("Choose Assets, Scenes, or Scripts to create a folder.");return;}
        var dialog=new WorkspaceNameDialog("New Project Folder","Create a folder under "+parent+".","New Folder"){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        try { _=ProjectWorkspace.AddFolder(project,parent,dialog.EntryName);assetPath=parent;RefreshProject();Say("Created "+parent+" / "+dialog.EntryName+"."); }
        catch(Exception ex){Say("Folder was not created: "+ex.Message);}
    }

    private sealed class WorkspaceNameDialog:Window
    {
        private readonly TextBox name;
        internal string EntryName=>name.Text.Trim();
        internal WorkspaceNameDialog(string title,string prompt,string suggested)
        {
            Title=title;Width=420;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            var pane=new StackPanel{Margin=new Thickness(17)};
            pane.Children.Add(new TextBlock{Text=prompt,TextWrapping=TextWrapping.Wrap});
            name=new TextBox{Text=suggested,Margin=new Thickness(0,9,0,10),Padding=new Thickness(6),MaxLength=48};
            System.Windows.Automation.AutomationProperties.SetName(name,"Name");
            pane.Children.Add(name);
            var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=new Button{Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,8,0),Padding=new Thickness(10,5,10,5)};
            var create=new Button{Content="Create",IsDefault=true,Padding=new Thickness(10,5,10,5)};
            create.Click+=(_,_)=>DialogResult=true;
            footer.Children.Add(cancel);footer.Children.Add(create);pane.Children.Add(footer);Content=pane;
            Loaded+=(_,_)=>{name.SelectAll();name.Focus();};
        }
    }
}
