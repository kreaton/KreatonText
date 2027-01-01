using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>What the background pass worked out about one version of the text.</summary>
public sealed record Analysis(string Text, string Eol, JsonParseResult? Json, XmlParseResult? Xml, List<Symbol> Symbols, List<Fold> Folds, Dictionary<int, int> Braces);

/// <summary>Editor for one document: text, find bar, and for JSON, XML and CSV the structure tree or table grid.</summary>
public sealed partial class DocView : UserControl
{
    const int NoHighlightSize = 8_000_000, LongLine = 20_000, HugeLine = 100_000;

    public Doc Doc { get; }
    public TextEditor Editor { get; } = new();
    public Decorations Decor { get; }
    public FindBar Find { get; }
    public BookmarkMargin Marks { get; } = new();
    public FlatTree? Tree { get; private set; }
    public CsvGrid? Grid { get; private set; }
    public Analysis? Info { get; private set; }

    readonly Settings _s;
    readonly Grid _body = new();
    readonly Border _toolbar = new() { Padding = Ui.Th(8, 3), BorderThickness = new(0, 0, 0, 1), Visibility = Visibility.Collapsed };
    readonly Stack _banners = new();
    readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly RainbowCsv _rainbow = new();
    readonly FoldMargin _foldMargin = new();
    Highlighter? _hl;
    FoldingManager? _folds;
    TextBox? _treeFilter, _gridFilter;
    TextBlock? _gridInfo, _jsonInfo;
    char? _delimiter;
    int _version;
    bool _sync, _started;
    GridLength _sideJson = new(0.42, GridUnitType.Star), _sideCsv = new(1.4, GridUnitType.Star);

    public event Action? StatusChanged;
    public event Action? Analyzed;

    public DocView(Doc doc, Settings settings)
    {
        Doc = doc; _s = settings;
        Editor.Document = doc.Text;
        Editor.ShowLineNumbers = true;
        Editor.Padding = new(6, 0, 0, 0);
        Editor.Options.EnableRectangularSelection = true;
        Editor.Options.AllowScrollBelowDocument = true;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = true;
        Editor.Options.CutCopyWholeLine = true;
        Editor.Options.AllowToggleOverstrikeMode = true;
        Editor.Options.EnableTextDragDrop = true;
        Editor.Options.InheritWordWrapIndentation = true;
        Decor = new(Editor);
        Editor.TextArea.TextView.BackgroundRenderers.Add(Decor);
        Editor.TextArea.SelectionCornerRadius = 3;
        Editor.TextArea.LeftMargins.Insert(0, Marks);
        foreach (var m in Editor.TextArea.LeftMargins.OfType<System.Windows.Shapes.Line>().ToList()) Editor.TextArea.LeftMargins.Remove(m);
        foreach (int line in doc.Bookmarks) if (line >= 1 && line <= doc.Text.LineCount) AddMark(line);
        Marks.Toggled += ToggleBookmark;
        Editor.TextArea.LeftMargins.Add(_foldMargin); // also the gap between line numbers and text
        Editor.BorderThickness = default;
        Editor.HorizontalScrollBarVisibility = Editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        // Our own commands handle these keys. AvalonEdit's defaults would clash (Ctrl+D deletes a line there).
        foreach (var h in Editor.TextArea.DefaultInputHandler.Editing.InputBindings.OfType<KeyBinding>().Where(k => k.Command == AvalonEditCommands.DeleteLine).ToList()) Editor.TextArea.DefaultInputHandler.Editing.InputBindings.Remove(h);
        Editor.ContextMenu = new ContextMenu(); Editor.ContextMenuOpening += (_, _) => FillMenu();
        Find = new(this);

        var root = Ui.MkGrid("Auto,Auto,Auto,*", "");
        root.Children.Add(_banners.At(0, 0)); root.Children.Add(_toolbar.Res(Border.BorderBrushProperty, "Line").At(1, 0)); root.Children.Add(Find.At(2, 0)); root.Children.Add(_body.At(3, 0));
        Content = root;

        Editor.TextArea.Caret.PositionChanged += (_, _) => CaretMoved();
        Editor.TextArea.SelectionChanged += (_, _) => { UpdateWord(); StatusChanged?.Invoke(); };
        Editor.Document.TextChanged += (_, _) => { _version++; Decor.Brace = null; _delay.Stop(); _delay.Start(); };
        _delay.Tick += (_, _) => { _delay.Stop(); Analyze(); Find.Search(false); };
        Editor.PreviewMouseWheel += (_, e) => { if (Ui.Mods == ModifierKeys.Control) { ZoomRequested?.Invoke(Math.Sign(e.Delta)); e.Handled = true; } };
        Editor.TextArea.TextEntering += AutoPair;
        InitBlock();
        App.ThemeChanged += ThemeChanged;
        ApplySettings();
        LanguageChanged();
        _started = true;
        Editor.CaretOffset = Math.Clamp(doc.Caret, 0, doc.Text.TextLength);
        double scroll = doc.Scroll;
        if (scroll > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Editor.ScrollToVerticalOffset(scroll));
    }

    public event Action<int>? ZoomRequested;

    void ThemeChanged() { SetHighlighter(); ApplyTheme(); BuildToolbar(); if (Tree != null) BuildTree(); }

    /// <summary>Call when the tab is closed for good.</summary>
    public void Release() { App.ThemeChanged -= ThemeChanged; _hl?.Dispose(); _delay.Stop(); _version++; }

    void FillMenu()
    {
        var m = Editor.ContextMenu.Items;
        m.Clear();
        void Add(string t, string keys, Action a, bool on = true) { var i = Ui.Item(t, a, on); i.InputGestureText = keys; m.Add(i); }
        bool sel = !Area.Selection.IsEmpty;
        Add("Cut", "Ctrl+X", () => { CopyBlockOr(ApplicationCommands.Cut); }, sel); Add("Copy", "Ctrl+C", () => CopyBlockOr(ApplicationCommands.Copy), sel); Add("Paste", "Ctrl+V", PasteSmart);
        m.Add(new Separator());
        Add("Select all", "Ctrl+A", Editor.SelectAll); Add("Toggle comment", "Ctrl+Q", ToggleComment, Doc.Language.LineComment != null || Doc.Language.BlockOpen != null);
        Add("Toggle bookmark", "Ctrl+F2", () => ToggleBookmark(Area.Caret.Line));
        if (Doc.Language.IsJson() && CurrentNode is { } n) { m.Add(new Separator()); Add("Copy JSON path", "Ctrl+Alt+C", () => Copy(n.Path)); }
        if (CurrentXml is { } x) { m.Add(new Separator()); Add("Copy XPath", "Ctrl+Alt+C", () => Copy(x.Path)); }
    }

