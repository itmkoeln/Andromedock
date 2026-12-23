using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using Andromedock.Core.Play;
using Microsoft.Win32;

namespace Andromedock.App;

internal sealed record SharedRow(SharedControls Shared)
{
    public string Text => F($"von {Shared.Author ?? "?"}, {Shared.Bindings.Count} Einträge");
}

/// <summary>Eigene Belegung weitergeben und fremde übernehmen.</summary>
public partial class SharingWindow : Window
{
    private readonly Func<SharedControls, bool> _takeOver;
    private readonly Action<string> _open;
    private SharedControls _own;

    /// <param name="own">Was gerade für dieses Spiel gilt.</param>
    /// <param name="load">Holt die öffentliche Liste.</param>
    /// <param name="takeOver">Fragt nach und speichert, false bei Ablehnung.</param>
    public SharingWindow(SharedControls own, Func<Task<IReadOnlyList<SharedControls>>> load, Func<SharedControls, bool> takeOver, Action<string>? open = null)
    {
        InitializeComponent();
        (_own, _takeOver, _open) = (own, takeOver, open ?? ReportWindow.OpenLink);
        Heading.Text = F($"Belegungen für {own.Game}");
        ShowOwn();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += async (_, _) => await ShowListAsync(load);
    }

    private void ShowOwn()
    {
        OwnText.Text = _own.Bindings.Count == 0
            ? T("Du hast für dieses Spiel noch nichts belegt. Das geht im laufenden Spiel über die Bedienleiste.")
            : F($"Deine Belegung hat {_own.Bindings.Count} Einträge.");
        SaveButton.IsEnabled = SubmitButton.IsEnabled = _own.Bindings.Count > 0;
    }

    private async Task ShowListAsync(Func<Task<IReadOnlyList<SharedControls>>> load)
    {
        ListText.Text = T("Die Liste wird geladen…");
        try
        {
            var rows = (await load()).Where(s => s.Package == _own.Package).Select(s => new SharedRow(s)).ToList();
            Entries.ItemsSource = rows;
            ListText.Text = rows.Count == 0 ? T("Für dieses Spiel gibt es noch keine. Reiche gern die erste ein.") : "";
            ListText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            ListText.Text = T("Die Liste ist gerade nicht erreichbar.");
        }
    }

    private void Take(SharedControls shared)
    {
        if (!_takeOver(shared)) return;
        if (shared.Package != _own.Package) return; // galt einem anderen Spiel
        _own = _own with { Bindings = shared.Bindings };
        ShowOwn();
    }

    private void OnTakeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SharedRow row }) Take(row.Shared);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = _own.FileName, DefaultExt = SharedControls.Extension, Filter = Filter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, _own.Write());
            OwnText.Text = T("Gespeichert. Wer die Datei bekommt, öffnet sie per Doppelklick.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { OwnText.Text = error.Message; }
    }

    private void OnLoadClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Filter };
        if (dialog.ShowDialog(this) != true) return;
        try { Take(SharedControls.ReadFile(dialog.FileName)); }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException) { OwnText.Text = error.Message; }
    }

    private void OnSubmitClick(object sender, RoutedEventArgs e)
    {
        if (_own.SubmissionLink() is { } link) { _open(link); return; }
        try
        {
            Clipboard.SetText(_own.Submission());
            OwnText.Text = T("Deine Belegung liegt in der Zwischenablage. Füge sie bei GitHub mit Strg+V ein.");
            _open(_own.EmptySubmissionLink());
        }
        catch (ExternalException) { OwnText.Text = T("Zwischenablage belegt, nochmal klicken"); }
    }

    private static string Filter => $"{T("Belegung für Andromedock")}|*{SharedControls.Extension}";
}
