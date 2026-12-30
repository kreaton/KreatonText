using System;
using System.Collections.Generic;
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

/// <summary>Everything KreatonText keeps on disk. Portable if a file named "portable" sits next to the exe.</summary>
public sealed class Store
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string Dir { get; }
    string BackupDir => Path.Combine(Dir, "backup");

    public Store(string? dir = null)
    {
        var exe = AppContext.BaseDirectory;
        Dir = dir ?? (File.Exists(Path.Combine(exe, "portable")) ? Path.Combine(exe, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KreatonText"));
        Directory.CreateDirectory(BackupDir);
    }

    T Read<T>(string file) where T : new()
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Dir, file))) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Write(string file, string text)
    {
        // Write next to the target, then swap, so a crash never leaves half a file.
        var path = Path.Combine(Dir, file);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }

    public Settings LoadSettings() => Read<Settings>("settings.json");
    public void Save(Settings s) => Write("settings.json", JsonSerializer.Serialize(s, Json));
    public Session LoadSession() => Read<Session>("session.json");
    public void Save(Session s) => Write("session.json", JsonSerializer.Serialize(s, Json));

    public void SaveBackup(string id, string text) => Write(Path.Combine("backup", id + ".txt"), text);
    public string? LoadBackup(string id)
    {
        try { return File.ReadAllText(Path.Combine(BackupDir, id + ".txt")); } catch (IOException) { return null; }
    }
    public void DeleteBackup(string id) { try { File.Delete(Path.Combine(BackupDir, id + ".txt")); } catch (IOException) { } }

    public void PruneBackups(ISet<string> keep)
    {
        foreach (var f in Directory.GetFiles(BackupDir, "*.txt"))
            if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch (IOException) { }
    }
}
