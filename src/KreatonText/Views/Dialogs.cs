using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>Whole-number box. Arrow keys and the mouse wheel change the value.</summary>
public sealed class NumberBox : TextBox
{
    public long Min { get; init; } = long.MinValue;
    public long Max { get; init; } = long.MaxValue;
    long _value;
    public event Action<long>? Changed;
    public NumberBox(long value) { this.Res(StyleProperty, typeof(TextBox)); _value = value; Text = value.ToString(CultureInfo.InvariantCulture); Width = 90; HorizontalAlignment = HorizontalAlignment.Left; }
    public long Value { get => _value; set { value = Math.Clamp(value, Min, Max); if (value == _value) return; _value = value; if (!long.TryParse(Text, out var t) || t != value) { Text = value.ToString(CultureInfo.InvariantCulture); CaretIndex = Text.Length; } Changed?.Invoke(value); } }
    protected override void OnTextChanged(TextChangedEventArgs e) { base.OnTextChanged(e); if (long.TryParse(Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && v >= Min && v <= Max) Value = v; }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); Text = _value.ToString(CultureInfo.InvariantCulture); }
    protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key is Key.Up or Key.Down) { Value += e.Key == Key.Up ? 1 : -1; e.Handled = true; } base.OnPreviewKeyDown(e); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { if (IsKeyboardFocused) { Value += Math.Sign(e.Delta); e.Handled = true; } base.OnMouseWheel(e); }
    void Res(DependencyProperty p, object key) => SetResourceReference(p, key);
}

