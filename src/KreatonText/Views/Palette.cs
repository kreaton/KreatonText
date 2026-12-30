using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace KreatonText.Views;

public sealed record AppCommand(string Id, string Title, string Group, Shortcut? Key, Action Run)
{
    /// <summary>Only active while the text editor has focus, so grids and text boxes keep their own keys.</summary>
    public bool EditorOnly { get; init; }
    public Shortcut? Alt { get; init; }
    public Func<bool>? Checked { get; init; }
    public Func<bool>? Enabled { get; init; }
    public string KeyText => Key?.ToString() ?? "";
}

public sealed record Shortcut(Key Key, ModifierKeys Mods)
{
    public override string ToString()
    {
        var s = "";
        if (Mods.HasFlag(ModifierKeys.Control)) s += "Ctrl+";
        if (Mods.HasFlag(ModifierKeys.Alt)) s += "Alt+";
        if (Mods.HasFlag(ModifierKeys.Shift)) s += "Shift+";
        var k = Key.ToString();
        return s + k switch { "OemComma" => ",", "OemPlus" => "+", "OemMinus" => "-", "Oem2" or "OemQuestion" => "/", "Next" => "PageDown", "Prior" => "PageUp", _ when k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1]) => k[1..], _ => k };
    }
}

public sealed record PaletteEntry(string Title, string Detail, FrameworkElement? Icon, Action Run, int Boost = 0);

/// <summary>Search everywhere: open tabs, files in the folder, recent files and commands. ":120" goes to a line.</summary>
public sealed class Palette : UserControl
{
    readonly TextBox _box = new TextBox { FontSize = 14, MinHeight = 42, BorderThickness = default, Background = Brushes.Transparent }.Hint("Search files and commands, or :line", "search");
    readonly ListBox _list = new ListBox { MaxHeight = 400, Margin = Ui.Th(0, 6) }.Cls("flat");
    readonly TextBlock _none = Ui.Text("Nothing found", "dim");
    Func<IReadOnlyList<PaletteEntry>> _source = () => [];
    IReadOnlyList<PaletteEntry> _all = [];
    public Action<int, int>? GoToLine { get; set; }
    public event Action? Closed;

