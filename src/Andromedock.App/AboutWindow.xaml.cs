using System.IO;
using System.Reflection;
using System.Windows;

namespace Andromedock.App;

public partial class AboutWindow : Window
{
    private readonly Action<string> _open;

    public AboutWindow(Action<string>? open = null)
    {
        InitializeComponent();
        _open = open ?? ReportWindow.OpenLink;
        VersionText.Text = F($"Version {Updater.CurrentVersion}");
        CopyrightText.Text = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnSourceClick(object sender, RoutedEventArgs e) => _open("https://github.com/itmkoeln/Andromedock");

    private void OnLicensesClick(object sender, RoutedEventArgs e) => _open(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"));
}