    // ---- Settings and theme ----
    public void ApplySettings()
    {
        Editor.FontFamily = _s.FontFamily == "JetBrains Mono" ? (FontFamily)FindResource("CodeFont") : new FontFamily(_s.FontFamily + ", Consolas, Courier New");
        Editor.FontSize = _s.FontSize;
        Editor.WordWrap = _s.WordWrap;
        Editor.Options.IndentationSize = _s.TabSize;
        Editor.Options.ConvertTabsToSpaces = _s.InsertSpaces && Doc.Language.Id != "makefile" && !(Doc.Language == Languages.Csv);
        Editor.Options.ShowSpaces = Editor.Options.ShowTabs = _s.ShowWhitespace;
        Editor.Options.ShowEndOfLine = _s.ShowWhitespace;
        Decor.Guides = _s.ShowIndentGuides;
        ApplyTheme();
        UpdateWord();
    }

    void ApplyTheme()
    {
        var a = Editor.TextArea;
        Editor.Background = Brushes.Transparent; // the rounded panel behind shows through
        Editor.Foreground = Ui.Brush("Fg");
        Editor.LineNumbersForeground = Ui.Brush("LineNo");
        a.SelectionBrush = Ui.Brush("EditorSel"); a.SelectionBorder = null; a.SelectionForeground = null; a.SelectionCornerRadius = 3;
        a.Caret.CaretBrush = Ui.Brush("Fg");
        a.TextView.CurrentLineBackground = Ui.Brush("CurrentLine");
        a.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        a.TextView.LinkTextForegroundBrush = Ui.Brush("Accent");
        a.TextView.NonPrintableCharacterBrush = Ui.Brush("LineNo");
        a.TextView.Redraw();
        Marks.InvalidateVisual(); _foldMargin.InvalidateVisual();
    }

    // ---- Language and layout ----
    public bool HasRichView => Doc.Language.IsJson() || Doc.Language.IsXml() || Doc.Language == Languages.Csv;

    public void LanguageChanged()
    {
        var l = Doc.Language;
        int longest = 0;
        foreach (var line in Doc.Text.Lines) longest = Math.Max(longest, line.Length);
        bool plain = Doc.Text.TextLength > NoHighlightSize || longest > LongLine;
        var tv = Editor.TextArea.TextView;
        tv.LineTransformers.Remove(_rainbow);
        if (l == Languages.Csv && !plain) tv.LineTransformers.Add(_rainbow);
        _scope = plain ? null : l.Scope;
        SetHighlighter();

        if (l.Fold != FoldStyle.None && !plain) { if (_folds == null) InstallFolds(); }
        else if (_folds != null) { FoldingManager.Uninstall(_folds); _folds = null; _foldMargin.Manager = null; }

        _banners.Children.Clear();
        if (HasRichView)
        {
            // A tab restored from the last session keeps the view it had.
            if (_started || !Doc.ModeChosen) Doc.Mode = l == Languages.Csv ? (_s.CsvGrid ? ViewMode.Rich : ViewMode.Text) : (l.IsXml() ? _s.XmlStructure : _s.JsonStructure) ? ViewMode.Split : ViewMode.Text;
        }
        else Doc.Mode = ViewMode.Text;
        if (longest > HugeLine)
        {
            if (l.IsJson())
            {
                Doc.Mode = ViewMode.Rich; // very long lines are slow to lay out as text, the tree is not
                Banner("This JSON is on very long lines, so it opened as structure only.", ("Format it", () => { FormatJson(); LanguageChanged(); SetMode(ViewMode.Split); }));
            }
            else if (l.IsXml()) { Doc.Mode = ViewMode.Rich; Banner("This XML is on very long lines, so it opened as structure only.", ("Format it", () => { FormatXml(); LanguageChanged(); SetMode(ViewMode.Split); })); }
            else if (l != Languages.Csv) Banner("This file has very long lines. Highlighting is off and scrolling may be slow.");
        }
        else if (plain && (l.Scope != null || l == Languages.Csv)) Banner("Highlighting and folding are off for this file because of its size.");
        ApplyTheme();
        BuildToolbar();
        Layout3();
        Analyze();
    }

    string? _scope;

