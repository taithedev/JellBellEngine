using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JellBell.Editor;

internal sealed class GameSettingsDialog : Window
{
    private readonly TextBox _title = new() { MaxLength=80 };
    private readonly TextBox _width = new() { MaxLength=4 };
    private readonly TextBox _height = new() { MaxLength=4 };
    private readonly TextBox _speed = new() { MaxLength=6 };
    private readonly TextBlock _error = new() { TextWrapping=TextWrapping.Wrap,Foreground=Brushes.OrangeRed,Margin=new Thickness(0,8,0,0) };

    internal GameSettings? Settings { get; private set; }
    internal GameSettingsDialog(GameSettings current)
    {
        Title="Game Settings"; Width=420; SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(24,30,40)); Foreground=Brushes.White;
        var format=CultureInfo.InvariantCulture;
        _title.Text=current.Title; _width.Text=current.Width.ToString(format);
        _height.Text=current.Height.ToString(format); _speed.Text=current.PlayerSpeed.ToString(format);
        var panel=new StackPanel {Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock {Text="Window title, start size, and movement speed for Run Game and exports.",
            Margin=new Thickness(0,0,0,12),TextWrapping=TextWrapping.Wrap});
        Add("Game title",_title);
        Add("Window width",_width);
        Add("Window height",_height);
        Add("Player speed",_speed);
        panel.Children.Add(_error);
        var footer=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var cancel=new Button {Content="Cancel",IsCancel=true,Padding=new Thickness(12,5,12,5),Margin=new Thickness(0,0,8,0)};
        var save=new Button {Content="Save settings",IsDefault=true,Padding=new Thickness(12,5,12,5)};
        save.Click+=(_,_)=>Commit();
        footer.Children.Add(cancel);footer.Children.Add(save);panel.Children.Add(footer);
        Content=panel;
        _title.Focus();
        void Add(string text,TextBox field)
        {
            var label=new Label {Content=text,Target=field,Foreground=Brushes.White,Padding=new Thickness(0,5,0,2)};
            panel.Children.Add(label);field.Padding=new Thickness(7,5,7,5);panel.Children.Add(field);
        }
    }

    private void Commit()
    {
        if (!int.TryParse(_width.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var width)||
            !int.TryParse(_height.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var height)||
            !double.TryParse(_speed.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var speed))
        { _error.Text="Enter whole numbers for the size and a decimal number for speed.";return; }
        try { Settings=new GameSettings(_title.Text,width,height,speed).Validate();DialogResult=true; }
        catch(InvalidDataException ex) { _error.Text=ex.Message; }
    }
}
