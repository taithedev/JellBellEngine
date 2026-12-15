using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace JellBell.Editor;

public sealed partial class EditorWindow
{
    private string? selectedDotnet;

    private void BrowseExamples()
    {
        CancelObjectDrag();
        if(playing is not null){Say("Stop Play Preview before loading an example.");return;}
        try
        {
            var window=new ExampleBrowserDialog(this);
            if(window.ShowDialog()!=true||window.SelectedScene is not SceneDocument next)return;
            history.Record(scene,selected);scene=next;selected=null;Refresh();
            Say("Loaded "+window.SelectedTitle+" as an editable scene. Ctrl+Z undoes this; Save keeps it.");
        }
        catch(Exception ex){Say("Could not open examples: "+ex.Message);}
    }

    private OpenFileDialog? PickCSharp(string title)
    {
        if(playing is not null||folder is null){Say("Open a saved project and stop Play Preview first.");return null;}
        var root=Path.Combine(folder,"Scripts");
        if(!Directory.Exists(root)){Say("Use Game → New C# Script to create a Scripts folder.");return null;}
        var dialog=new OpenFileDialog{Title=title,Filter="C# source (*.cs)|*.cs",InitialDirectory=root,
            CheckFileExists=true,CheckPathExists=true,Multiselect=false};
        return dialog.ShowDialog(this)==true?dialog:null;
    }

    private void NewCSharpScript()
    {
        CancelObjectDrag();
        if(playing is not null||folder is null){Say("Open a saved project and stop Play Preview before creating a script.");return;}
        var project=folder;
        var dialog=new NewScriptNameDialog {Owner=this};
        if(dialog.ShowDialog()!=true)return;
        try
        {
            var path=CSharpScriptFiles.Create(project,dialog.ScriptName);
            RefreshProject();
            Say("Created Scripts/"+Path.GetFileName(path)+". Edit it, then run it explicitly from Game.");
            EditCSharpPath(project,path);
        }
        catch(Exception ex){Say("Could not create the C# script: "+ex.Message);}
    }

    private void EditCSharpScript()
    {
        CancelObjectDrag();
        if(PickCSharp("Edit a local C# script") is { } pick&&folder is string project)
            EditCSharpPath(project,pick.FileName);
    }

    private void EditCSharpPath(string project,string path)
    {
        try
        {
            var source=CSharpScriptFiles.Read(project,path);
            var view=new CSharpSourceDialog(Path.GetFileName(path),source.Text,false){Owner=this};
            if(view.ShowDialog()!=true)return;
            CSharpScriptFiles.Save(project,source.Path,view.Source,source.Sha256);
            Say("Saved C# source. Saving code doesn't run it.");
        }
        catch(Exception ex){Say("Could not edit C# source: "+ex.Message);}
    }

    private string? ResolveDotnet()
    {
        if(selectedDotnet is not null&&File.Exists(selectedDotnet))return selectedDotnet;
        var installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe");
        if(File.Exists(installed))return selectedDotnet=installed;
        var picker=new OpenFileDialog{Title="Select dotnet.exe from your installed .NET 10 SDK",
            Filter="dotnet.exe|dotnet.exe",CheckPathExists=true,CheckFileExists=true};
        if(picker.ShowDialog(this)==true)return selectedDotnet=picker.FileName;
        Say("C# scripts need the x64 .NET 10 SDK, not just the Desktop Runtime.");
        return null;
    }

    private async void RunCSharp(bool preview)
    {
        CancelObjectDrag();
        if(PickCSharp(preview?"Review C# for a game preview":"Review C# scene commands") is not { } pick||
            folder is not string project||ResolveDotnet() is not string dotnet)return;
        try
        {
            var source=await TrustedCSharpRunner.CaptureSourceAsync(dotnet,project,pick.FileName);
            if(folder!=project||playing is not null){Say("The project or Play state changed. Pick the script again.");return;}
            var review=new CSharpSourceDialog(Path.GetFileName(pick.FileName),source.Text,true){Owner=this};
            if(review.ShowDialog()!=true)return;
            var operation=new ScriptProgressDialog(ct=>TrustedCSharpRunner.RunAsync(dotnet,project,pick.FileName,source.Sha256,ct)){Owner=this};
            if(operation.ShowDialog()!=true||operation.Result is null)
            {
                Say(operation.Failure is OperationCanceledException?"Canceled the C# script. No scene changes applied.":
                    "C# didn't change the scene: "+(operation.Failure?.Message??"No output."));
                return;
            }
            var commands=ScriptSceneCommands.Parse(operation.Result);
            var proposed=ApplyScriptScene.Build(scene,commands);
            if(preview)
            {
                new GameWindow(proposed,GameSettings.Load(project)){Owner=this}.ShowDialog();
                Say("C# preview closed. The editable scene was not changed.");
            }
            else
            {
                if(MessageBox.Show(this,$"Apply {commands.Count} scene commands? Ctrl+Z can undo all of them together.",
                    "Apply script changes",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                history.Record(scene,selected);scene=proposed;Refresh();
                Say($"Applied {commands.Count} C# scene commands. Ctrl+Z undoes them together; Save writes the scene.");
            }
        }
        catch(Exception ex){Say("C# script stopped without applying scene changes: "+ex.Message);}
    }
}