    void SetHighlighter()
    {
        var t = Editor.TextArea.TextView.LineTransformers;
        if (_hl != null) { t.Remove(_hl); _hl.Dispose(); _hl = null; }
        if (_scope == null) return;
        try { t.Insert(0, _hl = new Highlighter(Editor, _scope)); } catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); } // a broken grammar must not stop the file from opening
    }

    void InstallFolds()
    {
        _folds = FoldingManager.Install(Editor.TextArea);
        foreach (var m in Editor.TextArea.LeftMargins.OfType<FoldingMargin>().ToList()) Editor.TextArea.LeftMargins.Remove(m);
        _foldMargin.Manager = _folds;
    }

    public Border Banner(string text, params (string Label, Action Run)[] actions)
    {
        var b = new Border { Padding = Ui.Th(12, 5) }.Res(Border.BackgroundProperty, "Banner");
        var dock = new DockPanel();
        dock.Children.Add(Ui.Tool("close", "Dismiss", () => _banners.Children.Remove(b)).Dock(Dock.Right));
        foreach (var (label, run) in Enumerable.Reverse(actions))
        {
            var x = new Button { Content = label, Focusable = false }.Cls("tool", "link").Dock(Dock.Right);
            x.Click += (_, _) => { _banners.Children.Remove(b); run(); };
            dock.Children.Add(x);
        }
        var t = Ui.Text(text); t.TextWrapping = TextWrapping.Wrap;
        dock.Children.Add(t);
        b.Child = dock;
        _banners.Children.Add(b);
        return b;
    }

    public void SetMode(ViewMode m)
    {
        if (!HasRichView || Doc.Mode == m) return;
        Doc.Mode = m;
        BuildToolbar();
        Layout3();
        Sync();
        FocusMain();
    }

    public void CycleMode() => SetMode(Doc.Mode switch { ViewMode.Text => ViewMode.Split, ViewMode.Split => ViewMode.Rich, _ => ViewMode.Text });

    public void FocusMain() { if (Doc.Mode == ViewMode.Rich && Grid != null) Grid.FocusGrid(); else if (Doc.Mode == ViewMode.Rich && Tree != null) Tree.FocusList(); else Keyboard.Focus(Editor.TextArea); }

    void BuildToolbar()
    {
        _toolbar.Show(HasRichView);
        _treeFilter = _gridFilter = null; _gridInfo = _jsonInfo = null;
        if (!HasRichView) { _toolbar.Child = null; return; }
        bool csv = Doc.Language == Languages.Csv;
        ToggleButton Seg(ViewMode m, string icon, string tip)
        {
            var t = Ui.Toggle(icon, tip, Doc.Mode == m, _ => { });
            t.Click += (_, _) => { t.IsChecked = true; SetMode(m); };
            return t;
        }
        var seg = Ui.Row(2, Seg(ViewMode.Text, "text", "Text only"), Seg(ViewMode.Split, csv ? "splitrows" : "split", csv ? "Table and text" : "Structure and text"), Seg(ViewMode.Rich, csv ? "grid" : "tree", csv ? "Table only" : "Structure only"));
        var dock = new DockPanel { LastChildFill = false };
        dock.Children.Add(seg.Dock(Dock.Right));
        TextBox Filter(string hint, string? val, Action<string> changed)
        {
            var t = new TextBox { Width = 210, FontSize = 12, Text = val ?? "" }.Hint(hint, "search");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            timer.Tick += (_, _) => { timer.Stop(); changed(t.Text ?? ""); };
            t.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
            t.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { t.Text = ""; FocusMain(); e.Handled = true; } else if (e.Key is Key.Down or Key.Enter) { FocusSide(); e.Handled = true; } };
            return t;
        }
        if (csv)
        {
            _gridInfo = Ui.Text("", "dim"); _gridInfo.Margin = Ui.Th(8, 0);
            var delim = new Button { Focusable = false }.Cls("tool").Tip("Column separator");
            delim.Content = "Separator: " + DelimiterName(_delimiter ?? Grid?.Table.Delimiter ?? CsvTable.DetectDelimiter(Doc.Text.Text));
            delim.Click += (_, _) =>
            {
                var items = new List<Control> { Ui.Item("Detect automatically", () => SetDelimiter(null), true, _delimiter == null) };
                foreach (var d in CsvTable.Delimiters) items.Add(Ui.Item(DelimiterName(d), () => SetDelimiter(d), true, _delimiter == d));
                Ui.Popup(items, delim, PlacementMode.Bottom);
            };
            var left = Ui.Row(4);
            if (Doc.Mode != ViewMode.Text)
            {
                left.Children.Add(_gridFilter = Filter("Filter rows", Grid?.Filter, s => { if (Grid != null) { Grid.Filter = s; UpdateGridInfo(); } }));
                left.Children.Add(Ui.Toggle("First row is header", "Use the first row as column names", _s.CsvHeader, on => { _s.CsvHeader = on; if (Grid != null) { Grid.HasHeader = on; UpdateGridInfo(); } }));
            }
            delim.Padding = Ui.Th(8, 4);
            left.Children.Add(delim);
            if (Doc.Mode != ViewMode.Text) left.Children.Add(Ui.Tool("plus", "Add row at the end", () => Grid?.AddRowAtEnd()));
            left.Children.Add(_gridInfo);
            dock.Children.Add(left.Dock(Dock.Left));
        }
        else
        {
            _jsonInfo = Ui.Text("", "dim"); _jsonInfo.Margin = Ui.Th(8, 0);
            var left = Ui.Row(4);
            if (Doc.Mode != ViewMode.Text)
            {
                left.Children.Add(_treeFilter = Filter(Doc.Language.IsXml() ? "Filter names and values" : "Filter keys and values", null, _ => BuildTree()));
                left.Children.Add(Ui.Tool("expand", "Expand all", () => Tree?.ExpandAll()));
                left.Children.Add(Ui.Tool("collapse", "Collapse all", () => Tree?.CollapseAll()));
            }
            left.Children.Add(Ui.Tool("format", $"Format {(Doc.Language.IsXml() ? "XML" : "JSON")} (Ctrl+Alt+M)", () => Format()));
            left.Children.Add(_jsonInfo);
            dock.Children.Add(left.Dock(Dock.Left));
        }
        _toolbar.Child = dock;
        UpdateInfo();
    }

    static string DelimiterName(char c) => c switch { ',' => "comma", ';' => "semicolon", '\t' => "tab", '|' => "pipe", _ => c.ToString() };
    void SetDelimiter(char? d) { _delimiter = d; LoadGrid(); BuildToolbar(); }

    /// <summary>JSON and XML: tree left of the text. CSV: table above the text, because tables are wide.</summary>
    void Layout3()
    {
        bool csv = Doc.Language == Languages.Csv;
        if (_body.ColumnDefinitions.Count == 3) _sideJson = _body.ColumnDefinitions[0].Width;
        if (_body.RowDefinitions.Count == 3) _sideCsv = _body.RowDefinitions[0].Height;
        _body.Children.Clear();
        _body.ColumnDefinitions.Clear(); _body.RowDefinitions.Clear();
        if (!HasRichView) { Tree = null; Grid = null; }
        FrameworkElement? side = null;
        if (HasRichView && Doc.Mode != ViewMode.Text)
        {
            if (csv) { Tree = null; side = Grid ??= MakeGrid(); }
            else { Grid = null; side = Tree ??= MakeTree(); }
        }
        // Unhook a control from its previous place before it is shown again.
        if (Doc.Mode == ViewMode.Split && side != null)
        {
            var split = new GridSplitter { ResizeDirection = csv ? GridResizeDirection.Rows : GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            var line = new Border { IsHitTestVisible = false }.Res(Border.BackgroundProperty, "Line");
            if (csv)
            {
                foreach (var x in new RowDefinition[] { new() { Height = _sideCsv, MinHeight = 90 }, new() { Height = new(5) }, new() { MinHeight = 60 } }) _body.RowDefinitions.Add(x);
                line.Height = 1; split.Height = 5;
                _body.Children.Add(side.At(0, 0)); _body.Children.Add(line.At(1, 0)); _body.Children.Add(split.At(1, 0)); _body.Children.Add(Editor.At(2, 0));
            }
            else
            {
                foreach (var x in new ColumnDefinition[] { new() { Width = _sideJson, MinWidth = 140 }, new() { Width = new(5) }, new() { MinWidth = 160 } }) _body.ColumnDefinitions.Add(x);
                line.Width = 1; split.Width = 5;
                _body.Children.Add(side.At(0, 0)); _body.Children.Add(line.At(0, 1)); _body.Children.Add(split.At(0, 1)); _body.Children.Add(Editor.At(0, 2));
            }
        }
        else _body.Children.Add((Doc.Mode == ViewMode.Rich && side != null ? side : Editor).At(0, 0));
        if (side is CsvGrid) LoadGrid();
        if (side is FlatTree) BuildTree();
    }

    // ---- Background analysis ----
    async void Analyze()
    {
        int v = _version;
        var snap = Doc.Text.CreateSnapshot();
        var lang = Doc.Language;
        bool skip = snap.TextLength > 30_000_000;
        var info = await Task.Run(() => Work(snap.Text, lang, skip));
        if (v != _version || lang != Doc.Language) return;
        Info = info;
        if (_folds != null)
        {
            int len = Doc.Text.TextLength;
            _folds.UpdateFoldings(info.Folds.Where(f => f.End <= len).Select(f => new NewFolding(f.Start, f.End) { Name = f.Label }), -1);
            _foldMargin.InvalidateVisual();
        }
        if (Tree != null) BuildTree();
        if (Grid != null && Grid.Table.Text != info.Text) LoadGrid(info.Text);
        if (lang == Languages.Csv) _rainbow.Delimiter = _delimiter ?? Grid?.Table.Delimiter ?? CsvTable.DetectDelimiter(info.Text);
        UpdateInfo();
        UpdateBrace();
        Sync();
        Analyzed?.Invoke();
        StatusChanged?.Invoke();
    }

    public static Analysis Work(string text, Language lang, bool skip = false)
    {
        var eol = TextFile.EolName(text);
        if (skip) return new(text, eol, null, null, new(), new(), new());
        var json = lang.IsJson() ? JsonOutline.Parse(text, lang == Languages.JsonLines) : null;
        var xml = lang.IsXml() ? XmlOutline.Parse(text) : null;
        bool small = text.Length < NoHighlightSize;
        var braces = new Dictionary<int, int>();
        if (small && lang != Languages.Csv) foreach (var (a, b) in Folds.Pairs(text, lang)) { braces[a] = b; braces[b] = a; }
        return new(text, eol, json, xml, small ? Symbols.Find(text, lang) : new(), small ? Folds.Find(text, lang) : new(), braces);
    }

    void UpdateInfo()
    {
        UpdateGridInfo();
        if (_jsonInfo == null || Info is not { } info || info.Json == null && info.Xml == null) return;
        if (Error is { } e)
        {
            var loc = Doc.Text.GetLocation(Math.Min(e.Offset, Doc.Text.TextLength));
            _jsonInfo.Text = $"{e.Message} (line {loc.Line})";
            _jsonInfo.Res(TextBlock.ForegroundProperty, "Error");
            _jsonInfo.Cursor = Cursors.Hand;
            _jsonInfo.MouseLeftButtonDown -= GoToError; _jsonInfo.MouseLeftButtonDown += GoToError;
        }
        else { _jsonInfo.Text = info.Json?.Root == null && info.Xml?.Root == null ? "Empty" : info.Xml != null ? "Well-formed XML" : "Valid JSON"; _jsonInfo.Res(TextBlock.ForegroundProperty, "FgDim"); _jsonInfo.Cursor = Cursors.Arrow; _jsonInfo.MouseLeftButtonDown -= GoToError; }
    }

    ParseError? Error => Info?.Json?.Error ?? Info?.Xml?.Error;

    void GoToError(object s, MouseButtonEventArgs e) { if (Error is { } err) { if (Doc.Mode == ViewMode.Rich) SetMode(ViewMode.Split); GoTo(err.Offset); } }

    // ---- JSON and XML structure ----
    FlatTree MakeTree()
    {
        var t = new FlatTree { Menu = item => item is XmlItem ? XmlMenu(item) : JsonMenu(item) };
        t.OpenId("$");
        t.Picked += (item, dbl) =>
        {
            (int Start, int ValueStart, int ValueEnd, bool HasValue) n;
            if (item is JsonItem { Node: var j }) n = (j.Start, j.ValueStart, j.End, !j.IsContainer);
            else if (item is XmlItem { Node: var x }) n = (x.Start, x.ValueStart, x.ValueEnd, x.HasValue);
            else return;
            if (Doc.Mode == ViewMode.Split) { _sync = true; SelectRange(n.Start, 0, false); _sync = false; if (dbl && n.HasValue) { SelectRange(n.ValueStart, n.ValueEnd - n.ValueStart, true); } }
            else if (dbl && n.HasValue && Doc.Text.Lines.Max(l => l.Length) < HugeLine) { SetMode(ViewMode.Split); SelectRange(n.ValueStart, n.ValueEnd - n.ValueStart, true); }
            StatusChanged?.Invoke();
        };
        return t;
    }

    void BuildTree()
    {
        if (Tree == null || Info is not { } info || info.Json == null && info.Xml == null) return;
        var f = string.IsNullOrWhiteSpace(_treeFilter?.Text) ? null : _treeFilter.Text.Trim();
        if (info.Json?.Root is { } j) Tree.SetRoots([new JsonItem(j, info.Text, f == null ? null : JsonItem.Search(j, info.Text, f))], f != null);
        else if (info.Xml?.Root is { } x) Tree.SetRoots([new XmlItem(x, info.Text, f == null ? null : XmlItem.Search(x, info.Text, f))], f != null);
        else Tree.SetRoots([]);
    }

    IEnumerable<Control> JsonMenu(TreeItem item)
    {
        if (item is not JsonItem j) yield break;
        var n = j.Node;
        yield return Ui.Item("Copy value", () => Copy(n.Kind == JsonKind.String ? JsonItem.Decode(Info!.Text, n) : Info!.Text[n.ValueStart..n.End]));
        if (n.Key != null) yield return Ui.Item("Copy key", () => Copy(n.Key));
        yield return Ui.Item("Copy path", () => Copy(n.Path));
        yield return new Separator();
        yield return Ui.Item("Show in text", () => { if (Doc.Mode == ViewMode.Rich) SetMode(ViewMode.Split); SelectRange(n.ValueStart, n.End - n.ValueStart, true); });
    }

    IEnumerable<Control> XmlMenu(TreeItem item)
    {
        if (item is not XmlItem { Node: var n }) yield break;
        if (n.HasValue) yield return Ui.Item("Copy value", () => Copy(XmlItem.Decode(Info!.Text, n)));
        if (n.Kind != XmlKind.Text) yield return Ui.Item("Copy name", () => Copy(n.Name));
        if (n.Kind == XmlKind.Element) yield return Ui.Item("Copy element", () => Copy(Info!.Text[n.Start..n.End]));
        yield return Ui.Item("Copy XPath", () => Copy(n.Path));
        yield return new Separator();
        yield return Ui.Item("Show in text", () => { if (Doc.Mode == ViewMode.Rich) SetMode(ViewMode.Split); SelectRange(n.Start, n.End - n.Start, true); });
    }

    public void Copy(string s) => Ui.SetClipboard(s);

    /// <summary>The JSON node at the caret, or the selected one when only the structure is showing.</summary>
    public JsonNode? CurrentNode => Doc.Mode == ViewMode.Rich ? (Tree?.Selected as JsonItem)?.Node
        : Info?.Json?.Root is { } r && Info.Text.Length == Doc.Text.TextLength ? r.Find(Editor.CaretOffset) : null;

    /// <summary>The same for XML.</summary>
    public XmlNode? CurrentXml => Doc.Mode == ViewMode.Rich ? (Tree?.Selected as XmlItem)?.Node
        : Info?.Xml?.Root is { } r && Info.Text.Length == Doc.Text.TextLength ? r.Find(Editor.CaretOffset) : null;

    public bool FormatJson(bool minify = false)
    {
        var text = Doc.Text.Text;
        var r = JsonOutline.Parse(text, Doc.Language == Languages.JsonLines);
        if (CantFormat(r.Root != null, r.Error, "JSON")) return false;
        var nl = FormatEol(text);
        Doc.SetText(minify || Doc.Language == Languages.JsonLines ? JsonOutline.Minify(text, nl) : JsonOutline.Format(text, FormatIndent, nl));
        return true;
    }

    public bool FormatXml()
    {
        var text = Doc.Text.Text;
        var r = XmlOutline.Parse(text);
        if (CantFormat(r.Root != null, r.Error, "XML")) return false;
        var formatted = XmlOutline.Format(text, FormatIndent, FormatEol(text));
        if (formatted != text) Doc.SetText(formatted);
        return true;
    }

    /// <summary>Formats JSON or XML.</summary>
    public bool Format() => Doc.Language.IsXml() ? FormatXml() : FormatJson();

    string FormatIndent => _s.InsertSpaces ? new string(' ', _s.TabSize) : "\t";
    string FormatEol(string text) => TextFile.EolName(text) switch { "LF" => "\n", "" => _s.NewFileEol == "LF" ? "\n" : "\r\n", _ => "\r\n" };

    bool CantFormat(bool any, ParseError? error, string what)
    {
        if (any && error == null) return false;
        Banner(error == null ? $"There is no {what} to format." : $"Can't format, line {Doc.Text.GetLocation(error.Offset).Line}: {error.Message}.");
        return true;
    }

    // ---- CSV table ----
    CsvGrid MakeGrid()
    {
        var g = new CsvGrid { HasHeader = _s.CsvHeader };
        g.Edit = edits =>
        {
            if (g.Table.Text.Length != Doc.Text.TextLength) { LoadGrid(); return; } // text changed underneath: positions are stale
            using (Doc.Text.RunUpdate()) foreach (var e in edits) Doc.Text.Replace(e.Offset, e.Length, e.Text);
            LoadGrid();
        };
        g.ActiveCellChanged += () =>
        {
            if (Doc.Mode == ViewMode.Split && !_sync && g.IsKeyboardFocusWithin && g.Active is { } a && a.Col < g.Table.Rows[a.Row].Length && g.Table.Text.Length == Doc.Text.TextLength)
            { _sync = true; var f = g.Table.Rows[a.Row][a.Col]; SelectRange(f.Start, f.Length, false); _sync = false; }
            StatusChanged?.Invoke();
        };
        return g;
    }

    public void CommitEdit() => Grid?.CommitEdit();

    void LoadGrid(string? text = null)
    {
        if (Grid == null) return;
        Grid.SetTable(CsvTable.Parse(text ?? Doc.Text.Text, _delimiter));
        _rainbow.Delimiter = Grid.Table.Delimiter;
        UpdateGridInfo();
    }

    void UpdateGridInfo()
    {
        if (_gridInfo == null) return;
        if (Grid == null) { _gridInfo.Text = ""; return; }
        int uneven = Grid.Table.Rows.Count(r => r.Length != Grid.Table.ColumnCount);
        _gridInfo.Text = (Grid.Filter.Length > 0 ? $"{Grid.VisibleRows:N0} of {Grid.DataRows:N0} rows" : $"{Grid.DataRows:N0} rows") + $", {Grid.Table.ColumnCount} columns"
            + (uneven > 0 ? $", {uneven:N0} shorter than the rest" : "");
    }

    public void FocusSide() { if (Grid != null) Grid.FocusGrid(); else Tree?.FocusList(); }

    /// <summary>Ctrl+F: the row or key filter when no text is showing, otherwise the find bar.</summary>
    public void OpenFind(bool replace)
    {
        if (Doc.Mode == ViewMode.Rich && !replace && (_gridFilter ?? _treeFilter) is { } f) { f.FocusSoon(); return; }
        if (Doc.Mode == ViewMode.Rich) SetMode(ViewMode.Split);
        Find.Open(replace);
    }

    // ---- Caret ----
    void CaretMoved() { UpdateBrace(); Sync(); StatusChanged?.Invoke(); }

    void Sync()
    {
        if (_sync || Doc.Mode != ViewMode.Split || Info == null || Info.Text.Length != Doc.Text.TextLength) return;
        _sync = true;
        int at = Editor.CaretOffset;
        if (Tree != null && string.IsNullOrEmpty(_treeFilter?.Text) && Info.Json?.Root is { } root)
        {
            var ids = new List<string>();
            for (var n = root.Find(at); n != null; n = n.Parent) ids.Insert(0, n.Path);
            Tree.Reveal(ids);
        }
        else if (Tree != null && string.IsNullOrEmpty(_treeFilter?.Text) && Info.Xml?.Root is { } xml)
        {
            var ids = new List<string>();
            for (var n = xml.Find(at); n != null; n = n.Parent) ids.Insert(0, n.Id);
            Tree.Reveal(ids);
        }
        else if (Grid != null && Editor.TextArea.IsKeyboardFocusWithin)
        {
            var rows = Grid.Table.Rows;
            int lo = 0, hi = rows.Count - 1, r = -1;
            while (lo <= hi) { int m = (lo + hi) / 2; if (rows[m][0].Start <= at) { r = m; lo = m + 1; } else hi = m - 1; }
            if (r >= 0) { int c = Array.FindLastIndex(rows[r], f => f.Start <= at); Grid.Select(r, Math.Max(0, c)); }
        }
        _sync = false;
    }

    void UpdateWord()
    {
        var sel = Editor.TextArea.Selection;
        string? w = _s.HighlightOccurrences && !sel.IsMultiline && sel.Length is > 1 and < 100 ? Editor.SelectedText : null;
        if (string.IsNullOrWhiteSpace(w)) w = null;
        if (w == Decor.Word && w == null) return;
        Decor.Word = w;
        Editor.TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background);
    }

    void UpdateBrace()
    {
        (int, int)? b = null;
        if (Info != null && Info.Text.Length == Doc.Text.TextLength)
        {
            int c = Editor.CaretOffset;
            if (Info.Braces.TryGetValue(c, out int o)) b = (c, o);
            else if (Info.Braces.TryGetValue(c - 1, out o)) b = (c - 1, o);
        }
        if (b == Decor.Brace) return;
        Decor.Brace = b;
        Editor.TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background);
    }

    public void GoToBrace() { if (Decor.Brace is { } b) { Editor.CaretOffset = b.Item2 + (Editor.CaretOffset == b.Item1 ? 0 : 1); Editor.TextArea.Caret.BringCaretToView(); } }

    public void GoTo(int offset) => SelectRange(offset, 0, true);

    public void SelectRange(int start, int length, bool focus)
    {
        start = Math.Clamp(start, 0, Doc.Text.TextLength); length = Math.Clamp(length, 0, Doc.Text.TextLength - start);
        if (_folds != null) foreach (var f in _folds.GetFoldingsContaining(start)) if (f.StartOffset < start) f.IsFolded = false;
        Editor.Select(start, length);
        Editor.TextArea.Caret.Offset = start + length;
        if (length > 0) Editor.Select(start, length);
        var line = Doc.Text.GetLineByOffset(start);
        var tv = Editor.TextArea.TextView;
        if (tv.ActualHeight > 0)
        {
            double y = tv.GetVisualTopByDocumentLine(line.LineNumber), top = Editor.VerticalOffset, h = tv.ActualHeight;
            if (y < top + 10 || y > top + h - 50) Editor.ScrollToVerticalOffset(Math.Max(0, y - h / 3));
            Editor.TextArea.Caret.BringCaretToView();
        }
        else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Editor.ScrollToLine(Math.Min(line.LineNumber, Doc.Text.LineCount)));
        if (focus) Keyboard.Focus(Editor.TextArea);
    }

    // ---- Bookmarks ----
    void AddMark(int line) { var a = Doc.Text.CreateAnchor(Doc.Text.GetLineByNumber(line).Offset); a.MovementType = AnchorMovementType.BeforeInsertion; Marks.Marks.Add(a); }
    public List<int> BookmarkLines => Marks.Marks.Where(m => !m.IsDeleted).Select(m => m.Line).Distinct().Order().ToList();

    public void ToggleBookmark(int line)
    {
        bool had = BookmarkLines.Contains(line);
        Marks.Marks.RemoveAll(m => m.IsDeleted || m.Line == line);
        if (!had) AddMark(line);
        Marks.InvalidateVisual();
    }

    public void NextBookmark(int dir)
    {
        var l = BookmarkLines;
        if (l.Count == 0) return;
        int cur = Editor.TextArea.Caret.Line;
        int t = dir > 0 ? l.Where(x => x > cur).DefaultIfEmpty(l[0]).First() : l.Where(x => x < cur).DefaultIfEmpty(l[^1]).Last();
        GoTo(Doc.Text.GetLineByNumber(t).Offset);
    }
    public void ClearBookmarks() { Marks.Marks.Clear(); Marks.InvalidateVisual(); }

    // ---- Line commands ----
    (int First, int Last) SelectedLines()
    {
        var d = Doc.Text;
        int s = Editor.SelectionStart, e = s + Editor.SelectionLength;
        int a = d.GetLineByOffset(s).LineNumber, b = d.GetLineByOffset(e).LineNumber;
        if (b > a && d.GetLineByNumber(b).Offset == e) b--; // the caret at the start of the next line does not include that line
        return (a, b);
    }

    /// <summary>Runs a line operation on the selected lines, or on the whole file when <paramref name="whole"/> and nothing is selected.</summary>
    public void Lines(Func<IEnumerable<string>, IEnumerable<string>> op, bool whole)
    {
        var d = Doc.Text;
        var (a, b) = whole && Editor.SelectionLength == 0 ? (1, d.LineCount) : SelectedLines();
        bool last = b == d.LineCount && b > a && d.GetLineByNumber(b).Length == 0; // keep the final line break in place
        if (last) b--;
        int start = d.GetLineByNumber(a).Offset, end = d.GetLineByNumber(b).EndOffset;
        var lines = Enumerable.Range(a, b - a + 1).Select(i => d.GetText(d.GetLineByNumber(i))).ToList();
        var nl = d.GetLineByNumber(a).DelimiterLength > 0 ? d.GetText(d.GetLineByNumber(a).EndOffset, d.GetLineByNumber(a).DelimiterLength) : Environment.NewLine;
        var text = string.Join(nl, op(lines));
        if (text == d.GetText(start, end - start)) return;
        bool sel = Editor.SelectionLength > 0;
        int col = Editor.TextArea.Caret.Column;
        d.Replace(start, end - start, text);
        if (sel) Editor.Select(start, text.Length);
        else if (!whole) { var l = d.GetLineByNumber(a); Editor.CaretOffset = Math.Min(l.Offset + col - 1, l.EndOffset); }
    }

    public void ToggleComment()
    {
        var l = Doc.Language;
        if (l.LineComment is { } c) Lines(x => TextOps.ToggleComment(x, c, null), false);
        else if (l.BlockOpen != null) Lines(x => TextOps.ToggleComment(x, l.BlockOpen, l.BlockClose), false);
    }

    public void DuplicateLine()
    {
        var d = Doc.Text;
        if (Editor.SelectionLength > 0 && EditBlock(x => x + x)) return; // a block is repeated to its right
        if (Editor.SelectionLength > 0) { int s = Editor.SelectionStart, n = Editor.SelectionLength; d.Insert(s + n, d.GetText(s, n)); Editor.Select(s + n, n); return; }
        var line = d.GetLineByOffset(Editor.CaretOffset);
        int col = Editor.CaretOffset - line.Offset;
        var nl = line.DelimiterLength > 0 ? d.GetText(line.EndOffset, line.DelimiterLength) : NewLine();
        d.Insert(line.EndOffset, nl + d.GetText(line));
        Editor.CaretOffset = line.NextLine!.Offset + col;
    }

    string NewLine() => Doc.Text.LineCount > 1 ? Doc.Text.GetText(Doc.Text.GetLineByNumber(1).EndOffset, Doc.Text.GetLineByNumber(1).DelimiterLength) : Environment.NewLine;

    public void DeleteLine()
    {
        var d = Doc.Text;
        var (a, b) = SelectedLines();
        int s = d.GetLineByNumber(a).Offset; var last = d.GetLineByNumber(b); int e = last.EndOffset + last.DelimiterLength;
        if (last.DelimiterLength == 0 && a > 1) s = d.GetLineByNumber(a - 1).EndOffset;
        Editor.Select(s, 0);
        d.Remove(s, e - s);
    }

    public void MoveLines(int dir)
    {
        var d = Doc.Text;
        var (a, b) = SelectedLines();
        if (dir < 0 ? a == 1 : b == d.LineCount) return;
        int other = dir < 0 ? a - 1 : b + 1, top = Math.Min(a, other), bottom = Math.Max(b, other);
        int selStart = Editor.SelectionStart, selLen = Editor.SelectionLength, blockStart = d.GetLineByNumber(a).Offset;
        var l = Enumerable.Range(top, bottom - top + 1).Select(i => d.GetText(d.GetLineByNumber(i))).ToList();
        var delims = Enumerable.Range(top, bottom - top).Select(i => d.GetText(d.GetLineByNumber(i).EndOffset, d.GetLineByNumber(i).DelimiterLength)).ToList();
        if (dir < 0) { l.Add(l[0]); l.RemoveAt(0); } else { l.Insert(0, l[^1]); l.RemoveAt(l.Count - 1); }
        int s = d.GetLineByNumber(top).Offset, e = d.GetLineByNumber(bottom).EndOffset;
        d.Replace(s, e - s, string.Concat(l.Select((x, i) => x + (i < delims.Count ? delims[i] : ""))));
        int now = d.GetLineByNumber(a + dir).Offset;
        Editor.Select(now + selStart - blockStart, selLen);
        Editor.TextArea.Caret.Offset = now + selStart - blockStart + selLen;
        if (selLen > 0) Editor.Select(now + selStart - blockStart, selLen);
        Editor.TextArea.Caret.BringCaretToView();
    }

    public void ChangeSelection(Func<string, string> f)
    {
        int s = Editor.SelectionStart, n = Editor.SelectionLength;
        if (n == 0) return;
        if (EditBlock(f)) return;
        var t = f(Doc.Text.GetText(s, n));
        Doc.Text.Replace(s, n, t);
        Editor.Select(s, t.Length);
    }

    public void ConvertEol(string eol) => Doc.SetText(TextFile.ConvertEol(Doc.Text.Text, eol));
    public void FoldAll(bool fold) { if (_folds != null) foreach (var f in _folds.AllFoldings) f.IsFolded = fold; }

    static readonly Dictionary<string, string> Pairs = new() { ["("] = ")", ["["] = "]", ["{"] = "}", ["\""] = "\"" };

    /// <summary>With text selected, typing a bracket or quote wraps the selection instead of replacing it.</summary>
    void AutoPair(object s, TextCompositionEventArgs e)
    {
        if (Editor.TextArea.Selection is not RectangleSelection && Editor.SelectionLength > 0 && e.Text != null && Pairs.TryGetValue(e.Text, out var close))
        {
            int st = Editor.SelectionStart, n = Editor.SelectionLength;
            Doc.Text.Replace(st, n, e.Text + Doc.Text.GetText(st, n) + close);
            Editor.Select(st + 1, n);
            e.Handled = true;
        }
    }
}

