using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;

namespace JellBell.Editor;

internal sealed class ExampleBrowserDialog : Window
{
    private static Brush Ink(string value)=>(Brush)new BrushConverter().ConvertFromString(value)!;
    private static readonly Brush Back=Ink("#11131A"), Panel=Ink("#1A1E28"), Line=Ink("#41495D"),
        Text=Ink("#F3F5FA"), Muted=Ink("#C1CCDF"), Accent=Ink("#C0A9FF");
    private readonly ExampleCatalog? catalog;
    private readonly TextBox search=new(){MaxLength=120,Padding=new Thickness(9,5,9,5)};
    private readonly ComboBox categories=new(){MinWidth=152};
    private readonly ListBox results=new(){DisplayMemberPath="Title"};
    private readonly TextBlock heading=new(){FontSize=24,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock description=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock summary=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    private readonly Canvas preview=new(){Height=220,Background=Back,ClipToBounds=true};
    private readonly Button import=new(){Content="Import selected example",IsEnabled=false};
    private SceneDocument? candidate;
    internal SceneDocument? SelectedScene{get;private set;}
    internal string? SelectedTitle{get;private set;}

    internal ExampleBrowserDialog(Window owner)
    {
        Owner=owner;Title="JellBell Engine · Scene examples";Width=920;Height=640;MinWidth=650;MinHeight=480;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Back;Foreground=Text;
        FontFamily=owner.FontFamily;FontSize=14;
        var shell=new DockPanel{Margin=new Thickness(17)};
        var intro=new StackPanel{Margin=new Thickness(0,0,0,11)};
        intro.Children.Add(new TextBlock{Text="SCENE LIBRARY",Foreground=Accent,FontSize=11,FontWeight=FontWeights.Bold});
        intro.Children.Add(new TextBlock{Text="Example scenes",Foreground=Text,FontSize=29,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,3,0,2)});
        intro.Children.Add(new TextBlock{Text="Preview an example, then import it into the editor. The pack contains only scene data.",Foreground=Muted,TextWrapping=TextWrapping.Wrap});
        DockPanel.SetDock(intro,Dock.Top);shell.Children.Add(intro);

        var filter=new DockPanel{Margin=new Thickness(0,0,0,10)};
        DockPanel.SetDock(filter,Dock.Top);shell.Children.Add(filter);
        DockPanel.SetDock(categories,Dock.Right);categories.Margin=new Thickness(8,0,0,0);filter.Children.Add(categories);
        search.Background=Panel;search.BorderBrush=Line;search.Foreground=Text;search.CaretBrush=Text;filter.Children.Add(search);
        AutomationProperties.SetName(search,"Search example scenes by title, category or description");
        AutomationProperties.SetName(categories,"Filter by example category");

        var footer=new DockPanel{Margin=new Thickness(0,11,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);shell.Children.Add(footer);
        var close=new Button{Content="Cancel",IsCancel=true};StyleButton(close);StyleButton(import);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        actions.Children.Add(import);actions.Children.Add(close);
        DockPanel.SetDock(actions,Dock.Right);footer.Children.Add(actions);
        status.Foreground=Muted;AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        footer.Children.Add(status);

        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.35,GridUnitType.Star)});
        shell.Children.Add(grid);
        results.Background=Panel;results.Foreground=Text;results.BorderBrush=Line;results.Margin=new Thickness(0,0,10,0);
        ScrollViewer.SetCanContentScroll(results,true);VirtualizingPanel.SetIsVirtualizing(results,true);
        VirtualizingPanel.SetVirtualizationMode(results,VirtualizationMode.Recycling);
        AutomationProperties.SetName(results,"Example scenes");grid.Children.Add(results);

        var detail=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetColumn(detail,1);grid.Children.Add(detail);
        var blocks=new StackPanel{Margin=new Thickness(10,0,6,0)};
        heading.Foreground=Text;description.Foreground=Muted;summary.Foreground=Muted;
        heading.Margin=new Thickness(0,0,0,6);description.Margin=new Thickness(0,0,0,8);
        preview.Margin=new Thickness(0,4,0,8);AutomationProperties.SetName(preview,"Top-down scene preview");
        foreach(var element in new UIElement[]{heading,description,preview,summary})blocks.Children.Add(element);
        detail.Content=blocks;
        Content=shell;

        try{catalog=ExampleCatalog.OpenEmbedded();}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            heading.Text="Example pack unavailable";description.Text="This installation is missing the embedded scene pack or could not verify it.";
            status.Text="The rest of the editor still works.";search.IsEnabled=categories.IsEnabled=results.IsEnabled=false;
            return;
        }
        categories.ItemsSource=new[]{"All categories"}.Concat(catalog.Entries.Select(e=>e.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)).ToArray();
        categories.SelectedIndex=0;
        search.TextChanged+=(_,_)=>Filter();
        categories.SelectionChanged+=(_,_)=>Filter();
        results.SelectionChanged+=(_,_)=>ShowSelection();
        preview.SizeChanged+=(_,_)=>DrawPreview();
        import.Click+=(_,_)=>Import();
        results.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&import.IsEnabled){e.Handled=true;Import();}};
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;search.Focus();search.SelectAll();}
        };
        Loaded+=(_,_)=>search.Focus();
        Closed+=(_,_)=>catalog.Dispose();
        Filter();
    }

    private static void StyleButton(Button b)
    {b.Background=Panel;b.Foreground=Text;b.BorderBrush=Line;b.Padding=new Thickness(9,5,9,5);b.Margin=new Thickness(7,0,0,0);}

    private void Filter()
    {
        if(catalog is null)return;
        var chosen=(results.SelectedItem as ExampleEntry)?.Id;
        var terms=search.Text.Split((char[]?)null,StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        var category=categories.SelectedIndex>0?categories.SelectedItem as string:null;
        var rows=catalog.Entries.Where(e=>
            (category is null||category.Equals(e.Category,StringComparison.OrdinalIgnoreCase))&&terms.All(term=>
                e.Title.Contains(term,StringComparison.OrdinalIgnoreCase)||e.Category.Contains(term,StringComparison.OrdinalIgnoreCase)||
                e.Description.Contains(term,StringComparison.OrdinalIgnoreCase)||e.Id.Contains(term,StringComparison.OrdinalIgnoreCase))).ToArray();
        status.Text=$"{rows.Length:N0} of {catalog.Entries.Count:N0} examples";
        results.ItemsSource=rows;
        results.SelectedItem=rows.FirstOrDefault(x=>x.Id==chosen)??rows.FirstOrDefault();
        if(rows.Length==0)ShowSelection();
    }

    private void ShowSelection()
    {
        candidate=null;import.IsEnabled=false;preview.Children.Clear();
        if(catalog is null||results.SelectedItem is not ExampleEntry entry)
        {
            heading.Text="No matching example";description.Text="Change the search or category filter.";summary.Text="";return;
        }
        heading.Text=entry.Title;description.Text=entry.Category+" · "+entry.Description;summary.Text="";
        try
        {
            candidate=catalog.Load(entry);
            var entries=candidate.Entities;
            var shapeNames=entries.GroupBy(x=>x.Shape).Select(g=>$"{g.Count():N0} {g.Key.ToLowerInvariant()}{(g.Count()!=1?"s":"")}");
            summary.Text=$"{entries.Count:N0} objects   ·   {string.Join(", ",shapeNames)}\n"+
                $"{entries.Count(x=>x.Solid):N0} solid   ·   {entries.Count(x=>x.Goal):N0} goals   ·   "+
                (entries.Any(x=>x.Player)?"Playable spawn":"No player spawn");
            DrawPreview();import.IsEnabled=true;
        }
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException or InvalidOperationException)
        {
            summary.Text="This example could not be validated and cannot be imported.";
        }
    }
    private void DrawPreview()
    {
        preview.Children.Clear();
        if(candidate is null||preview.ActualWidth<20||preview.ActualHeight<20)return;
        var entities=candidate.Entities.Where(e=>e.Shape!="Plane").Take(160).ToArray();
        if(entities.Length==0)return;
        double width=preview.ActualWidth,height=preview.ActualHeight;
        double minX=entities.Min(e=>e.X),maxX=entities.Max(e=>e.X);
        double minZ=entities.Min(e=>e.Z),maxZ=entities.Max(e=>e.Z);
        double scale=Math.Min((width-36)/Math.Max(5,maxX-minX),(height-36)/Math.Max(5,maxZ-minZ));
        double centerX=(minX+maxX)/2,centerZ=(minZ+maxZ)/2;
        for(double x=12;x<width;x+=18)preview.Children.Add(new Line{X1=x,X2=x,Y1=0,Y2=height,Stroke=Line,Opacity=.19});
        for(double y=12;y<height;y+=18)preview.Children.Add(new Line{X1=0,X2=width,Y1=y,Y2=y,Stroke=Line,Opacity=.19});
        foreach(var e in entities.OrderBy(e=>e.Player))
        {
            var size=Math.Clamp(10*e.Scale,6,22);
            Shape marker=e.Shape=="Pyramid"?new Polygon{Points=new PointCollection{new Point(size/2,0),new Point(size,size),new Point(0,size)}}
                : e.Player?new Ellipse():new Rectangle();
            marker.Width=size;marker.Height=size;marker.ToolTip=e.Name;
            marker.Fill=Ink(e.Color);marker.Stroke=e.Player?Accent:Line;marker.StrokeThickness=e.Player?2:1;
            Canvas.SetLeft(marker,width/2+(e.X-centerX)*scale-size/2);
            Canvas.SetTop(marker,height/2+(e.Z-centerZ)*scale-size/2);
            preview.Children.Add(marker);
        }
    }
    private void Import()
    {
        if(catalog is null||candidate is null||results.SelectedItem is not ExampleEntry entry)return;
        SelectedScene=Scenes.Clone(candidate);SelectedTitle=entry.Title;DialogResult=true;
    }
}
