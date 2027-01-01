using System.IO;
using System.Text.Json;

namespace KreatonText.Core;

public sealed class Settings
{
    public string Theme { get; set; } = "Dark"; // Dark, Light, System
    public string FontFamily { get; set; } = "JetBrains Mono";
    public double FontSize { get; set; } = 14;
    public int TabSize { get; set; } = 4;
    public bool InsertSpaces { get; set; } = true;
    public bool WordWrap { get; set; }
    public bool ShowWhitespace { get; set; }
    public bool ShowIndentGuides { get; set; } = true;
    public bool HighlightOccurrences { get; set; } = true;
    public bool JsonStructure { get; set; } = true;
    public bool XmlStructure { get; set; } = true;
    public bool CsvGrid { get; set; } = true;
    public bool CsvHeader { get; set; } = true;
    public bool RestoreSession { get; set; } = true;
    public string NewFileEol { get; set; } = "CRLF";
    public bool ShowExplorer { get; set; } = true;
    public string? Folder { get; set; }
    public List<string> Recent { get; set; } = new();
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 820;
    public bool Maximized { get; set; }
    public double SidebarWidth { get; set; } = 260;

    public void AddRecent(string path)
    {
        Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 30) Recent.RemoveRange(30, Recent.Count - 30);
    }
}

public sealed class SessionTab
{
    public string Id { get; set; } = "";
    public string? Path { get; set; }
    public string Title { get; set; } = "";
    public string Encoding { get; set; } = "UTF-8";
    public string Language { get; set; } = "";
    public string? View { get; set; }
    public int Caret { get; set; }
    public double Scroll { get; set; }
    public bool Dirty { get; set; }
    public DateTime DiskTime { get; set; }
    public List<int> Bookmarks { get; set; } = new();
}

public sealed class Session
{
    public List<SessionTab> Tabs { get; set; } = new();
    public string? Active { get; set; }
}

/// <summary>Everything Kreaton Text keeps on disk: in %APPDATA%, or beside the app when it is portable.</summary>
public sealed class Store
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Dir { get; }
    string BackupDir => Path.Combine(Dir, "backup");

    public Store(string? dir = null)
    {
        Dir = dir ?? PortableDir(AppContext.BaseDirectory) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KreatonText");
        Directory.CreateDirectory(BackupDir);
    }

    /// <summary>
    /// The data folder of a portable copy, or null for an installed one. The portable zip has a ".portable" file; one named
    /// "portable" next to the exe works too. Velopack replaces the folder "current" with every update, so data goes beside it.
    /// </summary>
    public static string? PortableDir(string exeDir)
    {
        var root = Path.TrimEndingDirectorySeparator(exeDir);
        if (Path.GetFileName(root) == "current" && Path.GetDirectoryName(root) is { } up && File.Exists(Path.Combine(up, "Update.exe"))) root = up;
        return File.Exists(Path.Combine(root, ".portable")) || File.Exists(Path.Combine(root, "portable")) ? Path.Combine(root, "data") : null;
    }

    T? Read<T>(string file) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Dir, file))); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    void Write(string file, string text)
    {
        // Write next to the target, then swap, so a crash never leaves half a file.
        var path = Path.Combine(Dir, file);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }

    public Settings LoadSettings() => Read<Settings>("settings.json") ?? new();
    public void Save(Settings s) => Write("settings.json", JsonSerializer.Serialize(s, Json));
    /// <summary>Null when there is no session file or it can't be read. The backups may still hold unsaved text then.</summary>
    public Session? LoadSession() => Read<Session>("session.json");
    public void Save(Session s) => Write("session.json", JsonSerializer.Serialize(s, Json));

    public void SaveBackup(string id, string text) => Write(Path.Combine("backup", id + ".txt"), text);
    public string? LoadBackup(string id)
    {
        try { return File.ReadAllText(Path.Combine(BackupDir, id + ".txt")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public void DeleteBackup(string id) { try { File.Delete(Path.Combine(BackupDir, id + ".txt")); } catch (IOException) { } }

    public List<string> BackupIds() => Directory.GetFiles(BackupDir, "*.txt").OrderBy(File.GetLastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f)!).ToList();

    /// <summary>Deletes backups that belong to no tab. Only safe after the session was read.</summary>
    public void PruneBackups(ISet<string> keep)
    {
        foreach (var f in Directory.GetFiles(BackupDir, "*.txt"))
            if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch (IOException) { }
    }
}