public sealed class JsonItem(JsonNode node, string text, HashSet<JsonNode>? only) : TreeItem
{
    public JsonNode Node => node;
    string? _id;
    public override string Id => _id ??= node.Path;
    public override bool HasChildren => node.Children.Count > 0;
    public override IEnumerable<TreeItem> Children => node.Children.Where(c => only == null || only.Contains(c)).Select(c => (TreeItem)new JsonItem(c, text, only));

    public static string Decode(string text, JsonNode n)
    {
        var raw = text[n.ValueStart..n.End];
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(raw) ?? ""; } catch (System.Text.Json.JsonException) { return raw.Trim('"'); }
    }

    /// <summary>Nodes whose key or value contains the text, with their ancestors. Stops at 2,000 hits.</summary>
    public static HashSet<JsonNode> Search(JsonNode root, string text, string find)
    {
        var keep = new HashSet<JsonNode> { root };
        var todo = new Stack<JsonNode>([root]);
        int hits = 0;
        while (todo.Count > 0 && hits < 2000)
        {
            var n = todo.Pop();
            bool hit = n.Key?.Contains(find, StringComparison.OrdinalIgnoreCase) == true
                || !n.IsContainer && text.AsSpan(n.ValueStart, n.End - n.ValueStart).Contains(find, StringComparison.OrdinalIgnoreCase);
            if (hit) { hits++; for (var p = n; p != null && keep.Add(p); p = p.Parent) { } }
            foreach (var c in n.Children) todo.Push(c);
        }
        return keep;
    }

    public override FrameworkElement Render()
    {
        var p = new DockPanel();
        var key = new TextBlock { Text = node.Label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 }.Res(TextBlock.ForegroundProperty, node.Key != null ? "SynKey" : "FgDim");
        key.Code();
        p.Children.Add(key.Dock(Dock.Left));
        string val, color;
        if (node.IsContainer)
        {
            int n = node.Children.Count;
            val = node.Kind == JsonKind.Array ? $"[ {n:N0} ]" : $"{{ {n:N0} }}"; color = "LineNo";
        }
        else
        {
            int len = Math.Min(node.End - node.ValueStart, 200);
            val = text.Substring(node.ValueStart, len);
            color = node.Kind switch { JsonKind.String => "SynStr", JsonKind.Number => "SynNum", _ => "SynKw" };
        }
        var v = new TextBlock { Text = val, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis }.Res(TextBlock.ForegroundProperty, color);
        v.Code();
        p.Children.Add(v);
        return p;
    }
}

