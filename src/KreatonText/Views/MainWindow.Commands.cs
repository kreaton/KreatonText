using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonText.Core;

namespace KreatonText.Views;

public sealed partial class MainWindow
{
    readonly List<AppCommand> _cmds = new();
    readonly Dictionary<string, AppCommand> _byId = new();
    List<string>? _folderFiles;
    DateTime _lastShift;
    bool _altUsed, _shiftClean, _columnMode;

    public void Run(string id) { var c = _byId[id]; if (c.Enabled?.Invoke() != false) c.Run(); }

    void BuildCommands()
    {
        const ModifierKeys C = ModifierKeys.Control, S = ModifierKeys.Shift, A = ModifierKeys.Alt, N = ModifierKeys.None;
        Shortcut K(Key k, ModifierKeys m = C) => new(k, m);
        void Add(string id, string group, string title, Shortcut? key, Action run, bool ed = false, Func<bool>? check = null, Func<bool>? on = null, Shortcut? alt = null)
        { var c = new AppCommand(id, title, group, key, run) { EditorOnly = ed, Checked = check, Enabled = on, Alt = alt }; _cmds.Add(c); _byId.Add(id, c); }
        void V(Action<DocView> f) { if (_active?.View is { } v) f(v); }
        void L(Func<IEnumerable<string>, IEnumerable<string>> op, bool whole) => V(v => v.Lines(op, whole));
        void Flip(Action change) { change(); ApplySettings(); }
        bool Json() => _active?.Language.IsJson() == true;
        bool Rich() => _active?.View?.HasRichView == true;

        Add("new", "File", "New", K(Key.N), () => NewDoc());
        Add("open", "File", "Open…", K(Key.O), OpenDialog);
        Add("openfolder", "File", "Open folder…", K(Key.O, C | S), OpenFolderDialog);
        Add("save", "File", "Save", K(Key.S), () => { if (_active != null) _ = Save(_active); });
        Add("saveas", "File", "Save as…", K(Key.S, C | A), () => { if (_active != null) _ = SaveAs(_active); });
        Add("saveall", "File", "Save all", K(Key.S, C | S), async () => { foreach (var d in _docs.Where(d => d.IsDirty).ToList()) if (!await Save(d)) return; });
        Add("reload", "File", "Reload from disk", null, async () => { if (_active is { Path: not null } d && (!d.IsDirty || await Dialogs.Ask(this, "Reload", $"Discard your changes to {d.Title}?", "Discard", "Cancel") == 0)) Reload(d); });
        Add("close", "File", "Close tab", K(Key.W), () => { if (_active != null) _ = Close(_active); }, alt: K(Key.F4));
        Add("closeall", "File", "Close all tabs", K(Key.W, C | S), () => _ = CloseMany(_docs));
        Add("reopen", "File", "Reopen closed tab", K(Key.T, C | S), ReopenClosed);
        Add("exit", "File", "Exit", K(Key.F4, A), Close);

        Add("undo", "Edit", "Undo", K(Key.Z), () => _active?.Text.UndoStack.Undo());
        Add("redo", "Edit", "Redo", K(Key.Y), () => _active?.Text.UndoStack.Redo(), alt: K(Key.Z, C | S));
        Add("duplicate", "Edit", "Duplicate line or selection", K(Key.D), () => V(v => v.DuplicateLine()), true);
        Add("deleteline", "Edit", "Delete line", K(Key.L), () => V(v => v.DeleteLine()), true);
        Add("moveup", "Edit", "Move line up", K(Key.Up, C | S), () => V(v => v.MoveLines(-1)), true);
        Add("movedown", "Edit", "Move line down", K(Key.Down, C | S), () => V(v => v.MoveLines(1)), true);
        Add("join", "Edit", "Join lines", K(Key.J), () => L(TextOps.Join, false), true);
        Add("comment", "Edit", "Toggle comment", K(Key.Q), () => V(v => v.ToggleComment()), true, alt: K(Key.Oem2));
        Add("upper", "Edit", "UPPERCASE", K(Key.U, C | S), () => V(v => v.ChangeSelection(s => s.ToUpper())), true);
        Add("lower", "Edit", "lowercase", K(Key.U), () => V(v => v.ChangeSelection(s => s.ToLower())), true);
        Add("titlecase", "Edit", "Title Case", null, () => V(v => v.ChangeSelection(s => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower()))));
        Add("columnmode", "Edit", "Column (block) selection mode", K(Key.C, A | S), () => { _columnMode = !_columnMode; foreach (var d in _docs) if (d.View != null) d.View.ColumnMode = _columnMode; UpdateStatus(); V(v => Keyboard.Focus(v.Editor.TextArea)); }, check: () => _columnMode);
        Add("columnedit", "Edit", "Insert text or numbers in column…", K(Key.C, A), () =>
        {
            if (_active?.View is not { } v || _active.Mode == ViewMode.Rich) return;
            if (Dialogs.ColumnEditor(this, v.BlockRows) is { } make) { v.FillBlock(make); Keyboard.Focus(v.Editor.TextArea); }
        });
        Add("sortasc", "Lines", "Sort ascending", null, () => L(TextOps.SortAscending, true));
        Add("sortdesc", "Lines", "Sort descending", null, () => L(TextOps.SortDescending, true));
        Add("sortnum", "Lines", "Sort by first number", null, () => L(TextOps.SortNumeric, true));
        Add("dedupe", "Lines", "Remove duplicate lines", null, () => L(TextOps.RemoveDuplicates, true));
        Add("rmempty", "Lines", "Remove empty lines", null, () => L(TextOps.RemoveEmpty, true));
        Add("trim", "Lines", "Trim trailing spaces", null, () => L(TextOps.TrimTrailing, true));
        Add("reverse", "Lines", "Reverse line order", null, () => L(TextOps.Reverse, true));

