using System;
using System.Collections.Generic;
using System.IO;
using ICSharpCode.AvalonEdit.Document;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonText.Core;

namespace KreatonText.Views;

public enum ViewMode { Text, Split, Rich }

/// <summary>An open file or unsaved note. The heavy editor view is created the first time the tab is shown.</summary>
public sealed class Doc
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string? Path { get; private set; }
    public string Title { get; private set; }
    public TextDocument Text { get; }
    public FileEncoding Encoding { get; private set; } = FileEncoding.Utf8;
    public Language Language { get; private set; } = Languages.Plain;
    public DateTime DiskTime { get; set; }
    public ViewMode Mode { get; set; }
    public bool ModeChosen { get; set; }
    public int Caret { get; set; }
    public double Scroll { get; set; }
    public List<int> Bookmarks { get; set; } = new();
    /// <summary>Changed in a way undo does not know about: restored backup, or a new encoding.</summary>
    bool _forced;
    bool _pinned;
    public DocView? View { get; set; }
    public long BackupStamp { get; set; } = -1;
    public long Stamp { get; private set; }
    /// <summary>The user already declined to reload this version of the file.</summary>
    public DateTime IgnoredDiskTime { get; set; }

    public event Action? Changed;

    public Doc(string title, string? path, string text)
    {
        Title = title; Path = path;
        Text = new TextDocument(text);
        Text.UndoStack.MarkAsOriginalFile();
        Text.UndoStack.PropertyChanged += (_, e) => { if (e.PropertyName == "IsOriginalFile") Changed?.Invoke(); };
        Text.TextChanged += (_, _) => Stamp++;
    }

    public bool IsDirty => _forced || !Text.UndoStack.IsOriginalFile;
    public bool IsEmptyUntitled => Path == null && Text.TextLength == 0 && !IsDirty;

    public void Raise() => Changed?.Invoke();
    public void ForceDirty() { _forced = true; Stamp++; Raise(); }
    public void MarkSaved(DateTime disk) { _forced = false; DiskTime = disk; Text.UndoStack.MarkAsOriginalFile(); Raise(); }
    public void SetEncoding(FileEncoding e) { Encoding = e; Raise(); }
    public void SetPath(string path) { Path = path; Title = System.IO.Path.GetFileName(path); if (!_pinned) SetLanguage(Languages.ForFile(path, Text.Text)); Raise(); }

    public void SetLanguage(Language l, bool pin = false)
    {
        if (pin) _pinned = true;
        if (Language == l) return;
        Language = l;
        View?.LanguageChanged();
        Raise();
    }

    /// <summary>Replaces the whole text as one undoable step, changing only the part that differs.</summary>
    public void SetText(string text)
    {
        var old = Text.Text;
        int a = 0, max = Math.Min(old.Length, text.Length);
        while (a < max && old[a] == text[a]) a++;
        int b = 0;
        while (b < max - a && old[^(b + 1)] == text[^(b + 1)]) b++;
        // Never split a CRLF pair or a surrogate pair.
        while (a > 0 && (old[a - 1] == '\r' || char.IsHighSurrogate(old[a - 1]))) a--;
        while (b > 0 && (old[^b] == '\n' || char.IsLowSurrogate(old[^b]))) b--;
        if (old.Length == text.Length && a == old.Length) return;
        Text.Replace(a, old.Length - a - b, text.Substring(a, text.Length - a - b));
    }
}
