using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KreatonText.Views;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KreatonText.Tests;

/// <summary>Runs tests on one WPF thread and sends real keyboard and mouse input to the window under test.</summary>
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
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Wait();
        return d!;
    });

    public static Task Run(Func<Task> test) => Ui.Value.InvokeAsync(test).Task.Unwrap();

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, int data, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    public static async Task Wait(int ms = 400) => await Task.Delay(ms);

    static bool Extended(Key k) => k is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.Delete or Key.Insert or Key.PageUp or Key.PageDown;
    static void Send(Key k, bool up) => keybd_event((byte)KeyInterop.VirtualKeyFromKey(k), 0, (up ? 2u : 0) | (Extended(k) ? 1u : 0), UIntPtr.Zero);

    public static async Task Press(Key k, ModifierKeys m = ModifierKeys.None, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            if (m.HasFlag(ModifierKeys.Control)) Send(Key.LeftCtrl, false);
            if (m.HasFlag(ModifierKeys.Alt)) Send(Key.LeftAlt, false);
            if (m.HasFlag(ModifierKeys.Shift)) Send(Key.LeftShift, false);
            Send(k, false); Send(k, true);
            if (m.HasFlag(ModifierKeys.Shift)) Send(Key.LeftShift, true);
            if (m.HasFlag(ModifierKeys.Alt)) Send(Key.LeftAlt, true);
            if (m.HasFlag(ModifierKeys.Control)) Send(Key.LeftCtrl, true);
            await Wait(60);
        }
        await Wait(60);
    }

    /// <summary>Text input as the focused element receives it after the keyboard layout has done its work.</summary>
    public static async Task Type(string s)
    {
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
