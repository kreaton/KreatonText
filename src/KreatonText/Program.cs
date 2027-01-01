using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using KreatonText.Core;
using Velopack;

namespace KreatonText;

/// <summary>kreatontext [files or folder] [--line N] [--new-instance] [--data DIR] [--software-rendering]</summary>
public sealed class CommandLine
{
    public List<string> Files { get; set; } = new();
    public int Line { get; set; }
    public bool NewInstance { get; set; }
    /// <summary>For machines where the window stays black: old graphics drivers, some remote desktops and virtual machines.</summary>
    public bool Software { get; set; }
    public string? DataDir { get; set; }
    /// <summary>A separate instance must not overwrite the main one's session.</summary>
    public bool KeepSession => !NewInstance;

    public static CommandLine Parse(string[] a)
    {
        var c = new CommandLine();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] is "--line" or "-l" && i + 1 < a.Length && int.TryParse(a[i + 1], out int n)) { c.Line = n; i++; }
            else if (a[i] is "--new-instance") c.NewInstance = true;
            else if (a[i] is "--software-rendering") c.Software = true;
            else if (a[i] is "--data" && i + 1 < a.Length) c.DataDir = Path.GetFullPath(a[++i]);
            else try { c.Files.Add(Path.GetFullPath(a[i])); } catch (ArgumentException) { }
        }
        return c;
    }
}

/// <summary>Opening a second file reuses the window that is already running.</summary>
public static class SingleInstance
{
    static readonly Lock Gate = new();
    static readonly Queue<CommandLine> Waiting = new();
    static Action<CommandLine>? _handler;
    static Mutex? _mutex;
    // Per user and per Windows session, so that two signed-in users never reach each other's window.
    static string Name => "KreatonText-" + Environment.UserName + "-" + System.Diagnostics.Process.GetCurrentProcess().SessionId;

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>True if this process should go on and show a window.</summary>
    public static bool Claim(CommandLine args)
    {
        _mutex = new Mutex(true, "Local\\" + Name, out bool first);
        if (first) { _ = Task.Run(Listen); return true; }
        try
        {
            using var c = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(3000);
            const int anyProcess = -1;
            AllowSetForegroundWindow(anyProcess); // without this the running window only flashes in the taskbar
            JsonSerializer.Serialize(c, args);
            return false;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            args.NewInstance = true; // the other instance does not answer: open a separate window instead
            return true;
        }
    }

    /// <summary>
    /// Sets who opens the files other processes send, and hands over those that came before the window was ready.
    /// Explorer starts one process per file when several are selected, so that is common. Called on a background thread.
    /// </summary>
    public static void Handle(Action<CommandLine> handler)
    {
        lock (Gate)
        {
            _handler = handler;
            while (Waiting.TryDequeue(out var a)) handler(a);
        }
    }

    internal static void Deliver(CommandLine a)
    {
        lock (Gate) if (_handler != null) _handler(a); else Waiting.Enqueue(a);
    }

    static async Task Listen()
    {
        while (true)
        {
            try
            {
                await using var s = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync();
                if (await JsonSerializer.DeserializeAsync<CommandLine>(s) is { } a) Deliver(a);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }
}

/// <summary>The entry point: update hooks first, then the app, then a waiting update.</summary>
static class Program
{
    [STAThread]
    public static int Main(string[] argv)
    {
        // Must be the first thing to run: handles Velopack's install/update/uninstall hooks
        // and may exit the process. Don't swallow exceptions here.
        // It installs an update that was downloaded earlier, but not while another copy is open: that would close it.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(!Updater.IsAnotherCopyRunning())
            .OnAfterUpdateFastCallback(_ => ShellMenu.Relabel())
            .OnBeforeUninstallFastCallback(_ => { ShellMenu.RemoveOwn(); EditVerb.Default.RemoveOwn(); })
            .Run();

        var args = CommandLine.Parse(argv);
        if (!args.NewInstance && args.DataDir == null && !SingleInstance.Claim(args)) return 0;
        _data = args.DataDir;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);

        // Check GitHub for a newer version in the background; it installs after the app closes.
        Updater.Start(BuildInfo.RepoUrl);

        if (args.Software) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new App { Args = args };
        app.InitializeComponent();
        int code = app.Run();

        Updater.InstallOnExit();
        return code;
    }

    static string? _data;

    internal static void LogCrash(Exception? e)
    {
        try { File.AppendAllText(Path.Combine(new Store(_data).Dir, "crash.log"), $"{DateTime.Now:s} {BuildInfo.Display}\n{e}\n\n"); } catch (Exception) { }
    }
}
