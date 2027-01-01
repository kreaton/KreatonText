using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>Window layout. Commands are in MainWindow.Commands.cs, files and session in MainWindow.Files.cs.</summary>
public sealed partial class MainWindow : Window
{
    readonly Store _store;
    readonly Settings _s;
    readonly bool _keepSession;
    readonly List<Doc> _docs = new();
    Doc? _active;

    readonly Grid _host = new();
    readonly TabStrip _tabs = new();
    readonly Stack _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _pos, _eol, _enc, _lang, _indent;
    readonly TextBlock _sel = Ui.Text("", "dim");
    readonly FlatTree _explorer = new(), _structure = new();
    readonly TextBlock _sideTitle = Ui.Text("Files", "title");
    readonly Stack _sideTools = new() { Orientation = Orientation.Horizontal };
    readonly Grid _sideBody = new();
    readonly Border _side, _bottom;
    readonly Grid _main;
    readonly ToggleButton _btnFiles, _btnStructure, _btnSearch;
    readonly FilesSearch _search = new();
    readonly Palette _palette = new();
    readonly Icon _maxIcon = new("max", 12);
    readonly Grid _root;
    Button _maxButton = null!;
    readonly Stack _sideEmpty;
    string _panel = "";
    double _bottomHeight = 240;

    public MainWindow(Store store, Settings settings, bool keepSession)
    {
        _store = store; _s = settings; _keepSession = keepSession;
        App.SetTheme(_s.Theme);
        Title = "Kreaton Text";
        MinWidth = 560; MinHeight = 360;
        Width = Math.Max(MinWidth, _s.WindowWidth); Height = Math.Max(MinHeight, _s.WindowHeight);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (_s.Maximized) WindowState = WindowState.Maximized;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/KreatonText;component/Assets/KreatonText.ico"));
        UseLayoutRounding = true; SnapsToDevicePixels = true; FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        this.Res(BackgroundProperty, "Frame").Res(ForegroundProperty, "Fg").Res(FontFamilyProperty, "UiFont");
        // Our own title bar inside a normal window: shadow, rounded corners, snapping and animations stay native.
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = default, UseAeroCaptionButtons = false });

        BuildCommands();

        Button Status(string tip, Func<IEnumerable<Control>>? menu = null, Action? click = null)
        {
            var b = new Button { Focusable = false }.Cls("tool", "status").Tip(tip);
            b.Click += (_, _) =>
            {
                if (click != null) { click(); return; }
                Ui.Popup(menu!(), b, PlacementMode.Top);
            };
            return b;
        }
        _pos = Status("Go to line", click: () => Run("goto"));
        _eol = Status("Line endings", EolMenu); _enc = Status("Encoding", EncodingMenu); _indent = Status("Indentation", IndentMenu); _lang = Status("Language", LanguageMenu);

        // Side panel
        _sideEmpty = new Stack { Spacing = 10, Margin = Ui.Th(16, 24), VerticalAlignment = VerticalAlignment.Top };
        var sideHead = new DockPanel { Height = 38, Margin = new(14, 0, 6, 0) };
        sideHead.Children.Add(_sideTools.Dock(Dock.Right)); sideHead.Children.Add(_sideTitle);
        var sideDock = new DockPanel(); sideDock.Children.Add(sideHead.Dock(Dock.Top)); sideDock.Children.Add(_sideBody);
        _side = new Border { Child = sideDock }.Cls("island");
        _explorer.Picked += (i, dbl) => { if (i is FileNode { IsDir: false } f) OpenFile(f.Path, focus: dbl); };
        _explorer.Menu = ExplorerMenu;
        _structure.Picked += (i, dbl) =>
        {
            if (i is SymbolItem s) _active?.View?.SelectRange(s.Symbol.Offset, s.Symbol.Kind == "heading" ? 0 : s.Symbol.Name.Length, dbl);
            else if (i is JsonItem j) _active?.View?.SelectRange(j.Node.Start, 0, dbl);
            else if (i is XmlItem x) _active?.View?.SelectRange(x.Node.Start, 0, dbl);
        };

        // Editor island
        var editor = new DockPanel();
        editor.Children.Add(_tabs.Dock(Dock.Top)); editor.Children.Add(_host);
        var editorIsland = new Border { Child = editor }.Cls("island");
        _bottom = new Border { Child = _search, Visibility = Visibility.Collapsed }.Cls("island");
        _search.Folder = () => _s.Folder; _search.Docs = () => _docs; _search.Go = GoToHit; _search.Closed += () => ShowSearch(false);

        _main = Ui.MkGrid("*,0,0", "260,6,*");
        _main.ColumnDefinitions[0].Width = new(_s.SidebarWidth); _main.ColumnDefinitions[2].MinWidth = 260; _main.RowDefinitions[0].MinHeight = 120;
        _main.Children.Add(_side.At(0, 0));
        _main.Children.Add(new GridSplitter { ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Width = 4, HorizontalAlignment = HorizontalAlignment.Center }.At(0, 1));
        _main.Children.Add(editorIsland.At(0, 2));
        _main.Children.Add(new GridSplitter { ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Height = 4, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center }.At(1, 0, 3));
        _main.Children.Add(_bottom.At(2, 0, 3));

        // Tool window stripe
        ToggleButton Stripe(string icon, string tip, Action click)
        {
            var b = Ui.Toggle(icon, tip, false, _ => { }).Cls("tool", "stripe");
            b.Click += (_, _) => click();
            return b;
        }
        _btnFiles = Stripe("folder", "Files (Alt+1)", () => TogglePanel("files"));
        _btnStructure = Stripe("structure", "Structure (Alt+7)", () => TogglePanel("structure"));
        _btnSearch = Stripe("searchfiles", "Find in files (Ctrl+Shift+F)", () => ShowSearch(!_bottom.Shown()));
        var gear = Ui.Tool("settings", "Settings (Ctrl+,)", () => Run("settings")); gear.Padding = new(7);
        var stripe = new DockPanel { Width = 42, LastChildFill = false };
        stripe.Children.Add(new Stack { Spacing = 6, Children = { _btnFiles, _btnStructure, _btnSearch }, HorizontalAlignment = HorizontalAlignment.Center, Margin = Ui.Th(0, 2) }.Dock(Dock.Top));
        gear.HorizontalAlignment = HorizontalAlignment.Center;
        stripe.Children.Add(gear.Dock(Dock.Bottom));

        // Status bar
        var status = new DockPanel { Height = 28, Margin = new(12, 0, 8, 0) };
        _sel.FontSize = 12; _sel.Margin = Ui.Th(6, 0);
        status.Children.Add(Ui.Row(0, _sel, _pos, _eol, _enc, _indent, _lang).Dock(Dock.Right));
        status.Children.Add(new ScrollViewer { Content = _crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });

        var root = new DockPanel();
        root.Children.Add(BuildTitleBar().Dock(Dock.Top)); root.Children.Add(status.Dock(Dock.Bottom)); root.Children.Add(stripe.Dock(Dock.Left));
        _main.Margin = new(0, 0, 7, 0);
        root.Children.Add(_main);
        _root = new Grid { Children = { root, _palette } };
        Content = _root;
        _palette.Closed += () => _active?.View?.FocusMain();
        _palette.GoToLine = (l, c) => GoToLine(l, c);

        _tabs.Pick += d => Activate(d); _tabs.CloseTab += d => _ = Close(d); _tabs.New += () => Run("new"); _tabs.Menu = TabMenu;
        _tabs.Moved += (d, i) => { _docs.Remove(d); _docs.Insert(i, d); _tabs.Update(_docs, _active); };

        StateChanged += (_, _) => { _maxIcon.Kind = WindowState == WindowState.Maximized ? "restore" : "max"; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitMaximized); };
        AllowDrop = true;
        PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        PreviewDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) { e.Handled = true; foreach (var f in files) OpenPath(f); } };
        PreviewKeyDown += OnKeys;
        PreviewKeyUp += OnKeyUp;
        PreviewMouseDown += (_, _) => _altUsed |= Ui.Mods.HasFlag(ModifierKeys.Alt);
        SourceInitialized += (_, _) => { Ui.DarkFrame(this); (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(Hook); };
        void Repaint() { Ui.DarkFrame(this); _tabs.Update(_docs, _active); LoadExplorer(); UpdateStructure(); UpdateStatus(); }
        App.ThemeChanged += Repaint;
        Activated += (_, _) => CheckDisk();

        ShowPanel(_s.ShowExplorer ? "files" : "");
        RestoreSession();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => { TryBackup(); if (IsActive) CheckDisk(); }, Dispatcher);
        timer.Start();
        Closed += (_, _) => { timer.Stop(); App.ThemeChanged -= Repaint; foreach (var d in _docs) d.View?.Release(); };
    }

    FrameworkElement BuildTitleBar()
    {
        var bar = new DockPanel { Height = 40 }.Res(Panel.BackgroundProperty, "IconShade");
        // White on the coloured bar, in both themes. The text colours of the theme are left alone, because menus and tooltips use them too.
        static Brush White(byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)); b.Freeze(); return b; }
        bar.Resources["Hover"] = White(0x33); bar.Resources["Press"] = White(0x4D);
        T Click<T>(T c) where T : FrameworkElement { WindowChrome.SetIsHitTestVisibleInChrome(c, true); return c; }
        T OnBar<T>(T c) where T : FrameworkElement { c.SetValue(ForegroundProperty, Brushes.White); return Click(c); }
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/KreatonText;component/Assets/KreatonText.png")), Width = 20, Height = 20, Margin = new(12, 0, 8, 0), IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        bar.Children.Add(logo.Dock(Dock.Left));
        var menu = Click(BuildMenu()); menu.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(menu.Dock(Dock.Left));

        Button Cap(Icon icon, string tip, Action a, params string[] cls)
        {
            var b = OnBar(new Button { Content = icon, Focusable = false }.Cls(["tool", "caption", .. cls]));
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => a();
            return b;
        }
        bar.Children.Add(Cap(new("close", 13), "Close", Close, "closecap").Dock(Dock.Right));
        bar.Children.Add((_maxButton = Cap(_maxIcon, "Maximize", ToggleMaximized)).Dock(Dock.Right));
        bar.Children.Add(Cap(new("min", 12), "Minimize", () => WindowState = WindowState.Minimized).Dock(Dock.Right));

        var theme = OnBar(Ui.Tool("theme", "Switch light and dark", () => Run("theme"))); theme.Margin = new(4, 0, 10, 0);
        bar.Children.Add(theme.Dock(Dock.Right));
        var search = new Button { Focusable = false, Content = Ui.Row(8, new Icon("search", 14), Ui.Text("Search everywhere"), new TextBlock { Text = "Shift Shift", Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center }) }.Cls("tool").Tip("Files and commands (Ctrl+P)");
        search.Click += (_, _) => Run("palette");
        bar.Children.Add(OnBar(search).Dock(Dock.Right));
        bar.Children.Add(new Border { Background = Brushes.Transparent });
        return bar;
    }

    // ---- Native window ----
    void ToggleMaximized() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);

    /// <summary>Windows makes a maximised window slightly larger than the screen. Pad by exactly the part that falls outside.</summary>
    void FitMaximized()
    {
        if (WindowState != WindowState.Maximized) { _root.Margin = default; return; }
        var h = new WindowInteropHelper(this).Handle;
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (h == IntPtr.Zero || !GetWindowRect(h, out var w) || !GetMonitorInfo(MonitorFromWindow(h, 2), ref mi)) return;
        var d = VisualTreeHelper.GetDpi(this);
        _root.Margin = new(Math.Max(0, mi.Work.L - w.L) / d.DpiScaleX, Math.Max(0, mi.Work.T - w.T) / d.DpiScaleY, Math.Max(0, w.R - mi.Work.R) / d.DpiScaleX, Math.Max(0, w.B - mi.Work.B) / d.DpiScaleY);
    }

    /// <summary>
    /// Tells Windows where the maximise button is, so that Windows 11 shows its snap layouts there.
    /// Windows then handles the mouse over the button, so hover and click are done here too.
    /// </summary>
    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int HitTest = 0x84, NcMove = 0xA0, NcDown = 0xA1, NcUp = 0xA2, NcLeave = 0x2A2, MaxButton = 9;
        switch (msg)
        {
            case HitTest when Environment.OSVersion.Version.Build >= 22000 && _maxButton.IsVisible && OverMax(lParam): handled = true; return MaxButton;
            case NcMove: Look.SetHot(_maxButton, wParam == MaxButton); break;
            case NcLeave: Look.SetHot(_maxButton, false); break;
            case NcDown when wParam == MaxButton: handled = true; break;
            case NcUp when wParam == MaxButton: handled = true; ToggleMaximized(); break;
        }
        return IntPtr.Zero;

        bool OverMax(IntPtr l)
        {
            int v = unchecked((int)(long)l);
            var p = _maxButton.PointFromScreen(new((short)(v & 0xFFFF), (short)(v >> 16)));
            return new Rect(_maxButton.RenderSize).Contains(p);
        }
    }

    // ---- Tool windows ----
    void TogglePanel(string p) => ShowPanel(_panel == p ? "" : p);

    void ShowPanel(string p)
    {
        if (_panel != "" && p == "") _s.SidebarWidth = Math.Max(160, _main.ColumnDefinitions[0].ActualWidth > 0 ? _main.ColumnDefinitions[0].ActualWidth : _s.SidebarWidth);
        bool was = _panel != "";
        _panel = p;
        _btnFiles.IsChecked = p == "files"; _btnStructure.IsChecked = p == "structure";
        _side.Show(p != "");
        _main.ColumnDefinitions[0].MinWidth = p == "" ? 0 : 160;
        if (p == "" || !was) _main.ColumnDefinitions[0].Width = new(p == "" ? 0 : _s.SidebarWidth);
        _main.ColumnDefinitions[1].Width = new(p == "" ? 0 : 6);
        _s.ShowExplorer = p == "files";
        _sideTools.Children.Clear();
        if (p == "files")
        {
            _sideTitle.Text = _s.Folder == null ? "Files" : Path.GetFileName(_s.Folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : _s.Folder;
            _sideTools.Children.Add(Ui.Tool("folder", "Open folder", () => Run("openfolder")));
            if (_s.Folder != null) { _sideTools.Children.Add(Ui.Tool("refresh", "Refresh", LoadExplorer)); _sideTools.Children.Add(Ui.Tool("collapse", "Collapse all", _explorer.CollapseAll)); }
            LoadExplorer();
        }
        else if (p == "structure")
        {
            _sideTitle.Text = "Structure";
            _sideTools.Children.Add(Ui.Tool("expand", "Expand all", () => _structure.ExpandAll()));
            _sideTools.Children.Add(Ui.Tool("collapse", "Collapse all", _structure.CollapseAll));
            UpdateStructure();
        }
    }

    void Empty(string text, string? button = null, Action? run = null)
    {
        _sideEmpty.Children.Clear();
        _sideEmpty.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }.Cls("dim"));
        if (button != null) { var b = new Button { Content = button, HorizontalAlignment = HorizontalAlignment.Center }.Cls("dlg"); b.Click += (_, _) => run!(); _sideEmpty.Children.Add(b); }
        SideShow(_sideEmpty);
    }

    void SideShow(UIElement c) { if (_sideBody.Children.Count == 1 && _sideBody.Children[0] == c) return; _sideBody.Children.Clear(); _sideBody.Children.Add(c); }

    void LoadExplorer()
    {
        if (_panel != "files") return;
        if (_s.Folder == null || !Directory.Exists(_s.Folder)) { Empty("Open a folder to browse its files here.", "Open folder", () => Run("openfolder")); return; }
        SideShow(_explorer);
        _explorer.SetRoots(FileNode.List(_s.Folder));
    }

    void UpdateStructure()
    {
        if (_panel != "structure") return;
        var info = _active?.View?.Info;
        if (info?.Json?.Root is { } r) { SideShow(_structure); _structure.OpenId("$"); _structure.SetRoots([new JsonItem(r, info.Text, null)]); }
        else if (info?.Xml?.Root is { } x) { SideShow(_structure); _structure.OpenId("$"); _structure.SetRoots([new XmlItem(x, info.Text, null)]); }
        else if (info?.Symbols.Count > 0) { SideShow(_structure); _structure.SetRoots(SymbolItem.Build(info.Symbols), true); }
        else Empty(_active == null ? "No file is open." : $"No structure found in this {_active.Language.Name} file.");
    }

    void ShowSearch(bool on)
    {
        if (_bottom.Shown() && _main.RowDefinitions[2].ActualHeight > 60) _bottomHeight = _main.RowDefinitions[2].ActualHeight;
        _bottom.Show(on); _btnSearch.IsChecked = on;
        _main.RowDefinitions[1].Height = new(on ? 6 : 0);
        _main.RowDefinitions[2].MinHeight = on ? 100 : 0; _main.RowDefinitions[2].Height = new(on ? _bottomHeight : 0);
        if (on) _search.Open(_active?.View?.Editor.SelectedText is { Length: < 200 } t && !t.Contains('\n') ? t : null); else _active?.View?.FocusMain();
    }

    // ---- Status bar ----
    void UpdateStatus()
    {
        var d = _active; var v = d?.View;
        foreach (var b in new[] { _pos, _eol, _enc, _indent, _lang }) b.Show(d != null);
        _crumbs.Children.Clear(); _sel.Text = "";
        if (d == null || v == null) return;
        var node = d.Language.IsJson() ? v.CurrentNode : null;
        if (d.Mode == ViewMode.Rich && v.Grid?.Active is { } cell) _pos.Content = $"Row {cell.Row + (v.Grid.HasHeader ? 0 : 1):N0}, column {cell.Col + 1}";
        else
        {
            var c = v.Editor.TextArea.Caret;
            _pos.Content = $"{c.Line}:{c.Column}";
            int n = v.Editor.SelectionLength;
            if (v.Block is { } bl) _sel.Text = $"Block: {bl.Lines:N0} lines × {bl.Columns:N0} columns";
            else if (_columnMode && n == 0) _sel.Text = "Column mode";
            else if (n > 0) { int lines = Math.Abs(v.Editor.TextArea.Selection.EndPosition.Line - v.Editor.TextArea.Selection.StartPosition.Line) + 1; _sel.Text = $"{n:N0} selected" + (lines > 1 ? $", {lines:N0} lines" : ""); }
        }
        _eol.Content = v.Info?.Eol is { Length: > 0 } e ? e : _s.NewFileEol;
        _enc.Content = d.Encoding.Name;
        _indent.Content = v.Editor.Options.ConvertTabsToSpaces ? $"{_s.TabSize} spaces" : "Tab";
        _lang.Content = d.Language.Name;

        void Crumb(string text, Action? click)
        {
            if (_crumbs.Children.Count > 0) _crumbs.Children.Add(new Icon("chevron-right", 9) { Margin = Ui.Th(1, 0) }.Res(Views.Icon.ForegroundProperty, "LineNo"));
            var b = new Button { Content = text.Length > 40 ? text[..40] + "…" : text, Focusable = false, IsHitTestVisible = click != null, Padding = Ui.Th(5, 3) }.Cls("tool", "status");
            if (click != null) b.Click += (_, _) => click();
            _crumbs.Children.Add(b);
        }
        if (node != null)
        {
            var chain = new List<JsonNode>(); for (var n = node; n != null; n = n.Parent) chain.Insert(0, n);
            Crumb(d.Title, null);
            foreach (var n in chain.Skip(1)) Crumb(n.Label, () => { if (d.Mode == ViewMode.Rich) return; v.GoTo(n.Start); });
        }
        else if (d.Language.IsXml() && v.CurrentXml is { } xml)
        {
            var chain = new List<XmlNode>(); for (var n = xml; n != null; n = n.Parent) chain.Insert(0, n);
            Crumb(d.Title, null);
            foreach (var n in chain) Crumb(n.PathSegment, () => { if (d.Mode == ViewMode.Rich) return; v.GoTo(n.Start); });
        }
        else if (d.Path != null)
        {
            var rel = _s.Folder != null && Folders.IsUnder(d.Path, _s.Folder) ? Path.GetRelativePath(Path.GetDirectoryName(_s.Folder) ?? _s.Folder, d.Path) : d.Path;
            foreach (var p in rel.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).TakeLast(6)) Crumb(p, null);
        }
        else Crumb(d.Title, null);
    }

    void UpdateTitle() => Title = _active == null ? "Kreaton Text" : (_active.IsDirty ? "● " : "") + _active.Title + " – Kreaton Text";
}

