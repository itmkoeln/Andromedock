using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>
/// Zeigt die belegten Tasten halb durchsichtig über dem Spiel. Klicks gehen hindurch, und auf Aufnahmen ist nichts davon zu sehen,
/// weil dafür nur das Fenster des Emulators abgegriffen wird.
/// </summary>
public sealed class KeyOverlay : Window
{
    private readonly Canvas _board = new();
    private IReadOnlyList<TouchBinding> _bindings = [];
    private PixelRect _screen;
    private string _names = "";

    public KeyOverlay()
    {
        (Title, WindowStyle, ResizeMode, AllowsTransparency, Background) = ("Andromedock", WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (ShowInTaskbar, ShowActivated, Topmost, IsHitTestVisible, Focusable) = (false, false, true, false, false);
        (Opacity, Content) = (0.5, _board);
        SetResourceReference(FontFamilyProperty, SystemFonts.MessageFontFamilyKey);
        SourceInitialized += (_, _) =>
        {
            nint handle = new WindowInteropHelper(this).Handle;
            const int exStyle = -20;
            const long transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
            SetWindowLongPtr(handle, exStyle, (nint)(GetWindowLongPtr(handle, exStyle) | transparent | toolWindow | noActivate));
        };
        _board.SizeChanged += (_, _) => Draw();
    }

    public void Use(IReadOnlyList<TouchBinding> bindings)
    {
        _bindings = bindings;
        Draw();
    }

    /// <summary>Regelmäßig aufrufen, solange das Spiel offen ist.</summary>
    /// <param name="screen">Lage des Spielbilds.</param>
    /// <param name="visible">false, wenn das Spiel nicht vorn ist oder gerade ein Menü darüber liegt.</param>
    public void Update(PixelRect screen, bool visible)
    {
        if (!visible || _bindings.Count == 0)
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        nint handle = new WindowInteropHelper(this).Handle;
        if (screen != _screen) EmulatorWindow.Move(handle, _screen = screen);
        const uint noSize = 1, noMove = 2, noActivate = 16;
        SetWindowPos(handle, -1, 0, 0, 0, 0, noSize | noMove | noActivate); // das Vollbild mit FSR holt sich regelmäßig nach vorn
        if (Names() != _names) Draw(); // Xbox und PlayStation beschriften ihre Knöpfe verschieden
    }

    private string Names() => string.Join('|', _bindings.Select(b => GameInput.NameOf(b.Input)));

    private void Draw()
    {
        _names = Names();
        _board.Children.Clear();
        foreach (var binding in _bindings) BindingArt.Add(_board, binding, GameInput.NameOf(binding.Input));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