public sealed class XmlItem(XmlNode node, string text, HashSet<XmlNode>? only) : TreeItem
{
    public XmlNode Node => node;
    string? _id;
    public override string Id => _id ??= node.Id;
    public override bool HasChildren => node.Children.Count > 0;
    public override IEnumerable<TreeItem> Children => node.Children.Where(c => only == null || only.Contains(c)).Select(c => (TreeItem)new XmlItem(c, text, only));

    public static string Decode(string text, XmlNode n)
    {
        var raw = text[n.ValueStart..n.ValueEnd];
        return n.IsCData ? raw : System.Net.WebUtility.HtmlDecode(raw);
    }

    /// <summary>Nodes whose name or value contains the text, with their ancestors. Stops at 2,000 hits.</summary>
    public static HashSet<XmlNode> Search(XmlNode root, string text, string find)
    {
        var keep = new HashSet<XmlNode> { root };
        var todo = new Stack<XmlNode>([root]);
        int hits = 0;
        while (todo.Count > 0 && hits < 2000)
        {
            var n = todo.Pop();
            bool hit = n.Name.Contains(find, StringComparison.OrdinalIgnoreCase)
                || n.HasValue && text.AsSpan(n.ValueStart, n.ValueEnd - n.ValueStart).Contains(find, StringComparison.OrdinalIgnoreCase);
            if (hit) { hits++; for (var p = n; p != null && keep.Add(p); p = p.Parent) { } }
            foreach (var c in n.Children) todo.Push(c);
        }
        return keep;
    }