/// <summary>File tabs: click, middle-click to close, drag to reorder, wheel to scroll.</summary>
public sealed class TabStrip : UserControl
{
    readonly Stack _row = new() { Orientation = Orientation.Horizontal };
    readonly ScrollViewer _scroll;
    readonly Button _all;
    Doc? _drag; Point _from; bool _moving;
    IReadOnlyList<Doc> _docs = [];
    public event Action<Doc>? Pick; public event Action<Doc>? CloseTab; public event Action? New; public event Action<Doc, int>? Moved;
    public Func<Doc, IEnumerable<Control>>? Menu { get; set; }

    public TabStrip()
    {
        _scroll = new ScrollViewer { Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _scroll.PreviewMouseWheel += (_, e) => { _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta); e.Handled = true; };
        _all = Ui.Tool("chevron-down", "All tabs", ShowAll);
        var add = Ui.Tool("plus", "New file (Ctrl+N)", () => New?.Invoke());
        var dock = new DockPanel { Height = 38 };
        dock.Children.Add(Ui.Row(2, add, _all).Dock(Dock.Right)); dock.Children.Add(_scroll);
        Content = new Border { BorderThickness = new(0, 0, 0, 1), Padding = new(4, 0, 6, 0), Child = dock }.Res(Border.BorderBrushProperty, "Line");
    }

