using Microsoft.UI.Xaml;

namespace Daybook;

public sealed partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.ButtonForegroundColor=Windows.UI.Color.FromArgb(255,73,96,89);
        AppWindow.TitleBar.ButtonBackgroundColor=Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor=Microsoft.UI.Colors.Transparent;
    }
}
