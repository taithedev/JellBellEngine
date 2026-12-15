using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JellBell.Editor;

internal sealed class LuaTextDialog : Window
{
    private readonly TextBox _code;
    internal string Source => _code.Text;

    internal LuaTextDialog(string filename,string source)
    {
        Title=filename+" · Lua Source"; MinWidth=500; MinHeight=375; Width=760; Height=540;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(29,33,42)); Foreground=Brushes.White;
        var root=new DockPanel {Margin=new Thickness(14)};
        var footer=new DockPanel {Margin=new Thickness(0,8,0,0)};
        var save=new Button {Content="Save source",Padding=new Thickness(12,5,12,5),IsDefault=true,Margin=new Thickness(8,0,0,0)};
        var cancel=new Button {Content="Cancel",Padding=new Thickness(12,5,12,5),IsCancel=true};
        var size=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(save,Dock.Right); footer.Children.Add(save);
        DockPanel.SetDock(cancel,Dock.Right); footer.Children.Add(cancel);footer.Children.Add(size);
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var hint = new TextBlock {Text="Local Lua source · Saving does not run the script.",Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
        _code=new TextBox {Text=source,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.NoWrap,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            FontFamily=new FontFamily("Consolas"),FontSize=14,MaxLength=ProjectLuaSource.MaximumBytes,Padding=new Thickness(10)};
        root.Children.Add(_code);Content=root;
        _code.TextChanged+=(_,_)=>Update();
        save.Click+=(_,_)=>DialogResult=true;
        Update();
        void Update()
        {
            var bytes=Encoding.UTF8.GetByteCount(_code.Text);
            size.Text=$"{bytes:N0} / {ProjectLuaSource.MaximumBytes:N0} UTF-8 bytes";
            save.IsEnabled=bytes<=ProjectLuaSource.MaximumBytes&&!string.IsNullOrWhiteSpace(_code.Text);
        }
    }
}
