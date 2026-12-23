using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Andromedock.Core;
using Microsoft.Win32;

namespace Andromedock.App;

/// <summary>Wechselt zwischen hellem und dunklem Modus und folgt auf Wunsch der Windows-Einstellung.</summary>
internal static class ThemeManager
{
    private const int UseImmersiveDarkMode = 20; // DWMWA_USE_IMMERSIVE_DARK_MODE
    private static Application? _app;
    private static bool? _isDark;

    public static ThemeChoice Choice { get; private set; }

    public static void Start(Application app)
    {
        _app = app;
        Choice = AppSettings.Load(AppSettings.DefaultPath).Theme;
        Apply();
        SystemEvents.UserPreferenceChanged += OnWindowsChanged;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnWindowsChanged;
    }

    public static void Choose(ThemeChoice choice)
    {
        if (choice == Choice) return;
        Choice = choice;
        AppSettings.TryUpdate(AppSettings.DefaultPath, s => s with { Theme = choice });
        Apply();
    }

    /// <summary>Färbt die Titelleiste passend. Ältere Windows-Versionen ignorieren den Aufruf.</summary>
    public static void ApplyTitleBar(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        int dark = _isDark == true ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private static void OnWindowsChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) _app?.Dispatcher.InvokeAsync(Apply);
    }

    private static void Apply()
    {
        bool dark = Choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => IsWindowsDark(),
        };
        if (_app is null || dark == _isDark) return;
        _isDark = dark;

        string name = dark ? "Dark" : "Light";
        _app.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{name}.xaml", UriKind.Absolute),
        };
        foreach (Window window in _app.Windows) ApplyTitleBar(window);
    }

    private static bool IsWindowsDark() => Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
