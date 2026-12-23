using System.Runtime.InteropServices;
using System.Text;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Findet und verändert das Fenster des Emulators. Berührt nur Fenster unserer eigenen Emulator-Prozesse.</summary>
internal static class EmulatorWindow
{
    private const int MaxToolbarWidth = 300, MinScreenSize = 200;
    private const int StyleIndex = -16;
    private const long Decorations = 0x00C00000 | 0x00040000 | 0x00020000 | 0x00010000 | 0x00080000;
    private const uint NoZOrder = 0x0004, NoActivate = 0x0010, FrameChanged = 0x0020, Async = 0x4000;
    private const int SetIconMessage = 0x0080, Restore = 9;

    /// <returns>0, solange der Emulator noch kein Bildfenster hat.</returns>
    public static nint Find(IReadOnlyCollection<int> processIds)
    {
        nint best = 0;
        long bestArea = 0;
        ForEach(processIds, (window, className) =>
        {
            if (!className.Contains("QWindowIcon", StringComparison.Ordinal) || !IsWindowVisible(window)) return;
            if (!TitleOf(window).Contains("Android Emulator", StringComparison.OrdinalIgnoreCase)) return;
            var r = BoundsOf(window);
            long area = (long)r.Width * r.Height;
            if (r.Width < MinScreenSize || r.Height < MinScreenSize || area <= bestArea) return;
            (best, bestArea) = (window, area);
        });
        return best;
    }

    /// <summary>Blendet die schmale Leiste mit Lautstärke und Zurück-Taste aus.</summary>
    public static void HideToolbar(IReadOnlyCollection<int> processIds) => ForEach(processIds, (window, className) =>
    {
        if (className.Contains("QWindowTool", StringComparison.Ordinal) && IsWindowVisible(window)
            && BoundsOf(window).Width <= MaxToolbarWidth) ShowWindow(window, 0);
    });

    public static int ProcessOf(nint window)
    {
        GetWindowThreadProcessId(window, out uint owner);
        return (int)owner;
    }

    public static bool IsAlive(nint window) => window != 0 && IsWindow(window);
    public static bool IsMinimized(nint window) => IsIconic(window);
    public static bool IsForeground(nint window) => GetForegroundWindow() == window;
    public static void Activate(nint window)
    {
        if (IsIconic(window)) ShowWindow(window, Restore);
        SetForegroundWindow(window);
    }

    public static void Minimize(nint window) => ShowWindow(window, 6);

    public static PixelRect BoundsOf(nint window) => GetWindowRect(window, out var r) ? r : default;

    /// <summary>Lage des eigentlichen Android-Bilds. Der Emulator zeichnet es in ein Unterfenster.</summary>
    public static PixelRect? ScreenOf(nint window)
    {
        PixelRect? best = null;
        ForEachChild(window, (child, className) =>
        {
            if (className.StartsWith("Qt", StringComparison.Ordinal) || !IsWindowVisible(child)) return;
            var r = BoundsOf(child);
            if (r.Width >= MinScreenSize && r.Height >= MinScreenSize && (best is null || (long)r.Width * r.Height > (long)best.Value.Width * best.Value.Height)) best = r;
        });
        return best;
    }

    public static PixelRect MonitorOf(nint window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) ? info.Monitor : default;
    }

    /// <summary>Der Emulator setzt seinen Titel gelegentlich zurück.</summary>
    /// <returns>true, wenn der Titel geändert werden musste.</returns>
    public static bool SetTitle(nint window, string title) => TitleOf(window) != title && SetWindowText(window, title);

    public static void SetIcon(nint window, nint icon)
    {
        foreach (int kind in new[] { 0, 1 }) PostMessage(window, SetIconMessage, kind, icon);
    }

    public static nint LoadIcon(string file) => LoadImage(0, file, 1, 64, 64, 0x10);
    public static void FreeIcon(nint icon) { if (icon != 0) DestroyIcon(icon); }

    public static nint RemoveFrame(nint window)
    {
        if (IsZoomed(window)) ShowWindow(window, Restore);
        nint style = GetWindowLongPtr(window, StyleIndex);
        SetWindowLongPtr(window, StyleIndex, (nint)(style & ~Decorations));
        return style;
    }

    public static void RestoreFrame(nint window, nint style) => SetWindowLongPtr(window, StyleIndex, style);

    public static void Move(nint window, PixelRect r)
        => SetWindowPos(window, 0, r.Left, r.Top, r.Width, r.Height, NoZOrder | NoActivate | FrameChanged | Async);

    public static void PlaceBehind(nint window, nint front, PixelRect r)
        => SetWindowPos(window, front, r.Left, r.Top, r.Width, r.Height, NoActivate | Async);

    /// <summary>Für den Bericht: welche Fenster der Emulator geöffnet hat und wo sie liegen.</summary>
    public static string Describe(IReadOnlyCollection<int> processIds)
    {
        var text = new StringBuilder();
        ForEach(processIds, (window, className) =>
        {
            if (!IsWindowVisible(window)) return;
            Line(window, className, "");
            ForEachChild(window, (child, childClass) => Line(child, childClass, "  "));
        });
        return text.ToString().TrimEnd();

        void Line(nint window, string className, string indent)
        {
            var r = BoundsOf(window);
            text.AppendLine(F($"{indent}{className} {r.Width}×{r.Height} bei {r.Left},{r.Top}{(IsWindowVisible(window) ? "" : T(" unsichtbar"))}"));
        }
    }

    private static void ForEach(IReadOnlyCollection<int> processIds, Action<nint, string> action)
    {
        if (processIds.Count == 0) return;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (processIds.Contains((int)owner)) action(window, ClassOf(window));
            return true;
        }, 0);
    }

    private static void ForEachChild(nint window, Action<nint, string> action) => EnumChildWindows(window, (child, _) =>
    {
        action(child, ClassOf(child));
        return true;
    }, 0);

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    private static string TitleOf(nint window)
    {
        var title = new StringBuilder(256);
        GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Monitor, Work;
        public uint Flags;
    }

    private delegate bool EnumWindowsCallback(nint window, nint parameter);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, EnumWindowsCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
    [DllImport("user32.dll", EntryPoint = "SetWindowTextW", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(nint window, string text);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out PixelRect rectangle);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, int fallback);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint instance, string name, int type, int width, int height, int flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