public static class Dialogs
{
    internal static Window Make(Window owner, string title, FrameworkElement body, double width)
    {
        var w = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body, FontFamily = owner.FontFamily, FontSize = 13, UseLayoutRounding = true
        };
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
        w.Res(Control.BackgroundProperty, "Frame").Res(Control.ForegroundProperty, "Fg");
        w.SourceInitialized += (_, _) => Ui.DarkFrame(w);
        void Theme() => Ui.DarkFrame(w);
        App.ThemeChanged += Theme; w.Closed += (_, _) => App.ThemeChanged -= Theme;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
        return w;
    }

    /// <summary>Returns the index of the chosen button, or -1 when closed. The first button is the default one.</summary>
    public static Task<int> Ask(Window owner, string title, string text, params string[] buttons)
    {
        int result = -1;
        var row = new Stack { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var w = Make(owner, title, new Stack { Margin = new(20), Spacing = 18, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 }, row } }, 470);
        for (int i = 0; i < buttons.Length; i++)
        {
            int k = i;
            var b = new Button { Content = buttons[i], IsDefault = i == 0 };
            if (i == 0) b.Cls("dlg", "primary"); else b.Cls("dlg");
            b.Click += (_, _) => { result = k; w.Close(); };
            row.Children.Add(b);
        }
        w.ContentRendered += (_, _) => (row.Children[0] as Button)?.Focus();
        w.ShowDialog();
        return Task.FromResult(result);
    }

    public static void SettingsWindow(Window owner, Settings s, Action apply)
    {
        var g = Ui.MkGrid("", "170,*"); g.Margin = new(20, 14, 20, 20);
        void Add(string? label, FrameworkElement c)
        {
            int r = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            if (c.Margin == default) c.Margin = Ui.Th(0, 5);
            if (label != null) g.Children.Add(Ui.Text(label).At(r, 0));
            g.Children.Add(label == null ? c.At(r, 0, 2) : c.At(r, 1));
        }
        void Head(string t) { var x = Ui.Text(t, "title"); x.Margin = new(0, g.RowDefinitions.Count == 0 ? 0 : 12, 0, 6); Add(null, x); }
        void Check(string t, bool v, Action<bool> set) { var c = new CheckBox { Content = t, IsChecked = v }; c.Click += (_, _) => { set(c.IsChecked == true); apply(); }; Add(null, c); }
        ComboBox Combo(IEnumerable<string> items, string val, Action<string> set) { var c = new ComboBox { ItemsSource = items.ToList(), SelectedItem = val, MinWidth = 220, MaxDropDownHeight = 320 }; c.SelectionChanged += (_, _) => { if (c.SelectedItem is string t) { set(t); apply(); } }; return c; }
        NumberBox Num(long v, long min, long max, Action<long> set) { var n = new NumberBox(v) { Min = min, Max = max }; n.Changed += x => { set(x); apply(); }; return n; }

        Head("Appearance");
        Add("Theme", Combo(["Dark", "Light", "System"], s.Theme, v => s.Theme = v));
        Add("Editor font", Combo(Fonts.SystemFontFamilies.Select(f => f.Source).Append("JetBrains Mono").Distinct().Order(), s.FontFamily, v => s.FontFamily = v));
        Add("Font size", Num((long)s.FontSize, 6, 72, v => s.FontSize = v));
        Head("Editing");
        Add("Tab size", Num(s.TabSize, 1, 16, v => s.TabSize = (int)v));
        Add("Line endings in new files", Combo(["CRLF", "LF"], s.NewFileEol, v => s.NewFileEol = v));
        Check("Insert spaces when pressing Tab", s.InsertSpaces, v => s.InsertSpaces = v);
        Check("Wrap long lines", s.WordWrap, v => s.WordWrap = v);
        Check("Show spaces, tabs and line ends", s.ShowWhitespace, v => s.ShowWhitespace = v);
        Check("Show indent guides", s.ShowIndentGuides, v => s.ShowIndentGuides = v);
        Check("Highlight other occurrences of the selected word", s.HighlightOccurrences, v => s.HighlightOccurrences = v);
        Head("Files");
        Check("Open JSON with the structure view", s.JsonStructure, v => s.JsonStructure = v);
        Check("Open XML with the structure view", s.XmlStructure, v => s.XmlStructure = v);
        Check("Open CSV as a table", s.CsvGrid, v => s.CsvGrid = v);
        Check("Reopen files and keep unsaved text when closing the app", s.RestoreSession, v => s.RestoreSession = v);
        Make(owner, "Settings", g, 470).ShowDialog();
    }

    /// <summary>Asks for a text or a number sequence. Returns a function from row index to the text for that row.</summary>
    public static Func<int, string>? ColumnEditor(Window owner, int rows)
    {
        var useText = new RadioButton { Content = "Text", IsChecked = true, GroupName = "col", VerticalAlignment = VerticalAlignment.Center };
        var useNum = new RadioButton { Content = "Numbers", GroupName = "col" };
        var text = new TextBox().Hint("Text to insert on every line");
        NumberBox start = new(1), step = new(1), repeat = new(1) { Min = 1, Max = 1_000_000 };
        var zeros = new CheckBox { Content = "Leading zeros" };
        var hex = new CheckBox { Content = "Hexadecimal" };
        var g = Ui.MkGrid("Auto,Auto,Auto,Auto,Auto,Auto", "130,*");
        FrameworkElement[] num = [start, step, repeat, zeros, hex];
        g.Children.Add(useText.At(0, 0)); g.Children.Add(text.At(0, 1)); g.Children.Add(useNum.At(1, 0));
        g.Children.Add(Ui.Text("Start at").At(2, 0)); g.Children.Add(start.At(2, 1)); g.Children.Add(Ui.Text("Increase by").At(3, 0)); g.Children.Add(step.At(3, 1));
        g.Children.Add(Ui.Text("Repeat each").At(4, 0)); g.Children.Add(repeat.At(4, 1)); g.Children.Add(Ui.Row(16, zeros, hex).At(5, 1));
        foreach (FrameworkElement c in g.Children) c.Margin = Ui.Th(0, 5);
        void Sync() { text.IsEnabled = useText.IsChecked == true; foreach (var c in num) c.IsEnabled = useNum.IsChecked == true; }
        useText.Checked += (_, _) => Sync(); useNum.Checked += (_, _) => Sync(); Sync();
        Func<int, string>? result = null;
        var ok = new Button { Content = "Insert", IsDefault = true }.Cls("dlg", "primary"); var cancel = new Button { Content = "Cancel" }.Cls("dlg");
        var foot = new DockPanel(); foot.Children.Add(Ui.Row(8, ok, cancel).Dock(Dock.Right)); foot.Children.Add(Ui.Text(rows == 1 ? "Applies to 1 line" : $"Applies to {rows:N0} lines", "dim"));
        var w = Make(owner, "Insert in column", new Stack { Margin = new(20), Spacing = 16, Children = { g, foot } }, 430);
        ok.Click += (_, _) =>
        {
            if (useText.IsChecked == true) { var t = text.Text; result = _ => t; }
            else result = TextOps.Sequence(start.Value, step.Value, (int)repeat.Value, zeros.IsChecked == true, hex.IsChecked == true, rows);
            w.Close();
        };
        cancel.Click += (_, _) => w.Close();
        w.ContentRendered += (_, _) => text.FocusSoon();
        w.ShowDialog();
        return result;
    }

    public static void Keys(Window owner, IEnumerable<AppCommand> commands)
    {
        var list = new Stack { Margin = Ui.Th(20, 12), Spacing = 5 };
        foreach (var grp in commands.Where(c => c.Key != null).GroupBy(c => c.Group))
        {
            var h = Ui.Text(grp.Key, "title"); h.Margin = new(0, 8, 0, 2); list.Children.Add(h);
            foreach (var c in grp) list.Children.Add(new DockPanel { Children = { Ui.Text(c.KeyText, "dim").Dock(Dock.Right), Ui.Text(c.Title) } });
        }
        Make(owner, "Keyboard shortcuts", new ScrollViewer { Content = list, MaxHeight = 620, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 480).ShowDialog();
    }
}
