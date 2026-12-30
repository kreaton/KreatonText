using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KreatonText.Core;

namespace KreatonText;

/// <summary>kreatontext [files...] [--line N] [--new-instance] [--data DIR] [--software-rendering]</summary>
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
    public static event Action<CommandLine>? Received;
    static Mutex? _mutex;
    // Per user and per Windows session, so that two signed-in users never reach each other's window.
    static string Name => "KreatonText-" + Environment.UserName + "-" + System.Diagnostics.Process.GetCurrentProcess().SessionId;

    /// <summary>True if this process should go on and show a window.</summary>
    public static bool Claim(CommandLine args)
    {
        _mutex = new Mutex(true, "Local\\" + Name, out bool first);
        if (first) { _ = Task.Run(Listen); return true; }
        try
        {
            using var c = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(3000);
            JsonSerializer.Serialize(c, args);
            return false;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            args.NewInstance = true; // the other instance does not answer: open a separate window instead
            return true;
        }
    }

    static async Task Listen()
    {
        while (true)
        {
            try
            {
                await using var s = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync();
                if (await JsonSerializer.DeserializeAsync<CommandLine>(s) is { } a) Received?.Invoke(a);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }
}

static class Program
{
    [STAThread]
    public static int Main(string[] argv)
    {
        var args = CommandLine.Parse(argv);
        if (!args.NewInstance && args.DataDir == null && !SingleInstance.Claim(args)) return 0;
        _data = args.DataDir;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        if (args.Software) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new App { Args = args };
        app.InitializeComponent();
        return app.Run();
    }

    static string? _data;

    static void LogCrash(Exception? e)
    {
        try { File.AppendAllText(Path.Combine(new Store(_data).Dir, "crash.log"), $"{DateTime.Now:s}\n{e}\n\n"); } catch (Exception) { }
    }
}
