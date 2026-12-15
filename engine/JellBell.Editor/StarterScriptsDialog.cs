using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JellBell.Editor;

internal sealed class StarterScriptsDialog:Window
{
    internal StarterScriptTemplate? Chosen {get;private set;}
    internal StarterScriptsDialog(Window owner)
    {
        Owner=owner;Title="JellBell · Starter Scripts";Width=790;Height=560;MinWidth=540;MinHeight=390;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(26,31,42));Foreground=Brushes.White;
        var root=new DockPanel{Margin=new Thickness(15)};
        var hint=new TextBlock{Text="Choose a working starter. It will be saved under Scripts and opened for editing. Nothing runs automatically.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,9)};
        DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
        var language=new ComboBox{ItemsSource=new[]{"All languages","Lua","C#"},SelectedIndex=0,Margin=new Thickness(0,0,0,8)};
        System.Windows.Automation.AutomationProperties.SetName(language,"Script language");
        DockPanel.SetDock(language,Dock.Top);root.Children.Add(language);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
        var cancel=new Button{Content="Cancel",IsCancel=true,Padding=new Thickness(11,5,11,5),Margin=new Thickness(0,0,8,0)};
        var add=new Button{Content="Create script",IsDefault=true,IsEnabled=false,Padding=new Thickness(11,5,11,5)};
        footer.Children.Add(cancel);footer.Children.Add(add);DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(200)});
        grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var list=new ListBox{DisplayMemberPath=nameof(StarterScriptTemplate.Name),Background=new SolidColorBrush(Color.FromRgb(22,28,37)),Foreground=Brushes.White};
        System.Windows.Automation.AutomationProperties.SetName(list,"Starter scripts");
        grid.Children.Add(list);
        var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch};
        Grid.SetColumn(splitter,1);grid.Children.Add(splitter);
        var details=new DockPanel{Margin=new Thickness(8,0,0,0)};
        var about=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(about,Dock.Top);details.Children.Add(about);
        var sample=new TextBox{IsReadOnly=true,FontFamily=new FontFamily("Consolas"),FontSize=13,
            AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        System.Windows.Automation.AutomationProperties.SetName(sample,"Starter script source");
        details.Children.Add(sample);Grid.SetColumn(details,2);grid.Children.Add(details);root.Children.Add(grid);Content=root;
        language.SelectionChanged+=(_,_)=>Filter();
        list.SelectionChanged+=(_,_)=>{
            var selected=list.SelectedItem as StarterScriptTemplate;
            about.Text=selected is null?"Choose a script to see what it does.":selected.Description;
            sample.Text=selected?.Source??""; add.IsEnabled=selected is not null;
        };
        add.Click+=(_,_)=>{if(list.SelectedItem is StarterScriptTemplate choice){Chosen=choice;DialogResult=true;}};
        Filter();
        void Filter()
        {
            list.ItemsSource=StarterScriptsCatalog.All.Where(entry=>language.SelectedIndex switch
                {1=>entry.Language==StarterScriptLanguage.Lua,2=>entry.Language==StarterScriptLanguage.CSharp,_=>true}).ToArray();
            if(list.Items.Count>0)list.SelectedIndex=0;
        }
    }
}

public sealed partial class EditorWindow
{
    private void AddStarterScript()
    {
        CancelObjectDrag();
        if(playing is not null||folder is not string project){Say("Open a saved project and stop Play Preview first.");return;}
        var picker=new StarterScriptsDialog(this);
        if(picker.ShowDialog()!=true||picker.Chosen is not StarterScriptTemplate template)return;
        try
        {
            var suggested=Path.GetFileNameWithoutExtension(template.FileName);
            string path;
            if(template.Language==StarterScriptLanguage.CSharp)
            {
                var name=new NewScriptNameDialog(suggested){Owner=this};
                if(name.ShowDialog()!=true)return;
                path=CSharpScriptFiles.Create(project,name.ScriptName,template.Source);
            }
            else
            {
                var name=new NewScriptNameDialog(suggested,"Lua"){Owner=this};
                if(name.ShowDialog()!=true)return;
                path=ProjectLuaSource.CreateAuthored(project,name.ScriptName,template.Source);
            }
            assetPath="Scripts";
            RefreshProject();
            if(template.Language==StarterScriptLanguage.CSharp)EditCSharpPath(project,path);
            else OpenLua(path,false);
            Say("Created Scripts/"+Path.GetFileName(path)+". Review it before running.");
        }
        catch(Exception ex){Say("Could not create the starter script: "+ex.Message);}
    }
}