    public override FrameworkElement Render()
    {
        var p = new DockPanel();
        var name = new TextBlock { Text = node.Label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 }
            .Res(TextBlock.ForegroundProperty, node.Kind switch { XmlKind.Element => "SynKey", XmlKind.Attribute => "SynFn", _ => "FgDim" });
        name.Code();
        p.Children.Add(name.Dock(Dock.Left));
        // The value, or else the attributes, which tell elements with the same name apart
        var (val, color) = node.HasValue ? (OneLine(node.ValueStart, node.ValueEnd), "SynStr")
            : node.AttributesEnd > node.AttributesStart ? (OneLine(node.AttributesStart, node.AttributesEnd), "LineNo")
            : (node.Children.Count > 0 ? $"( {node.Children.Count:N0} )" : "", "LineNo");
        var v = new TextBlock { Text = val, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis }.Res(TextBlock.ForegroundProperty, color);
        v.Code();
        p.Children.Add(v);
        return p;
    }

    string OneLine(int start, int end) => string.Join(' ', text.Substring(start, Math.Min(end - start, 200)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

public sealed class SymbolItem(Symbol s, string id, List<SymbolItem> children) : TreeItem
{
    public Symbol Symbol => s;
    public override string Id => id;
    public override bool HasChildren => children.Count > 0;
    public override IEnumerable<TreeItem> Children => children;

    /// <summary>Nests symbols by indentation, or by heading level in Markdown.</summary>
    public static List<SymbolItem> Build(List<Symbol> list)
    {
        var roots = new List<SymbolItem>();
        var stack = new Stack<(int Level, List<SymbolItem> Kids, string Id)>();
        var seen = new Dictionary<string, int>();
        foreach (var x in list)
        {
            while (stack.Count > 0 && stack.Peek().Level >= x.Level) stack.Pop();
            var id = (stack.Count > 0 ? stack.Peek().Id : "") + "/" + x.Kind + ":" + x.Name;
            seen[id] = seen.GetValueOrDefault(id) + 1;
            if (seen[id] > 1) id += "#" + seen[id];
            var kids = new List<SymbolItem>();
            (stack.Count > 0 ? stack.Peek().Kids : roots).Add(new(x, id, kids));
            stack.Push((x.Level, kids, id));
        }
        return roots;
    }

    public override FrameworkElement Render()
    {
        var (letter, color) = s.Kind switch
        {
            "function" => ("f", "SynFn"), "class" or "interface" or "type" => (s.Kind[..1].ToUpperInvariant(), "SynType"), "impl" => ("I", "SynKw"),
            "table" => ("T", "SynKey"), "view" => ("V", "SynKey"), "index" => ("i", "SynNum"), "heading" => ("#", "SynKw"), "label" => (":", "SynStr"), _ => ("•", "SynKey")
        };
        var badge = new TextBlock { Text = letter, Width = 16, FontSize = 12, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.ForegroundProperty, color).Tip(s.Kind);
        return new DockPanel { Children = { badge.Dock(Dock.Left), Ui.Text(s.Name) } };
    }
}
