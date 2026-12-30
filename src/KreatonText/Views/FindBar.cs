using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonText.Core;

namespace KreatonText.Views;

public sealed class FindBar : UserControl
{
    readonly DocView _view;
    readonly TextBox _find = new TextBox().Hint("Find"), _repl = new TextBox().Hint("Replace with");
    readonly ToggleButton _case, _word, _regex;
    readonly TextBlock _count = Ui.Text("", "dim");
    readonly Grid _replRow;
    readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public FindBar(DocView view)
    {
        _view = view;
        this.Show(false);
        _case = Ui.Toggle(Label("Cc"), "Match case", false, _ => Search(true));
        _word = Ui.Toggle(Label("W"), "Whole words", false, _ => Search(true));
        _regex = Ui.Toggle(Label(".*"), "Regular expression", false, _ => Search(true));
        _count.Margin = Ui.Th(8, 0); _count.MinWidth = 90;
        var row1 = Ui.MkGrid("", "*,Auto,Auto,Auto"); row1.MinHeight = 32;
        row1.Children.Add(_find.At(0, 0));
        row1.Children.Add(Ui.Row(2, _case, _word, _regex).At(0, 1));
        row1.Children.Add(Ui.Row(2, _count, Ui.Tool("up", "Previous (Shift+F3)", () => Go(-1)), Ui.Tool("down", "Next (F3)", () => Go(1))).At(0, 2));
        row1.Children.Add(Ui.Tool("close", "Close (Esc)", Close).At(0, 3));
        _replRow = Ui.MkGrid("", "*,Auto"); _replRow.MinHeight = 32;
        _replRow.Children.Add(_repl.At(0, 0));
        Button B(string t, Action a) { var b = new Button { Content = t, Focusable = false, Padding = Ui.Th(10, 4), Margin = new(6, 0, 0, 0) }; b.Click += (_, _) => a(); return b; }
        _replRow.Children.Add(Ui.Row(0, B("Replace", ReplaceOne), B("Replace all", ReplaceAll)).At(0, 1));
        _find.Margin = _repl.Margin = new(0, 0, 6, 0); _find.VerticalAlignment = _repl.VerticalAlignment = VerticalAlignment.Center;
        Content = new Border { Padding = Ui.Th(10, 4), BorderThickness = new(0, 0, 0, 1), Child = new Stack { Children = { row1, _replRow } } }.Res(Border.BorderBrushProperty, "Line");

        _find.TextChanged += (_, _) => { _delay.Stop(); _delay.Start(); };
        _delay.Tick += (_, _) => { _delay.Stop(); Search(true); };
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Real();
            if (key == Key.Escape) Close();
            else if (key == Key.Enter && _repl.IsKeyboardFocused) ReplaceOne();
            else if (key == Key.Enter) { Flush(); Go(Ui.Mods.HasFlag(ModifierKeys.Shift) ? -1 : 1); }
            else return;
            e.Handled = true;
        };
    }

    static TextBlock Label(string s) => new() { Text = s, FontSize = 12, FontWeight = FontWeights.SemiBold, MinWidth = 16, TextAlignment = TextAlignment.Center };

    public SearchOptions Options => new(_find.Text ?? "", _case.IsChecked == true, _word.IsChecked == true, _regex.IsChecked == true);

    public void Open(bool replace)
    {
        this.Show(true);
        _replRow.Show(replace);
        var sel = _view.Editor.SelectedText;
        if (sel.Length > 0 && sel.Length < 300 && !sel.Contains('\n')) _find.Text = _regex.IsChecked == true ? Regex.Escape(sel) : sel;
        _find.FocusSoon();
        Search(false);
    }

    public void Set(SearchOptions o) { this.Show(true); _replRow.Show(false); _find.Text = o.Pattern; _case.IsChecked = o.MatchCase; _word.IsChecked = o.WholeWord; _regex.IsChecked = o.Regex; Search(false); }
    public void SetReplacement(string s) => _repl.Text = s;

    public void Close()
    {
        this.Show(false);
        _view.Decor.Matches = new(); _view.Decor.Current = -1;
        _view.Editor.TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background);
        Keyboard.Focus(_view.Editor.TextArea);
    }

    void Flush() { if (_delay.IsEnabled) { _delay.Stop(); Search(true); } }

    /// <summary>Runs the search again. With <paramref name="move"/>, selects the first hit from the caret.</summary>
    public void Search(bool move)
    {
        if (!this.Shown()) return;
        var d = _view.Decor;
        d.Matches = new(); d.Current = -1;
        _count.Res(TextBlock.ForegroundProperty, "FgDim");
        try { d.Matches = TextOps.FindAll(_view.Editor.Document.Text, Options); }
        catch (RegexMatchTimeoutException) { Fail("Pattern is too slow"); }
        catch (ArgumentException) { Fail("Invalid pattern"); }
        if (d.Matches.Count > 0)
        {
            int at = _view.Editor.SelectionStart, i = d.Matches.FindIndex(m => m.Start >= at);
            if (move) Select(i < 0 ? 0 : i, false);
            else d.Current = i >= 0 && d.Matches[i] == (at, _view.Editor.SelectionLength) ? i : -1;
        }
        else if (_find.Text?.Length > 0 && !(_count.Tag is true)) Fail("No results");
        Update();
    }

    void Fail(string s) { _count.Text = s; _count.Tag = true; _count.Res(TextBlock.ForegroundProperty, "Error"); }

    void Update()
    {
        var d = _view.Decor;
        if (_count.Tag is true) _count.Tag = null;
        else _count.Text = d.Matches.Count == 0 ? "" : (d.Current >= 0 ? $"{d.Current + 1} of " : "") + d.Matches.Count.ToString("N0") + (d.Matches.Count >= TextOps.MaxMatches ? "+" : "") + (d.Current < 0 ? " results" : "");
        _view.Editor.TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background);
    }

    public void Go(int dir)
    {
        if (!this.Shown()) { Open(false); if (string.IsNullOrEmpty(_find.Text)) return; }
        Search(false);
        var m = _view.Decor.Matches;
        if (m.Count == 0) return;
        int s = _view.Editor.SelectionStart, e = s + _view.Editor.SelectionLength;
        int i = dir > 0 ? m.FindIndex(x => x.Start >= e) : m.FindLastIndex(x => x.Start + x.Length <= s);
        Select(i >= 0 ? i : dir > 0 ? 0 : m.Count - 1, true);
        Update();
    }

    void Select(int i, bool center)
    {
        var d = _view.Decor;
        d.Current = i;
        _view.SelectRange(d.Matches[i].Start, d.Matches[i].Length, false);
    }

    void ReplaceOne()
    {
        Flush();
        var ed = _view.Editor;
        try
        {
            var r = TextOps.ReplaceOne(ed.Document.Text, Options, _repl.Text ?? "", ed.SelectionStart, ed.SelectionLength);
            if (r != null && ed.SelectionLength > 0) { int s = ed.SelectionStart; ed.Document.Replace(s, ed.SelectionLength, r); ed.Select(s + r.Length, 0); }
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { }
        Go(1);
    }

    public void ReplaceAll()
    {
        if (Options.Pattern.Length == 0) return;
        _delay.Stop();
        try
        {
            var text = TextOps.ReplaceAll(_view.Editor.Document.Text, Options, _repl.Text ?? "", out int n);
            _view.Doc.SetText(text);
            Search(false);
            _count.Text = $"{n:N0} replaced"; _count.Res(TextBlock.ForegroundProperty, "FgDim");
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { Search(false); }
    }
}
