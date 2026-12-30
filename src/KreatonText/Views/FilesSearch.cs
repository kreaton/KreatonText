using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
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

public sealed record Hit(string Path, Doc? Doc, int Line, int Offset, int Length, string Preview, int PreviewAt);

/// <summary>Find in files, or in all open tabs.</summary>
public sealed class FilesSearch : UserControl
{
    const int MaxHits = 10_000;
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", ".vs", ".idea", "node_modules", "bin", "obj", "target", "dist", "__pycache__", ".venv" };

    readonly TextBox _find = new TextBox { Width = 260 }.Hint("Find in files"), _glob = new TextBox { Width = 150 }.Hint("*.sql;*.ps1");
    readonly ToggleButton _case, _word, _regex, _open;
    readonly TextBlock _info = Ui.Text("", "dim");
    readonly FlatTree _tree = new() { RowHeight = 22 };
    CancellationTokenSource? _cts;

    public Func<string?>? Folder { get; set; }
    public Func<IEnumerable<Doc>>? Docs { get; set; }
    public Action<Hit, bool>? Go { get; set; }
    public event Action? Closed;

    public FilesSearch()
    {
        _case = Ui.Toggle(L("Cc"), "Match case", false, _ => { }); _word = Ui.Toggle(L("W"), "Whole words", false, _ => { }); _regex = Ui.Toggle(L(".*"), "Regular expression", false, _ => { });
        _open = Ui.Toggle("Open tabs only", "Search the open tabs instead of the folder", false, _ => { });
        var go = new Button { Content = "Search", Focusable = false }.Cls("primary");
        go.Click += (_, _) => Start();
        var bar = new DockPanel { Margin = Ui.Th(10, 6) };
        bar.Children.Add(Ui.Tool("close", "Close", () => { _cts?.Cancel(); Closed?.Invoke(); }).Dock(Dock.Right));
        bar.Children.Add(Ui.Row(6, _find, Ui.Row(2, _case, _word, _regex), Ui.Text("in", "dim"), _glob, _open, go).Dock(Dock.Left));
        _info.Margin = Ui.Th(12, 0); bar.Children.Add(_info);
        var root = new DockPanel();
        root.Children.Add(bar.Dock(Dock.Top)); root.Children.Add(_tree);
        Content = root;
        KeyDown += (_, e) => { if (e.Real() == Key.Escape) { _cts?.Cancel(); Closed?.Invoke(); e.Handled = true; } };
        foreach (var t in new[] { _find, _glob }) t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Start(); e.Handled = true; } };
        _tree.Picked += (i, dbl) => { if (i is HitItem h) Go?.Invoke(h.Hit, dbl); };
    }

    static TextBlock L(string s) => new() { Text = s, FontSize = 12, FontWeight = FontWeights.SemiBold, MinWidth = 16, TextAlignment = TextAlignment.Center };

    public void Open(string? text) { if (!string.IsNullOrEmpty(text)) _find.Text = text; if (Folder?.Invoke() == null) _open.IsChecked = true; _find.FocusSoon(); }

    public async void Start()
    {
        _cts?.Cancel();
        var cts = _cts = new();
        var o = new SearchOptions(_find.Text ?? "", _case.IsChecked == true, _word.IsChecked == true, _regex.IsChecked == true);
        if (o.Pattern.Length == 0) return;
        try { TextOps.BuildRegex(o); } catch (ArgumentException) { _info.Text = "Invalid pattern"; return; }
        var folder = Folder?.Invoke();
        // Open tabs are searched as they are now, including unsaved changes.
        var docs = (Docs?.Invoke() ?? []).Select(d => (Doc: d, d.Path, Text: d.Text.CreateSnapshot())).ToList();
        bool openOnly = _open.IsChecked == true || folder == null;
        var globs = (_glob.Text ?? "").Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries);
        _info.Text = "Searching…";
        var groups = new List<(string Path, Doc? Doc, List<Hit> Hits)>();
        int files = 0, hits = 0;
        string? error = null;
        try
        {
            await Task.Run(() =>
            {
                bool Wanted(string name) => globs.Length == 0 || globs.Any(g => FileSystemName.MatchesSimpleExpression(g, name));
                void One(string path, Doc? doc, string text)
                {
                    files++;
                    var found = TextOps.FindAll(text, o);
                    if (found.Count == 0) return;
                    var list = new List<Hit>();
                    int line = 1, pos = 0;
                    foreach (var (s, n) in found)
                    {
                        if (hits >= MaxHits) break;
                        for (; pos < s; pos++) if (text[pos] == '\n') line++;
                        int a = s == 0 ? 0 : text.LastIndexOf('\n', s - 1) + 1, b = text.IndexOf('\n', s); if (b < 0) b = text.Length;
                        int from = Math.Max(a, s - 60);
                        while (from < s && char.IsWhiteSpace(text[from])) from++;
                        list.Add(new(path, doc, line, s, n, text[from..Math.Min(b, from + 220)].TrimEnd(), s - from));
                        hits++;
                    }
                    groups.Add((path, doc, list));
                }
                var openPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in docs)
                {
                    if (d.Path != null) openPaths.Add(d.Path);
                    if (!openOnly && (d.Path == null || !d.Path.StartsWith(folder!, StringComparison.OrdinalIgnoreCase))) continue;
                    if (Wanted(d.Path == null ? d.Doc.Title : Path.GetFileName(d.Path))) One(d.Path ?? d.Doc.Title, d.Doc, d.Text.Text);
                }
                if (openOnly) return;
                foreach (var f in Walk(folder!))
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if (hits >= MaxHits) break;
                    if (openPaths.Contains(f) || !Wanted(Path.GetFileName(f))) continue;
                    try
                    {
                        if (new FileInfo(f).Length > 50_000_000) continue;
                        var bytes = TextFile.ReadShared(f);
                        if (!TextFile.LooksBinary(bytes)) One(f, null, TextFile.Decode(bytes).Text);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }, cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { error = "The pattern is too slow. "; }
        if (cts != _cts) return;
        var items = groups.OrderBy(g => g.Path, StringComparer.OrdinalIgnoreCase).Select(g => (TreeItem)new FileItem(g.Path, folder, g.Hits, o)).ToList();
        _tree.SetRoots(items, true);
        _info.Text = error + (hits == 0 ? $"No results in {files:N0} files" : $"{hits:N0}{(hits >= MaxHits ? "+" : "")} results in {groups.Count:N0} of {files:N0} files");
    }

    public static IEnumerable<string> Walk(string root)
    {
        var todo = new Stack<string>([root]);
        while (todo.Count > 0)
        {
            var dir = todo.Pop();
            string[] files, dirs;
            try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files) yield return f;
            foreach (var d in dirs.OrderDescending())
                if (!SkipDirs.Contains(Path.GetFileName(d)) && !File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)) todo.Push(d);
        }
    }

    sealed class FileItem(string path, string? root, List<Hit> hits, SearchOptions o) : TreeItem
    {
        public override string Id => path;
        public override bool HasChildren => true;
        public override IEnumerable<TreeItem> Children => hits.Select(h => new HitItem(h));
        public override FrameworkElement Render()
        {
            _ = o;
            var dir = Path.GetDirectoryName(path) ?? "";
            if (root != null && dir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) dir = dir[root.Length..].TrimStart('\\', '/');
            return Ui.Row(8, Ui.Badge(Languages.ForFile(path)), Ui.Text(Path.GetFileName(path), "title"), Ui.Text(dir, "dim"), Ui.Text(hits.Count.ToString("N0"), "dim"));
        }
    }

    sealed class HitItem(Hit h) : TreeItem
    {
        public Hit Hit => h;
        public override string Id => $"{h.Path}:{h.Offset}";
        public override FrameworkElement Render()
        {
            var t = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            t.Code();
            int a = Math.Clamp(h.PreviewAt, 0, h.Preview.Length), b = Math.Clamp(a + h.Length, a, h.Preview.Length);
            t.Inlines.Add(h.Preview[..a]);
            t.Inlines.Add(new Run(h.Preview[a..b]) { Background = Ui.Brush("Match") });
            t.Inlines.Add(h.Preview[b..]);
            var n = Ui.Text(h.Line.ToString(), "dim"); n.Width = 46; n.FontSize = 12;
            return new DockPanel { Children = { n.Dock(Dock.Left), t } };
        }
    }
}
