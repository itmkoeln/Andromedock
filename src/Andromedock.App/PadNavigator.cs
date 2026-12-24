using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Andromedock.Core.Play;

namespace Andromedock.App;

/// <summary>Bedient ein Fenster mit dem Gamepad, solange es offen ist.</summary>
internal sealed class PadNavigator
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Dispatcher _ui;
    private readonly Func<bool> _isActive;
    private readonly Action<PadButton> _step;

    /// <param name="isActive">Wird im Thread der Oberfläche gefragt.</param>
    public PadNavigator(Window window, Func<bool> isActive, Action<PadButton> step)
    {
        (_ui, _isActive, _step) = (window.Dispatcher, isActive, step);
        window.Closed += (_, _) => _stop.Cancel();
        new Thread(Run) { IsBackground = true, Name = "Gamepad im Menü" }.Start();
    }

    /// <summary>Fenster aus gewöhnlichen Knöpfen: Richtungen wechseln den Knopf, A drückt ihn, B schließt.</summary>
    public static void Attach(Window window) => _ = new PadNavigator(window, () => window.IsActive, button =>
    {
        var direction = button switch
        {
            PadButton.Up or PadButton.Left => FocusNavigationDirection.Previous,
            PadButton.Down or PadButton.Right => FocusNavigationDirection.Next,
            _ => (FocusNavigationDirection?)null,
        };
        if (direction is { } where)
        {
            if (Keyboard.FocusedElement is UIElement focused && window.IsAncestorOf(focused)) focused.MoveFocus(new TraversalRequest(where));
            else window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
        else if (button == PadButton.B) window.Close();
        else if (button == PadButton.A && Keyboard.FocusedElement is Button { IsEnabled: true } target)
            ((IInvokeProvider)new ButtonAutomationPeer(target).GetPattern(PatternInterface.Invoke)).Invoke();
    });

    private void Run()
    {
        var steps = new PadSteps();
        using var pads = new ConnectedPad();
        while (!_stop.IsCancellationRequested)
        {
            if (!pads.TryRead(out var state))
            {
                if (!pads.TryFind(out _) && _stop.Token.WaitHandle.WaitOne(1500)) return;
                continue;
            }
            var pressed = steps.Read(state, Environment.TickCount64);
            foreach (var button in Enum.GetValues<PadButton>())
                if (button != PadButton.None && (pressed & button) != 0) Tell(button);
            _stop.Token.WaitHandle.WaitOne(15);
        }
    }

    private void Tell(PadButton button)
    {
        try { _ui.Invoke(() => { if (!_stop.IsCancellationRequested && _isActive()) _ = _ui.InvokeAsync(() => _step(button)); }, DispatcherPriority.Input, _stop.Token); }
        catch (OperationCanceledException) { } // das Fenster schließt gerade
    }
}
