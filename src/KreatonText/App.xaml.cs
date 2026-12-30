using System.Windows;
using System.Windows.Threading;
using KreatonText.Core;
using KreatonText.Views;
using Microsoft.Win32;

namespace KreatonText;

public partial class App : Application
{
    static string _theme = "Dark";
    bool _showingError;
    public static bool IsLight { get; private set; }
    public static event Action? ThemeChanged;

    public CommandLine Args { get; init; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnError;
        var store = new Store(Args.DataDir);
        var w = new MainWindow(store, store.LoadSettings(), Args.KeepSession);
        MainWindow = w;
        w.Show();
        w.OpenFromArgs(Args);
        SingleInstance.Handle(a => Dispatcher.BeginInvoke(() => { w.OpenFromArgs(a); w.BringToFront(); }));
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (_theme == "System") SetTheme("System"); });
    }

    /// <summary>An error in one command must not close the editor and everything open in it.</summary>
    void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (MainWindow is not MainWindow { IsLoaded: true } w) return; // the window never opened: let the app end
        e.Handled = true;
        Program.LogCrash(e.Exception);
        if (_showingError) return;
        _showingError = true;
        try { w.ReportError(e.Exception); } finally { _showingError = false; }
    }

    public static void SetTheme(string name)
    {
        _theme = name;
        bool light = name == "Light" || name == "System" && SystemIsLight();
        var d = Current.Resources.MergedDictionaries;
        if (light == IsLight && d.Count > 0) return;
        IsLight = light;
        d[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/KreatonText;component/Themes/{(light ? "Light" : "Dark")}.xaml") };
        ThemeChanged?.Invoke();
    }

    static bool SystemIsLight() => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;
}
