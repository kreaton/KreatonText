using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using KreatonText.Core;

namespace KreatonText.Views;

public sealed partial class MainWindow
{
    readonly Stack<string> _closed = new();
    bool _exiting, _checking;

    public IReadOnlyList<Doc> Docs => _docs;
    public Doc? ActiveDoc => _active;

    // ---- Tabs ----
    Doc Add(Doc d, bool activate = true)
    {
        Watch(d);
        int at = _active == null ? _docs.Count : _docs.IndexOf(_active) + 1;
        _docs.Insert(at, d);
        if (activate) Activate(d); else _tabs.Update(_docs, _active);
        return d;
    }

    void Watch(Doc d) => d.Changed += () => { _tabs.Update(_docs, _active); if (d == _active) { UpdateTitle(); UpdateStatus(); } };

    void Activate(Doc d, bool focus = true)
    {
        if (_active?.View is { } old) { _active.Caret = old.Editor.CaretOffset; _active.Scroll = old.Editor.VerticalOffset; }
        _active = d;
        if (d.View == null)
        {
            var v = d.View = new DocView(d, _s) { ColumnMode = _columnMode };
            v.StatusChanged += () => { if (d == _active) UpdateStatus(); };
            v.Analyzed += () => { if (d == _active) UpdateStructure(); };
            v.ZoomRequested += n => Zoom(n);
        }
        // Views stay attached and hidden, so scroll position and selection survive tab switches.
        if (!_host.Children.Contains(d.View)) _host.Children.Add(d.View);
        foreach (UIElement c in _host.Children) c.Show(c == d.View);
        _tabs.Update(_docs, d);
        UpdateTitle(); UpdateStatus(); UpdateStructure();
        if (focus) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (_active == d && !_palette.Shown()) d.View?.FocusMain(); });
        CheckDisk();
    }

    Doc NewDoc()
    {
        int n = 1;
        while (_docs.Any(d => d.Title == $"New {n}")) n++;
        return Add(new Doc($"New {n}", null, ""));
    }

    // ---- Open ----
    public void OpenFromArgs(CommandLine a)
    {
        foreach (var f in a.Files) OpenPath(f, a.Line);
        if (_docs.Count == 0) NewDoc();
    }

    public void BringToFront() { if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal; Activate(); }

    public void OpenPath(string path, int line = 0) { if (Directory.Exists(path)) OpenFolder(path); else OpenFile(path, line); }

    void OpenFolder(string path) { _s.Folder = Path.GetFullPath(path); _folderFiles = null; ShowPanel(""); ShowPanel("files"); }

    /// <returns>The tab, or null when the file could not be opened yet or at all.</returns>
    public Doc? OpenFile(string path, int line = 0, bool focus = true, bool force = false)
    {
        path = Path.GetFullPath(path);
        var d = _docs.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        if (d == null)
        {
            byte[] bytes;
            DateTime time; // read before the content, so that a change in between is noticed
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { Error("File not found", $"{path} does not exist."); return null; }
                if (info.Length > 1_000_000_000) { Error("File too large", $"{info.Name} is {info.Length / 1e9:0.0} GB. Kreaton Text opens files up to 1 GB."); return null; }
                if (!force && info.Length > 150_000_000) { AskOpen($"{info.Name} is {info.Length / 1e6:N0} MB. Opening it needs about {info.Length * 6 / 1e9:0.0} GB of memory and can be slow."); return null; }
                time = info.LastWriteTimeUtc;
                bytes = TextFile.ReadShared(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error("Can't open file", e.Message); return null; }
            if (!force && TextFile.LooksBinary(bytes)) { AskOpen($"{Path.GetFileName(path)} looks like a binary file. Saving it from a text editor can damage it."); return null; }
            var (text, enc) = TextFile.Decode(bytes);
            var spare = _docs.Count == 1 && _docs[0].IsEmptyUntitled ? _docs[0] : null;
            d = new Doc(Path.GetFileName(path), path, text);
            d.SetEncoding(enc); d.SetPath(path); d.DiskTime = time;
            _s.AddRecent(path);
            Add(d);
            if (spare != null) Remove(spare);
        }
        else Activate(d, focus);
        if (line > 0) GoToLine(line, 1);
        return d;

        async void AskOpen(string msg) { if (await Dialogs.Ask(this, "Open file", msg, "Open anyway", "Cancel") == 0) OpenFile(path, line, focus, true); }
    }

    async void Error(string title, string text) { if (!IsLoaded) { ContentRendered += (_, _) => Error(title, text); return; } await Dialogs.Ask(this, title, text, "OK"); }

    void OpenDialog()
    {
        var f = new OpenFileDialog { Title = "Open", Multiselect = true, Filter = "All files|*.*", InitialDirectory = StartFolder() };
        if (f.ShowDialog(this) == true) foreach (var p in f.FileNames) OpenFile(p);
    }

    void OpenFolderDialog()
    {
        var f = new OpenFolderDialog { Title = "Open folder", InitialDirectory = StartFolder() };
        if (f.ShowDialog(this) == true) OpenFolder(f.FolderName);
    }

    string StartFolder()
    {
        var dir = _active?.Path != null ? Path.GetDirectoryName(_active.Path) : _s.Folder;
        return dir != null && Directory.Exists(dir) ? dir : "";
    }

    void GoToHit(Hit h, bool focus)
    {
        var d = h.Doc != null && _docs.Contains(h.Doc) ? h.Doc : OpenFile(h.Path, focus: focus);
        if (d == null) return;
        if (_active != d) Activate(d, focus);
        if (d.Mode == ViewMode.Rich) d.View!.SetMode(ViewMode.Split);
        d.View!.SelectRange(h.Offset, h.Length, focus);
    }

    void GoToLine(int line, int col)
    {
        if (_active?.View is not { } v) return;
        if (_active.Mode == ViewMode.Rich) v.SetMode(ViewMode.Split);
        var l = _active.Text.GetLineByNumber(Math.Clamp(line, 1, _active.Text.LineCount));
        v.GoTo(Math.Min(l.Offset + Math.Max(1, col) - 1, l.EndOffset));
    }

    // ---- Save ----
    public async Task<bool> Save(Doc d)
    {
        if (d.Path == null) return await SaveAs(d);
        try
        {
            if (File.Exists(d.Path) && d.DiskTime != default && File.GetLastWriteTimeUtc(d.Path) != d.DiskTime
                && await Dialogs.Ask(this, "File changed on disk", $"{d.Title} was changed by another program after you opened it. Saving replaces that version.", "Replace", "Cancel") != 0) return false;
        }
        catch (IOException) { }
        return await Write(d, d.Path);
    }

    async Task<bool> SaveAs(Doc d)
    {
        var name = d.Path != null ? d.Title : d.Title + (d.Language.Extensions.FirstOrDefault() ?? ".txt");
        var types = Languages.All.Where(l => l == d.Language).Concat(Languages.All.Where(l => l != d.Language)).Select(l => (l.Name, Ext: string.Join(";", l.Extensions.Select(e => "*" + e))));
        var f = new SaveFileDialog { Title = "Save as", FileName = name, InitialDirectory = StartFolder(), Filter = "All files|*.*|" + string.Join('|', types.Select(t => $"{t.Name}|{t.Ext}")) };
        if (f.ShowDialog(this) != true) return false;
        var p = f.FileName;
        var other = _docs.FirstOrDefault(x => x != d && string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase));
        if (other != null) { Error("File is already open", $"{other.Title} is open in another tab. Close that tab first, or choose another name."); return false; }
        if (!await Write(d, p)) return false;
        d.SetPath(p);
        _s.AddRecent(p);
        LoadExplorer();
        return true;
    }

    async Task<bool> Write(Doc d, string path)
    {
        byte[] bytes;
        long stamp = d.Stamp;
        try { bytes = TextFile.Encode(d.Text.Text, d.Encoding); }
        catch (EncoderFallbackException e)
        {
            var ch = e.CharUnknownHigh != 0 ? $"{e.CharUnknownHigh}{e.CharUnknownLow}" : e.CharUnknown.ToString();
            if (await Dialogs.Ask(this, "Encoding", $"“{ch}” and maybe other characters don't exist in {d.Encoding.Name} and would be lost.", "Save as UTF-8", "Cancel") != 0) return false;
            d.SetEncoding(FileEncoding.Utf8);
            stamp = d.Stamp;
            bytes = Encoding.UTF8.GetBytes(d.Text.Text);
        }
        _checking = true; // our own half-written file is not a change by another program
        try { await File.WriteAllBytesAsync(path, bytes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            bool ro = File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
            Error("Can't save file", ro ? $"{Path.GetFileName(path)} is read-only. Use Save as to save a copy." : e.Message + "\n\nYour text is still here. Use Save as to save it somewhere else.");
            return false;
        }
        finally { _checking = false; }
        d.MarkSaved(File.GetLastWriteTimeUtc(path));
        _store.DeleteBackup(d.Id);
        if (d.Stamp != stamp) d.ForceDirty(); // typed while the file was being written
        return true;
    }

    // ---- Close ----
    async Task<bool> Close(Doc d)
    {
        if (d.IsDirty && !(d.Path == null && d.Text.TextLength == 0))
        {
            Activate(d);
            int r = await Dialogs.Ask(this, "Unsaved changes", $"Save changes to {d.Title}?", "Save", "Don't save", "Cancel");
            if (r is -1 or 2 || r == 0 && !await Save(d)) return false;
        }
        Remove(d);
        if (_docs.Count == 0 && !_exiting) NewDoc();
        return true;
    }

    void Remove(Doc d)
    {
        int i = _docs.IndexOf(d);
        if (i < 0) return;
        _docs.RemoveAt(i);
        if (d.Path != null) _closed.Push(d.Path);
        if (d.View != null) { _host.Children.Remove(d.View); d.View.Release(); }
        d.View = null;
        _store.DeleteBackup(d.Id);
        if (_active == d) { _active = null; if (_docs.Count > 0) Activate(_docs[Math.Min(i, _docs.Count - 1)]); }
        _tabs.Update(_docs, _active);
        UpdateTitle(); UpdateStatus(); UpdateStructure();
    }

    async Task CloseMany(IEnumerable<Doc> list) { foreach (var d in list.ToList()) if (!await Close(d)) return; }

    void ReopenClosed() { while (_closed.TryPop(out var p)) if (File.Exists(p)) { OpenFile(p); return; } }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exiting) return;
        _active?.View?.CommitEdit();
        if (_keepSession && _s.RestoreSession)
        {
            try { SaveBackups(); SaveSession(); SaveWindow(); _exiting = true; return; }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
                e.Cancel = true;
                if (await Dialogs.Ask(this, "Can't keep unsaved text", $"The session could not be stored: {x.Message}\n\nClosing now loses unsaved changes.", "Stay open", "Close anyway") == 1) { _exiting = true; _ = Dispatcher.BeginInvoke(Close); }
                else Updater.CloseCancelled();
                return;
            }
        }
        if (_docs.Any(d => d.IsDirty))
        {
            e.Cancel = true;
            foreach (var d in _docs.Where(d => d.IsDirty).ToList()) if (!await Close(d)) { Updater.CloseCancelled(); return; }
            _exiting = true;
            _ = Dispatcher.BeginInvoke(Close); // closing again from inside OnClosing is not allowed
            return;
        }
        if (_keepSession) try { _store.Save(new Session()); SaveWindow(); } catch (IOException) { }
        _exiting = true;
    }

    // ---- Session ----
    void SaveWindow()
    {
        _s.Maximized = WindowState == System.Windows.WindowState.Maximized;
        if (WindowState == System.Windows.WindowState.Normal) { _s.WindowWidth = Width; _s.WindowHeight = Height; }
        if (_panel != "") _s.SidebarWidth = _main.ColumnDefinitions[0].ActualWidth;
        _store.Save(_s);
    }

    void SaveSession()
    {
        if (_active?.View is { } a) { _active.Caret = a.Editor.CaretOffset; _active.Scroll = a.Editor.VerticalOffset; }
        _store.Save(new Session
        {
            Active = _active?.Id,
            Tabs = _docs.Where(d => !d.IsEmptyUntitled).Select(d => new SessionTab
            {
                Id = d.Id, Path = d.Path, Title = d.Title, Encoding = d.Encoding.Name, Language = d.Language.Id, View = d.Mode.ToString(), Caret = d.Caret, Scroll = d.Scroll,
                Dirty = d.IsDirty, DiskTime = d.DiskTime, Bookmarks = d.View?.BookmarkLines ?? d.Bookmarks
            }).ToList()
        });
    }

    /// <summary>Keeps a copy of unsaved text every few seconds, so a crash or power cut loses almost nothing.</summary>
    void SaveBackups()
    {
        if (!_keepSession || !_s.RestoreSession) return;
        bool any = false;
        foreach (var d in _docs)
        {
            if (!d.IsDirty) { if (d.BackupStamp >= 0) { _store.DeleteBackup(d.Id); d.BackupStamp = -1; any = true; } continue; }
            if (d.BackupStamp == d.Stamp) continue;
            _store.SaveBackup(d.Id, d.Text.Text);
            d.BackupStamp = d.Stamp;
            any = true;
        }
        if (any) SaveSession();
    }

    /// <summary>The periodic backup must never take the app down, e.g. when the disk is full. Says so once.</summary>
    void TryBackup()
    {
        try { SaveBackups(); _backupFailed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_backupFailed) return;
            _backupFailed = true;
            _active?.View?.Banner($"Unsaved text can't be backed up right now: {e.Message}");
        }
    }
    bool _backupFailed;

    public void ReportError(Exception e)
    {
        TryBackup();
        _ = Dialogs.Ask(this, "Something went wrong", $"{e.Message}\n\nYour text is still here. Details are in crash.log in {_store.Dir}.", "OK");
    }

    void RestoreSession()
    {
        if (!_keepSession || !_s.RestoreSession) return;
        if (_store.LoadSession() is not { } session) { RecoverBackups(); return; }
        var active = default(Doc);
        foreach (var t in session.Tabs)
        {
            string? text = null; var enc = FileEncoding.ByName(t.Encoding); var time = t.DiskTime;
            if (t.Dirty) text = _store.LoadBackup(t.Id);
            bool dirty = text != null;
            if (text == null)
            {
                if (t.Path == null || !File.Exists(t.Path)) continue;
                try 
                {
                    time = File.GetLastWriteTimeUtc(t.Path);
                    var bytes = TextFile.ReadShared(t.Path);
                    if (time == t.DiskTime) text = TextFile.DecodeAs(bytes, enc); else (text, enc) = TextFile.Decode(bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            }
            var d = new Doc(t.Title, t.Path, text) { Id = t.Id, Caret = t.Caret, Scroll = t.Scroll, Bookmarks = t.Bookmarks, DiskTime = time };
            d.SetEncoding(enc); d.SetLanguage(Languages.ById(t.Language), t.Path == null);
            if (Enum.TryParse<ViewMode>(t.View, out var m)) { d.Mode = m; d.ModeChosen = true; }
            if (dirty) { d.ForceDirty(); d.BackupStamp = d.Stamp; }
            Watch(d);
            _docs.Add(d);
            if (t.Id == session.Active) active = d;
        }
        _store.PruneBackups(_docs.Select(d => d.Id).ToHashSet());
        if (_docs.Count > 0) Activate(active ?? _docs[0]);
    }

    /// <summary>Without a session file nothing says which tab a backup belongs to, but the text itself is still there.</summary>
    void RecoverBackups()
    {
        foreach (var id in _store.BackupIds())
        {
            if (_store.LoadBackup(id) is not { Length: > 0 } text) continue;
            var d = new Doc($"Recovered {_docs.Count + 1}", null, text) { Id = id };
            d.ForceDirty(); d.BackupStamp = d.Stamp;
            Watch(d);
            _docs.Add(d);
        }
        if (_docs.Count == 0) return;
        Activate(_docs[0]);
        _active!.View!.Banner("The list of open tabs could not be read. Unsaved text from the last session was recovered.");
    }

    // ---- Changes on disk ----
    void CheckDisk()
    {
        if (_checking || _exiting || _active is not { Path: not null } d || d.DiskTime == default) return;
        _checking = true;
        try
        {
            if (!File.Exists(d.Path)) { if (!d.IsDirty) { d.ForceDirty(); d.View?.Banner($"{d.Title} no longer exists on disk. Save to create it again."); } return; }
            var t = File.GetLastWriteTimeUtc(d.Path);
            if (t == d.DiskTime || t == d.IgnoredDiskTime) return;
            if (!d.IsDirty) { Reload(d); return; }
            d.IgnoredDiskTime = t;
            d.View?.Banner($"{d.Title} was changed by another program, and you have unsaved changes.", ("Load the version on disk", () => Reload(d)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { _checking = false; }
    }

    void Reload(Doc d, FileEncoding? as_ = null)
    {
        if (d.Path == null) return;
        try
        {
            var time = File.GetLastWriteTimeUtc(d.Path);
            var b = TextFile.ReadShared(d.Path);
            var (text, enc) = as_ != null ? (TextFile.DecodeAs(b, as_), as_) : TextFile.Decode(b);
            bool atEnd = d.View != null && d.View.Editor.CaretOffset == d.Text.TextLength && d.Text.TextLength > 0;
            d.SetEncoding(enc);
            d.SetText(text);
            d.MarkSaved(time);
            if (atEnd) d.View!.GoTo(d.Text.TextLength); // follow growing log files
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error("Can't reload file", e.Message); }
    }
}
