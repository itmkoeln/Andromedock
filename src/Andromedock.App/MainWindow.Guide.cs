using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Andromedock.Core;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;
using Andromedock.Core.Setup;

namespace Andromedock.App;

/// <summary>Begleitet den ersten Start bis zum ersten Spiel.</summary>
public partial class MainWindow
{
    private static AndroidProfile FirstAndroid => AndroidProfile.Android14; // darauf sind die meisten Spiele erprobt
    private bool _restartNeeded;

    private bool NeedsGuide => !IsLocked && !AppSettings.Load(AppSettings.DefaultPath).GuideDone;

    private void ShowGuide()
    {
        RefreshGuide();
        ShowOnly(GuideView);
        _atHome = true;
    }

    private void RefreshGuide()
    {
        var sdk = AndroidSdk.Default;
        bool ready = AndroidProfile.All.Any(sdk.IsReady);
        double free = (AndroidMove.DriveOf(AndroidMove.Default.Place)?.AvailableFreeSpace ?? 0) / 1e9;
        var pc = new PcFacts(Environment.OSVersion.Version.Build, RuntimeInformation.OSArchitecture == Architecture.X64, HardwareInfo.RamGb, free,
            WhpxSetup.IsVirtualizationOffInFirmware, WhpxSetup.IsActive);
        var state = Guide.For(pc, ready, needsDownload: !sdk.HasPackage(FirstAndroid.SystemImage));

        ShowStep(GuidePc, GuidePcMark, GuideStep.Pc, state.Step);
        ShowStep(GuideHypervisor, GuideHypervisorMark, GuideStep.Hypervisor, state.Step);
        ShowStep(GuideAndroid, GuideAndroidMark, GuideStep.Android, state.Step);
        ShowStep(GuideGame, GuideGameMark, GuideStep.FirstGame, state.Step);

        GuidePcText.Text = state.Problem.Length > 0 ? state.Problem : F($"{pc.RamGb:0} GB Arbeitsspeicher, {free:0} GB frei. Das passt.") + (state.Warning.Length > 0 ? " " + state.Warning : "");
        GuidePcText.SetResourceReference(TextBlock.ForegroundProperty, state.Problem.Length > 0 ? "Blocked" : "Muted");
        GuideHypervisorText.Text = pc.HasHypervisor ? T("Windows kann Android beschleunigen.")
            : _restartNeeded ? T("Eingeschaltet. Speichere deine Arbeit und starte den PC neu. Danach öffnest du Andromedock wieder und machst hier weiter.")
            : T("Android braucht eine Funktion von Windows, die noch aus ist. Windows fragt nach Administratorrechten, danach ist ein Neustart nötig.");
        GuideAndroidText.Text = ready ? T("Emulator und Android sind da.") : T("Andromedock lädt Emulator und Android 14 direkt von Google, zusammen etwa 2 bis 3 GB. Einmal unterbrochen, geht es später dort weiter.");

        bool busy = _starting is not null;
        Offer(GuidePcButton, GuideStep.Pc, true);
        Offer(GuideHypervisorButton, GuideStep.Hypervisor, !_restartNeeded);
        Offer(GuideAndroidButton, GuideStep.Android, true);
        Offer(GuideStoreButton, GuideStep.FirstGame, true);
        Offer(GuideFileButton, GuideStep.FirstGame, true);

        void Offer(Button button, GuideStep step, bool possible)
        {
            button.Visibility = state.Step == step && possible ? Visibility.Visible : Visibility.Collapsed;
            button.IsEnabled = !busy;
        }
    }

    private static void ShowStep(Border card, TextBlock mark, GuideStep step, GuideStep current)
    {
        mark.Text = step < current ? "✓" : $"{(int)step + 1}";
        mark.SetResourceReference(TextBlock.ForegroundProperty, step < current ? "Good" : step == current ? "AccentText" : "Muted");
        card.SetResourceReference(Border.BorderBrushProperty, step == current ? "Accent" : "Surface");
        card.Opacity = step > current ? 0.6 : 1;
    }

    private void OnGuideCheckClick(object sender, RoutedEventArgs e) => RefreshGuide();

    private async void OnGuideHypervisorClick(object sender, RoutedEventArgs e)
    {
        GuideHypervisorButton.IsEnabled = false;
        SetStatus(T("WHPX wird eingerichtet. Das kann ein paar Minuten dauern…"));
        var result = await WhpxSetup.EnableAsync();
        _restartNeeded = result is WhpxResult.RestartRequired || (result is WhpxResult.Ready && !WhpxSetup.IsActive);
        SetStatus(result switch
        {
            WhpxResult.Ready or WhpxResult.RestartRequired => "",
            WhpxResult.Declined => T("Ohne Administratorrechte lässt sich WHPX nicht einrichten."),
            _ => T("WHPX ließ sich nicht einrichten. Aktiviere „Windows-Hypervisor-Plattform“ unter „Windows-Features aktivieren oder deaktivieren“."),
        });
        RefreshGuide();
    }

    private void OnGuideAndroidClick(object sender, RoutedEventArgs e)
    {
        (_missing, _retry) = (FirstAndroid, null); // danach soll nichts von selbst starten
        OnSetupClick(sender, e);
    }

    private async void OnGuideStoreClick(object sender, RoutedEventArgs e) => await OpenStoreHomeAsync(AndroidProfile.All.Where(AndroidSdk.Default.IsReady).OrderBy(p => p == FirstAndroid ? 0 : 1).First());

    private void OnGuideSkipClick(object sender, RoutedEventArgs e)
    {
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { GuideDone = true });
        ShowHome();
    }
}
