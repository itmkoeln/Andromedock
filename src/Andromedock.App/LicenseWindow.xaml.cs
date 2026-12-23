using System.Windows;
using Andromedock.Core.Setup;

namespace Andromedock.App;

public partial class LicenseWindow : Window
{
    public LicenseWindow(SetupPlan plan)
    {
        InitializeComponent();
        Heading.Text = $"{plan.Profile.Name} einrichten";
        Summary.Text = $"Andromedock lädt {plan.DownloadBytes / 1e9:0.0} GB direkt von Google und braucht dafür etwa {plan.DiskBytes / 1e9:0} GB Platz. "
            + "Dafür gilt diese Lizenz von Google:";
        LicenseText.Text = string.Join("\n\n", plan.Licenses);
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