    public Palette()
    {
        this.Show(false);
        Look.SetHot(_list, true); // the search box has the focus, so draw the selected row as active
        _none.Margin = new(18, 10, 18, 16);
        _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(EntryRow)) };
        var body = new Border
        {
            CornerRadius = new(12), BorderThickness = new(1), Child = new Stack { Children = { _box, new Border { Height = 1 }.Res(Border.BackgroundProperty, "Line"), _list, _none } }
        }.Res(Border.BackgroundProperty, "Popup").Res(Border.BorderBrushProperty, "PopupLine");
        // The shadow sits on its own element. As an effect on the panel it would blur the text.
        var shadow = new Border { CornerRadius = new(12), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 36, ShadowDepth = 10, Direction = 270, Opacity = 0.45 } }.Res(Border.BackgroundProperty, "Popup");
        var panel = new Grid { Width = 640, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(20, 84, 20, 0), Children = { shadow, body } };
        var back = new Border { Background = Brushes.Transparent };
        back.MouseDown += (_, e) => { Close(); e.Handled = true; };
        Content = new Grid { Children = { back, panel } };
        _box.TextChanged += (_, _) => Filter();
        _box.PreviewKeyDown += (_, e) =>
        {
            int n = _list.Items.Count;
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Enter: Run(); break;
                case Key.Down when n > 0: Move((_list.SelectedIndex + 1) % n); break;
                case Key.Up when n > 0: Move((_list.SelectedIndex - 1 + n) % n); break;
                case Key.PageDown when n > 0: Move(Math.Min(n - 1, _list.SelectedIndex + 10)); break;
                case Key.PageUp when n > 0: Move(Math.Max(0, _list.SelectedIndex - 10)); break;
                default: return;
            }
            e.Handled = true;
        };
        _list.PreviewMouseLeftButtonUp += (_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is PaletteEntry x) { _list.SelectedItem = x; Run(); e.Handled = true; } };
    }

    void Move(int i) { _list.SelectedIndex = i; _list.ScrollIntoView(_list.Items[i]); }

    public void Open(Func<IReadOnlyList<PaletteEntry>> source, string text = "")
    {
        _source = source; _all = _source();
        this.Show(true);
        _box.Text = text;
        _box.CaretIndex = text.Length;
        Filter();
        _box.FocusSoon(false);
    }

    /// <summary>More entries arrived, e.g. the folder listing.</summary>
    public void Refresh() { if (this.Shown()) { _all = _source(); Filter(); } }

    public void Close() { if (!this.Shown()) return; this.Show(false); Closed?.Invoke(); }

    void Filter()
    {
        var q = (_box.Text ?? "").Trim();
        List<PaletteEntry> hits;
        if (q.StartsWith(':'))
        {
            var p = q[1..].Split(':', ',');
            hits = int.TryParse(p[0], out int line) ? [new($"Go to line {line}", "", null, () => GoToLine?.Invoke(line, p.Length > 1 && int.TryParse(p[1], out int c) ? c : 1))] : [];
        }
        else if (q.Length == 0) hits = _all.OrderByDescending(e => e.Boost).Take(60).ToList();
        else hits = _all.Select(e => (e, s: Score(e.Title, q))).Where(x => x.s > 0).OrderByDescending(x => x.s + x.e.Boost).Take(80).Select(x => x.e).ToList();
        _list.ItemsSource = hits;
        _list.Show(hits.Count > 0); _none.Show(hits.Count == 0);
        if (hits.Count > 0) Move(0);
    }

    /// <summary>Letters must appear in order. Runs, word starts and early hits score higher.</summary>
    public static int Score(string text, string query)
    {
        int at = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (at >= 0) return 1000 - Math.Min(at, 100) * 2 - Math.Min(text.Length, 100) + (at == 0 || !char.IsLetterOrDigit(text[at - 1]) ? 200 : 0);
        int score = 0, i = 0, run = 0;
        foreach (char q in query)
        {
            if (q == ' ') continue;
            int j = i;
            while (j < text.Length && char.ToUpperInvariant(text[j]) != char.ToUpperInvariant(q)) j++;
            if (j == text.Length) return 0;
            bool start = j == 0 || !char.IsLetterOrDigit(text[j - 1]) || char.IsUpper(text[j]) && char.IsLower(text[j - 1]);
            run = j == i && i > 0 ? run + 1 : 0;
            score += 5 + run * 5 + (start ? 15 : 0);
            i = j + 1;
        }
        return Math.Max(1, score - text.Length / 4);
    }

    void Run()
    {
        if (_list.SelectedItem is not PaletteEntry e) return;
        Close();
        e.Run();
    }

    sealed class EntryRow : Decorator
    {
        public EntryRow() => DataContextChanged += (_, _) => Child = DataContext is PaletteEntry e ? Build(e) : null;

        static DockPanel Build(PaletteEntry e)
        {
            var d = new DockPanel { Height = 30, Margin = Ui.Th(10, 0), Background = Brushes.Transparent };
            var ic = e.Icon ?? new Icon("command", 14).Res(Views.Icon.ForegroundProperty, "FgDim");
            if (ic.Parent is Decorator old) old.Child = null; // reused when the list is filtered again
            d.Children.Add(new Border { Width = 31, Child = ic, HorizontalAlignment = HorizontalAlignment.Left }.Dock(Dock.Left));
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            var det = Ui.Text(e.Detail, "dim"); det.FontSize = 12; det.MaxWidth = 320;
            d.Children.Add(det.Dock(Dock.Right));
            d.Children.Add(Ui.Text(e.Title));
            return d;
        }
    }
}