        Add("find", "Search", "Find", K(Key.F), () => V(v => v.OpenFind(false)));
        Add("replace", "Search", "Replace", K(Key.H), () => V(v => v.OpenFind(true)), alt: K(Key.R));
        Add("findnext", "Search", "Find next", K(Key.F3, N), () => V(v => v.Find.Go(1)));
        Add("findprev", "Search", "Find previous", K(Key.F3, S), () => V(v => v.Find.Go(-1)));
        Add("findfiles", "Search", "Find in files", K(Key.F, C | S), () => ShowSearch(true));
        Add("goto", "Search", "Go to line…", K(Key.G), () => OpenPalette(":"));
        Add("brace", "Search", "Go to matching bracket", K(Key.B), () => V(v => v.GoToBrace()), true);
        Add("mark", "Search", "Toggle bookmark", K(Key.F2), () => V(v => v.ToggleBookmark(v.Editor.TextArea.Caret.Line)));
        Add("nextmark", "Search", "Next bookmark", K(Key.F2, N), () => V(v => v.NextBookmark(1)), true);
        Add("prevmark", "Search", "Previous bookmark", K(Key.F2, S), () => V(v => v.NextBookmark(-1)), true);
        Add("clearmarks", "Search", "Clear bookmarks", null, () => V(v => v.ClearBookmarks()));

        Add("palette", "View", "Search everywhere", K(Key.P), () => OpenPalette(""), alt: K(Key.P, C | S));
        Add("files", "View", "Files panel", K(Key.D1, A), () => TogglePanel("files"), check: () => _panel == "files");
        Add("structure", "View", "Structure panel", K(Key.D7, A), () => TogglePanel("structure"), check: () => _panel == "structure");
        Add("cycleview", "View", "Switch text / split / structured view", K(Key.E), () => V(v => v.CycleMode()), on: Rich);
        Add("wrap", "View", "Wrap long lines", K(Key.Z, A), () => Flip(() => _s.WordWrap = !_s.WordWrap), check: () => _s.WordWrap);
        Add("whitespace", "View", "Show whitespace", null, () => Flip(() => _s.ShowWhitespace = !_s.ShowWhitespace), check: () => _s.ShowWhitespace);
        Add("guides", "View", "Show indent guides", null, () => Flip(() => _s.ShowIndentGuides = !_s.ShowIndentGuides), check: () => _s.ShowIndentGuides);
        Add("foldall", "View", "Fold all", K(Key.D0, A), () => V(v => v.FoldAll(true)));
        Add("unfoldall", "View", "Unfold all", K(Key.D0, A | S), () => V(v => v.FoldAll(false)));
        Add("zoomin", "View", "Zoom in", K(Key.OemPlus), () => Zoom(1), alt: K(Key.Add));
        Add("zoomout", "View", "Zoom out", K(Key.OemMinus), () => Zoom(-1), alt: K(Key.Subtract));
        Add("zoomreset", "View", "Reset zoom", K(Key.D0), () => Flip(() => _s.FontSize = 14), alt: K(Key.NumPad0));
        Add("theme", "View", "Switch light and dark theme", null, () => Flip(() => _s.Theme = App.IsLight ? "Dark" : "Light"));
        Add("nexttab", "View", "Next tab", K(Key.Tab), () => StepTab(1), alt: K(Key.PageDown));
        Add("prevtab", "View", "Previous tab", K(Key.Tab, C | S), () => StepTab(-1), alt: K(Key.PageUp));

