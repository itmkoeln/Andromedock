using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Zeigt vor dem Melden genau, was öffentlich würde. Verschickt selbst nichts.</summary>
public partial class ReportWindow : Window
{
    private readonly Action<string> _open;

    /// <param name="open">Öffnet eine Adresse im Browser.</param>
    public ReportWindow(string report, Action<string>? open = null)
    {
        InitializeComponent();
        _open = open ?? OpenLink;
        Report.Text = report;
        MailButton.Visibility = HelpLinks.Mail is null ? Visibility.Collapsed : Visibility.Visible;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => Description.Focus();
    }

    public static void OpenLink(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception e) { MessageBox.Show(e.Message, "Andromedock", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnDescriptionChanged(object sender, TextChangedEventArgs e) => SendButton.IsEnabled = Description.Text.Trim().Length >= 5;

    private void OnSendClick(object sender, RoutedEventArgs e)
    {
        Copy(); // falls der Bericht für die Adresse zu lang ist
        _open(ProblemReport.LinkFor(Description.Text, Report.Text));
        Close();
    }

    private void OnMailClick(object sender, RoutedEventArgs e)
    {
        Copy();
        string body = Uri.EscapeDataString(Description.Text.Trim() + "\n\n" + T("Bitte füge hier den Bericht aus der Zwischenablage ein (Strg+V)."));
        _open($"mailto:{HelpLinks.Mail}?subject=Andromedock&body={body}");
        Close();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
        => CopyButton.Content = Copy() ? T("Bericht kopiert") : T("Zwischenablage belegt, nochmal klicken");

    private bool Copy()
    {
        try
        {
            Clipboard.SetText(ProblemReport.Body(Description.Text, Report.Text).Trim());
            return true;
        }
        catch (ExternalException) { return false; }
    }
}