    void ShowAll()
    {
        Ui.Popup(_docs.Select(d => Ui.Item((d.IsDirty ? "● " : "") + d.Title, () => Pick?.Invoke(d))), _all, PlacementMode.Bottom);
    }

    public void Update(IReadOnlyList<Doc> docs, Doc? active)
    {
        _docs = docs;
        _row.Children.Clear();
        FrameworkElement? cur = null;
        foreach (var d in docs) { var t = Tab(d, d == active); _row.Children.Add(t); if (d == active) cur = t; }
        if (cur != null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => cur.BringIntoView());
    }

    FrameworkElement Tab(Doc d, bool active)
    {
        var name = Ui.Text(d.Title, active ? null : "dim"); name.MaxWidth = 220;
        var x = Ui.Tool("close", "Close (Ctrl+W)", () => CloseTab?.Invoke(d)); x.Padding = new(3); ((Icon)x.Content!).Width = ((Icon)x.Content).Height = 11;
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new(4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }.Res(Border.BackgroundProperty, "Accent");
        var end = new Grid { Width = 18, Height = 18, Children = { x, dot } };
        var body = new DockPanel { Margin = new(10, 0, 6, 0) };
        body.Children.Add(Ui.Badge(d.Language).Dock(Dock.Left)); body.Children.Add(end.Dock(Dock.Right)); name.Margin = new(7, 0, 6, 0); body.Children.Add(name);
        var line = new Border { Height = 3, CornerRadius = new(2), VerticalAlignment = VerticalAlignment.Bottom, Margin = Ui.Th(6, 0), Visibility = active ? Visibility.Visible : Visibility.Hidden }.Res(Border.BackgroundProperty, "AccentFill");
        var tab = new Border { Background = Brushes.Transparent, CornerRadius = new(6, 6, 0, 0), Child = new Grid { Children = { body, line } } }.Tip(d.Path ?? "Not saved to a file yet");
        // The close button shows on the active tab and on hover. Otherwise a dot marks unsaved changes.
        void Marks(bool over) { x.Show(over || active && !d.IsDirty); dot.Show(d.IsDirty && !over); tab.Background = over && !active ? Ui.Brush("Hover") : Brushes.Transparent; }
        Marks(false);
        tab.MouseEnter += (_, _) => Marks(true); tab.MouseLeave += (_, _) => Marks(false);
        tab.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) { CloseTab?.Invoke(d); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.Left) { _drag = d; _from = e.GetPosition(_row); _moving = false; if (!active) Pick?.Invoke(d); e.Handled = true; }
        };
        tab.MouseRightButtonUp += (_, e) => { Ui.Popup(Menu?.Invoke(d) ?? [], _row); e.Handled = true; };
        return tab;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_drag == null || e.LeftButton != MouseButtonState.Pressed) { _drag = null; return; }
        var p = e.GetPosition(_row);
        if (!_moving && Math.Abs(p.X - _from.X) < 12) return;
        _moving = true;
        int from = _docs.ToList().IndexOf(_drag);
        if (from < 0 || from >= _row.Children.Count) return;
        for (int i = 0; i < _row.Children.Count; i++)
        {
            var t = (FrameworkElement)_row.Children[i]; double x = t.TranslatePoint(new(0, 0), _row).X, right = x + t.ActualWidth;
            if (i == from || p.X < x || p.X > right) continue;
            if (i > from ? p.X > (x + right) / 2 : p.X < (x + right) / 2) Moved?.Invoke(_drag, i);
            break;
        }
    }
    protected override void OnPreviewMouseUp(MouseButtonEventArgs e) { base.OnPreviewMouseUp(e); _drag = null; }
}

public sealed class FileNode(string path, bool dir) : TreeItem
{
    public string Path => path;
    public bool IsDir => dir;
    public override string Id => path;
    public override bool HasChildren => dir;
    public override IEnumerable<TreeItem> Children => List(path);

    public static List<FileNode> List(string dir)
    {
        try
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
            return Directory.EnumerateDirectories(dir, "*", opt).Order(StringComparer.OrdinalIgnoreCase).Select(d => new FileNode(d, true))
                .Concat(Directory.EnumerateFiles(dir, "*", opt).Order(StringComparer.OrdinalIgnoreCase).Select(f => new FileNode(f, false))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    public override FrameworkElement Render()
    {
        FrameworkElement icon = dir ? new Icon("folder", 15) { Margin = new(2, 0, 3, 0) }.Res(Views.Icon.ForegroundProperty, "FgDim") : Ui.Badge(Languages.ForFile(path));
        return Ui.Row(7, icon, Ui.Text(System.IO.Path.GetFileName(path)));
    }
}
