using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KreatonText.Views;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KreatonText.Tests;

/// <summary>
/// A test that moves the real mouse. It runs on the build server only, or where KREATONTEXT_MOUSE_TESTS is set,
/// so that a test run never takes the mouse from someone using the PC.
/// </summary>
public sealed class MouseFactAttribute : FactAttribute
{
    public MouseFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CI") == null && Environment.GetEnvironmentVariable("KREATONTEXT_MOUSE_TESTS") == null)
            Skip = "Moves the real mouse. Set KREATONTEXT_MOUSE_TESTS=1 to run it.";
    }
}

/// <summary>Runs tests on one WPF thread, and gives keys to the window under test without going through Windows.</summary>
public static class Wpf
{
    static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new ManualResetEventSlim();
        Dispatcher? d = null;
        var t = new Thread(() =>
        {
            d = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
            var app = new TestApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // What App.xaml does; it can only be loaded by the App class itself
            foreach (var name in new[] { "Dark", "Controls" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/KreatonText;component/Themes/{name}.xaml") });
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Wait();
        return d!;
    });

    /// <summary>The app without its normal start, which would open the user's own session.</summary>
    sealed class TestApp : App { protected override void OnStartup(StartupEventArgs e) { } }

    /// <summary>Runs a test. One that hangs, usually on a dialog nobody answers, fails after 30 seconds and says which dialog it was.</summary>
    public static async Task Run(Func<Task> test)
    {
        var ui = Ui.Value;
        var running = ui.InvokeAsync(test).Task.Unwrap();
        if (await Task.WhenAny(running, Task.Delay(30_000)) != running)
        {
            var open = await ui.InvokeAsync(() =>
            {
                var dialogs = Application.Current.Windows.Cast<Window>().Where(w => w is not MainWindow && w.IsVisible).ToList();
                var text = string.Join(" | ", dialogs.Select(d => d.Title + ": " + string.Join(" ", Texts(d))));
                dialogs.ForEach(d => d.Close());
                return text;
            });
            throw new TimeoutException("The test hangs. Open dialogs: " + open);
        }
        await running;
    }

    static IEnumerable<string> Texts(DependencyObject o) =>
        LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => c is System.Windows.Controls.TextBlock t ? [t.Text] : Texts(c));

    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    public static async Task Wait(int ms = 400) => await Task.Delay(ms);

    /// <summary>Waits until something is true, for up to 20 seconds.</summary>
    public static async Task Until(Func<bool> done, string what)
    {
        for (var end = DateTime.UtcNow.AddSeconds(20); !done(); await Task.Delay(15))
            if (DateTime.UtcNow > end) throw new TimeoutException("Waited too long for " + what);
    }

    /// <summary>A window that is opened without activating it gets the focus only when asked.</summary>
    static Task Focus() => Until(() =>
    {
        if (Keyboard.FocusedElement is DependencyObject o && PresentationSource.FromDependencyObject(o) != null) return true;
        Application.Current.Windows.OfType<MainWindow>().LastOrDefault(w => w.IsVisible)?.ActiveDoc?.View?.FocusMain();
        return false;
    }, "the window to take the focus");

    static void Send(Key k, RoutedEvent preview)
    {
        var source = PresentationSource.FromDependencyObject((DependencyObject)Keyboard.FocusedElement);
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, k) { RoutedEvent = preview });
    }

    public static async Task Press(Key k, ModifierKeys m = ModifierKeys.None, int times = 1)
    {
        await Focus();
        for (int i = 0; i < times; i++)
        {
            // What Windows says is held down, for this thread only. That is where WPF reads Ctrl, Alt and Shift from.
            var held = new byte[256];
            void Hold(ModifierKeys mod, int either, int left) { if (m.HasFlag(mod)) held[either] = held[left] = 0x80; }
            Hold(ModifierKeys.Shift, 0x10, 0xA0); Hold(ModifierKeys.Control, 0x11, 0xA2); Hold(ModifierKeys.Alt, 0x12, 0xA4);
            SetKeyboardState(held);
            try { Send(k, Keyboard.PreviewKeyDownEvent); Send(k, Keyboard.PreviewKeyUpEvent); }
            finally { SetKeyboardState(new byte[256]); }
            await Wait(30);
        }
        await Wait(30);
    }

    /// <summary>Text input as the focused element receives it after the keyboard layout has done its work.</summary>
    public static async Task Type(string s)
    {
        await Focus();
        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, Keyboard.FocusedElement, s));
        await Wait(60);
    }

    public static async Task Drag(UIElement on, Point from, Point to)
    {
        Point a = on.PointToScreen(from), b = on.PointToScreen(to);
        SetCursorPos((int)a.X, (int)a.Y); await Wait(60);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Wait(60);
        for (int i = 1; i <= 4; i++) { SetCursorPos((int)(a.X + (b.X - a.X) * i / 4), (int)(a.Y + (b.Y - a.Y) * i / 4)); await Wait(40); }
        mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Wait(120);
    }
}