        Add("format", "Tools", "Format JSON", K(Key.M, C | A), () => V(v => { if (v.FormatJson()) v.LanguageChanged(); }), on: Json);
        Add("minify", "Tools", "Minify JSON", null, () => V(v => v.FormatJson(true)), on: Json);
        Add("copypath", "Tools", "Copy JSON path at cursor", K(Key.C, C | A), () => V(v => { if (v.CurrentNode is { } n) v.Copy(n.Path); }), on: Json);
        Add("copyfile", "Tools", "Copy file path", null, () => V(v => v.Copy(_active!.Path ?? _active.Title)));
        Add("reveal", "Tools", "Show in File Explorer", null, () => Reveal(_active!.Path!), on: () => _active?.Path != null);
        Add("shell", "Tools", "“Edit with KreatonText” in the Explorer menu", null, ShellMenu.Toggle, check: () => ShellMenu.Installed);
        Add("settings", "Tools", "Settings…", K(Key.OemComma), () => Dialogs.SettingsWindow(this, _s, ApplySettings));
        Add("keys", "Help", "Keyboard shortcuts", null, () => Dialogs.Keys(this, _cmds));
        Add("about", "Help", "About KreatonText", null, () => _ = Dialogs.Ask(this, "About KreatonText", $"KreatonText {typeof(App).Assembly.GetName().Version?.ToString(3)}\n\nBuilt with .NET, WPF, AvalonEdit and TextMateSharp (MIT licence). Includes the JetBrains Mono font (SIL Open Font License).\n\nNot affiliated with JetBrains or Notepad++.", "OK"));
    }

    void ApplySettings()
    {
        App.SetTheme(_s.Theme);
        foreach (var d in _docs) d.View?.ApplySettings();
        _tabs.Update(_docs, _active);
        UpdateStatus();
        if (_keepSession) try { _store.Save(_s); } catch (IOException) { }
    }

    void Zoom(int d) { _s.FontSize = Math.Clamp(_s.FontSize + d, 6, 72); ApplySettings(); }
    void StepTab(int d) { if (_docs.Count > 1 && _active != null) Activate(_docs[(_docs.IndexOf(_active) + d + _docs.Count) % _docs.Count]); }

    // ---- Keyboard ----
    void OnKeys(object s, KeyEventArgs e)
    {
        var key = e.Real();
        var mods = Ui.Mods;
        if (key is Key.LeftShift or Key.RightShift) { if (mods is not (ModifierKeys.None or ModifierKeys.Shift)) _shiftClean = false; else if (!e.IsRepeat) _shiftClean = true; return; }
        _shiftClean = false; _lastShift = default;
        if (_palette.Shown()) { if (key == Key.Escape) { _palette.Close(); e.Handled = true; } return; }
        // AltGr arrives as Ctrl+Alt and types characters such as { [ | @ on Danish and many other layouts.
        if (mods.HasFlag(ModifierKeys.Control | ModifierKeys.Alt) && Keyboard.IsKeyDown(Key.RightAlt)) return;
        bool inEditor = _active?.View?.Editor.TextArea.IsKeyboardFocusWithin == true;
        foreach (var c in _cmds)
        {
            if (!Match(c.Key) && !Match(c.Alt)) continue;
            if (c.EditorOnly && !inEditor) continue;
            if (c.Id is "undo" or "redo" && Keyboard.FocusedElement is TextBox) continue;
            if (c.Enabled?.Invoke() == false) continue;
            if (c.Id == "exit") return; // Windows handles Alt+F4
            e.Handled = true;
            _altUsed = mods.HasFlag(ModifierKeys.Alt);
            c.Run();
            return;
        }
        bool Match(Shortcut? g) => g != null && g.Key == key && g.Mods == mods;
    }

    void OnKeyUp(object s, KeyEventArgs e)
    {
        // Releasing Alt after Alt+drag or a shortcut must not move the focus to the menu bar.
        if (e.Real() is Key.LeftAlt or Key.RightAlt) { if (_altUsed) e.Handled = true; _altUsed = false; return; }
        if (e.Real() is not (Key.LeftShift or Key.RightShift) || !_shiftClean) return;
        var now = DateTime.UtcNow;
        if ((now - _lastShift).TotalMilliseconds < 350) { _lastShift = default; if (_palette.Shown()) _palette.Close(); else OpenPalette(""); }
        else _lastShift = now;
    }

    // ---- Menus ----
    Menu BuildMenu()
    {
        var menu = new Menu();
        MenuItem Top(string title, string group, params string[] breaksBefore)
        {
            var top = new MenuItem { Header = title };
            // Built when opened, so check marks and enabled states are always current.
            void Fill()
            {
                top.Items.Clear();
                foreach (var c in _cmds.Where(c => c.Group == group)) { if (breaksBefore.Contains(c.Id)) top.Items.Add(new Separator()); top.Items.Add(Cmd(c)); }
                if (group == "File") top.Items.Insert(3, Sub("Open recent", RecentMenu()));
                if (group == "Edit") top.Items.Add(Sub("Lines", _cmds.Where(c => c.Group == "Lines").Select(Cmd)));
            }
            Fill();
            top.SubmenuOpened += (_, e) => { if (e.OriginalSource == top) Fill(); };
            return top;
        }
        menu.Items.Add(Top("_File", "File", "save", "reload", "exit"));
        menu.Items.Add(Top("_Edit", "Edit", "duplicate", "comment", "upper", "columnmode"));
        menu.Items.Add(Top("_Search", "Search", "findfiles", "mark"));
        menu.Items.Add(Top("_View", "View", "cycleview", "foldall", "zoomin", "theme", "nexttab"));
        foreach (var (title, items) in new (string, Func<IEnumerable<Control>>)[] { ("E_ncoding", EncodingMenu), ("_Language", LanguageMenu) })
        {
            var top = new MenuItem { Header = title };
            void Fill() { top.Items.Clear(); foreach (var i in items()) top.Items.Add(i); }
            Fill();
            top.SubmenuOpened += (_, e) => { if (e.OriginalSource == top) Fill(); };
            menu.Items.Add(top);
        }
        menu.Items.Add(Top("_Tools", "Tools", "copyfile", "settings"));
        menu.Items.Add(Top("_Help", "Help"));
        return menu;
    }

    MenuItem Cmd(AppCommand c)
    {
        var m = Ui.Item(c.Title, () => Run(c.Id), c.Enabled?.Invoke() != false, c.Checked?.Invoke());
        m.InputGestureText = c.KeyText;
        return m;
    }

    static MenuItem Sub(string title, IEnumerable<Control> items) { var m = new MenuItem { Header = title }; foreach (var i in items) m.Items.Add(i); m.IsEnabled = m.Items.Count > 0; return m; }

    IEnumerable<Control> RecentMenu() => _s.Recent.Take(20).Select(p => (Control)Ui.Item(p, () => OpenFile(p)));

    IEnumerable<Control> EolMenu()
    {
        var cur = _active?.View?.Info?.Eol;
        foreach (var (name, val) in new[] { ("CRLF", "\r\n"), ("LF", "\n") })
            yield return Ui.Item(name == "CRLF" ? "CRLF (Windows)" : "LF (Unix, macOS)", () => _active?.View?.ConvertEol(val), true, cur == name);
    }

    IEnumerable<Control> EncodingMenu()
    {
        var d = _active;
        foreach (var e in FileEncoding.All)
            yield return Ui.Item(e.Name, () => { if (_active is { } a && a.Encoding != e) { a.SetEncoding(e); a.ForceDirty(); } }, d != null, d?.Encoding == e);
        yield return new Separator();
        // Choosing above changes how the file is saved. This reads the bytes again, for files that show wrong characters.
        yield return Sub("Reopen with encoding", d?.Path == null || d.IsDirty ? [] : FileEncoding.All.Select(e => (Control)Ui.Item(e.Name, () => { if (_active is { } a) Reload(a, e); })));
    }

    IEnumerable<Control> IndentMenu()
    {
        yield return Ui.Item("Use spaces", () => { _s.InsertSpaces = true; ApplySettings(); }, true, _s.InsertSpaces);
        yield return Ui.Item("Use tabs", () => { _s.InsertSpaces = false; ApplySettings(); }, true, !_s.InsertSpaces);
        yield return new Separator();
        foreach (int n in new[] { 2, 3, 4, 8 }) yield return Ui.Item($"{n} columns", () => { _s.TabSize = n; ApplySettings(); }, true, _s.TabSize == n);
    }

    static readonly string[] Common = ["plaintext", "bat", "powershell", "sql", "rust", "markdown", "json", "csv", "csharp", "xml", "yaml", "toml", "ini"];

    IEnumerable<Control> LanguageMenu()
    {
        MenuItem I(Language l) => Ui.Item(l.Name, () => _active?.SetLanguage(l, true), _active != null, _active?.Language == l);
        foreach (var id in Common) yield return I(Languages.ById(id));
        yield return new Separator();
        foreach (var g in Languages.All.Where(l => !Common.Contains(l.Id)).OrderBy(l => l.Name).GroupBy(l => l.Name[0] <= 'G' ? "A – G" : l.Name[0] <= 'O' ? "H – O" : "P – Z"))
            yield return Sub(g.Key, g.Select(I));
    }

    IEnumerable<Control> TabMenu(Doc d)
    {
        yield return Ui.Item("Close", () => _ = Close(d));
        yield return Ui.Item("Close others", () => _ = CloseMany(_docs.Where(x => x != d)), _docs.Count > 1);
        yield return Ui.Item("Close to the right", () => _ = CloseMany(_docs.Skip(_docs.IndexOf(d) + 1)), _docs.IndexOf(d) < _docs.Count - 1);
        yield return new Separator();
        yield return Ui.Item("Copy path", () => d.View?.Copy(d.Path!), d.Path != null && d.View != null);
        yield return Ui.Item("Show in File Explorer", () => Reveal(d.Path!), d.Path != null);
    }

    IEnumerable<Control> ExplorerMenu(TreeItem i)
    {
        if (i is not FileNode f) yield break;
        if (!f.IsDir) yield return Ui.Item("Open", () => OpenFile(f.Path)); else yield return Ui.Item("Open as folder", () => OpenFolder(f.Path));
        yield return Ui.Item("Copy path", () => _active?.View?.Copy(f.Path));
        yield return Ui.Item("Show in File Explorer", () => Reveal(f.Path));
    }

    static void Reveal(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    // ---- Search everywhere ----
    async void OpenPalette(string text)
    {
        _palette.Open(Entries, text);
        if (_s.Folder is { } dir && _folderFiles == null && Directory.Exists(dir))
        {
            var files = await Task.Run(() => FilesSearch.Walk(dir).Take(50_000).ToList());
            if (_s.Folder != dir) return;
            _folderFiles = files;
            _palette.Refresh();
            _ = Task.Delay(60_000).ContinueWith(_ => _folderFiles = null, TaskScheduler.FromCurrentSynchronizationContext()); // list the folder again later, to pick up new files
        }
    }

    List<PaletteEntry> Entries()
    {
        var l = new List<PaletteEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void F(string p, int boost)
        {
            if (!seen.Add(p)) return;
            var dir = Path.GetDirectoryName(p) ?? "";
            if (_s.Folder != null && dir.StartsWith(_s.Folder, StringComparison.OrdinalIgnoreCase)) dir = dir[_s.Folder.Length..].TrimStart('\\', '/');
            l.Add(new(Path.GetFileName(p), dir, l.Count < 200 ? Ui.Badge(Languages.ForFile(p)) : new Icon("file", 15), () => OpenFile(p), boost));
        }
        foreach (var d in _docs) { if (d.Path != null) seen.Add(d.Path); l.Add(new(d.Title, "Open tab", Ui.Badge(d.Language), () => Activate(d), 60)); }
        foreach (var p in _s.Recent) F(p, 40);
        foreach (var p in _folderFiles ?? []) F(p, 10);
        foreach (var c in _cmds.Where(c => c.Id != "palette" && c.Enabled?.Invoke() != false)) l.Add(new(c.Title, c.KeyText, null, () => Run(c.Id), 0));
        return l;
    }
}
