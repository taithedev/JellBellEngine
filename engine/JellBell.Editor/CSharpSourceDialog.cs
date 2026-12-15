using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JellBell.Editor;

internal sealed class CSharpSourceDialog : Window
{
    private readonly TextBox code;
    internal string Source=>code.Text;
    internal CSharpSourceDialog(string filename,string source,bool review)
    {
        Title=filename+(review?" · Review C# before running":" · C# Editor");
        Width=850;Height=610;MinWidth=535;MinHeight=400;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(29,33,42));Foreground=Brushes.White;
        var root=new DockPanel {Margin=new Thickness(16)};
        var banner=new TextBlock {Text=review?
            "Only run code you wrote or reviewed. C# runs with your normal PC permissions. A separate process and time limit are not a security sandbox.":
            "Project-local C# source. Saving doesn't compile or run it.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,9)};
        DockPanel.SetDock(banner,Dock.Top);root.Children.Add(banner);
        var footer=new DockPanel {Margin=new Thickness(0,10,0,0)};
        var action=new Button {Content=review?"Run trusted C#":"Save source",Padding=new Thickness(13,6,13,6),IsDefault=!review,Margin=new Thickness(8,0,0,0)};
        var cancel=new Button {Content="Cancel",Padding=new Thickness(13,6,13,6),IsCancel=true,IsDefault=review};
        var size=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(action,Dock.Right);footer.Children.Add(action);
        DockPanel.SetDock(cancel,Dock.Right);footer.Children.Add(cancel);footer.Children.Add(size);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        code=new TextBox {Text=source,IsReadOnly=review,AcceptsReturn=true,AcceptsTab=true,
            FontFamily=new FontFamily("Consolas"),FontSize=14,TextWrapping=TextWrapping.NoWrap,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(9)};
        root.Children.Add(code);Content=root;
        action.Click+=(_,_)=>DialogResult=true;
        code.TextChanged+=(_,_)=>Update();Update();
        if(review)cancel.Focus();else code.Focus();
        void Update()
        {
            var bytes=Encoding.UTF8.GetByteCount(code.Text);
            size.Text=$"{bytes:N0} / {CSharpScriptFiles.MaxBytes:N0} UTF-8 bytes";
            action.IsEnabled=bytes<=CSharpScriptFiles.MaxBytes&&!string.IsNullOrWhiteSpace(code.Text);
        }
    }
}

internal sealed class ScriptProgressDialog : Window
{
    private readonly CancellationTokenSource cancellation=new();
    private bool finished;
    internal string? Result {get;private set;}
    internal Exception? Failure {get;private set;}
    internal ScriptProgressDialog(Func<CancellationToken,Task<string>> run)
    {
        Width=430;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;Title="Running project C#";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var frame=new StackPanel{Margin=new Thickness(18)};
        var status=new TextBlock{Text="Building and running the reviewed script.",TextWrapping=TextWrapping.Wrap};
        var cancel=new Button{Content="Cancel",Margin=new Thickness(0,10,0,0),HorizontalAlignment=HorizontalAlignment.Right,Padding=new Thickness(12,5,12,5)};
        cancel.Click+=(_,_)=>Cancel();frame.Children.Add(status);frame.Children.Add(cancel);Content=frame;
        Closing+=(_,e)=>{if(!finished){e.Cancel=true;Cancel();}};
        Loaded+=async (_,_)=>{
            try{Result=await run(cancellation.Token);}
            catch(Exception error){Failure=error;}
            finally{finished=true;cancellation.Dispose();DialogResult=Failure is null;}
        };
        void Cancel(){cancellation.Cancel();cancel.IsEnabled=false;status.Text="Stopping the script…";}
    }
}

internal sealed class NewScriptNameDialog : Window
{
    private readonly TextBox name=new() {Text="SceneGenerator",MaxLength=56,Padding=new Thickness(6),Margin=new Thickness(0,6,0,10)};
    internal string ScriptName=>name.Text.Trim();
    internal NewScriptNameDialog(string? suggestion=null,string language="C#")
    {
        if(!string.IsNullOrWhiteSpace(suggestion))name.Text=suggestion;
        Title="New "+language+" Script";Width=405;SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var frame=new StackPanel {Margin=new Thickness(18)};
        frame.Children.Add(new Label{Content=language=="Lua"?"Script name (without .lua)":"Script name (without .cs)",Target=name});frame.Children.Add(name);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=new Button{Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,8,0),Padding=new Thickness(10,5,10,5)};
        var create=new Button{Content="Create",IsDefault=true,Padding=new Thickness(10,5,10,5)};
        create.Click+=(_,_)=>DialogResult=true;footer.Children.Add(cancel);footer.Children.Add(create);frame.Children.Add(footer);Content=frame;
        name.SelectAll();name.Focus();
    }
}
