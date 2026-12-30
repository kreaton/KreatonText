using System;
using System.Windows;
using Microsoft.Win32;
using KreatonText.Core;
using KreatonText.Views;

namespace KreatonText;

public partial class App : Application
{
    static string _theme = "Dark";
    public static bool IsLight { get; private set; }
    public static event Action? ThemeChanged;

    public CommandLine Args { get; init; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var store = new Store(Args.DataDir);
        var w = new MainWindow(store, store.LoadSettings(), Args.KeepSession);
        MainWindow = w;
        w.Show();
        w.OpenFromArgs(Args);
        SingleInstance.Received += a => Dispatcher.BeginInvoke(() => { w.OpenFromArgs(a); w.BringToFront(); });
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (_theme == "System") SetTheme("System"); });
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
