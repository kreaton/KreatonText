using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using KreatonText.Core;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Registry;

namespace KreatonText.Views;

/// <summary>
/// Colours the text with TextMate grammars. Keeps the grammar state at the start of every line, so an edit only
/// costs the lines it affects. Lines far below the known part are coloured roughly at once and corrected in the background.
/// </summary>
public sealed class Highlighter : DocumentColorizingTransformer, IDisposable
{
    const int Direct = 2000, Slice = 400;
    static readonly TimeSpan LineTime = TimeSpan.FromMilliseconds(200);
    static readonly Registry[] Registries = new Registry[2];
    static readonly Dictionary<(bool, int), Brush> BrushCache = new();

    readonly TextEditor _ed;
    readonly TextDocument _doc;
    readonly IGrammar? _grammar;
    readonly bool _light = App.IsLight;
    readonly Registry _reg;
    readonly List<IStateStack?> _start = [null]; // _start[i] is the state before line i + 1
    readonly DispatcherTimer _timer;
    int _valid = 1; // the first _valid entries of _start can be trusted
    int _known = 1; // entries up to here were right before the last edit, and may be right again
    bool _redraw;

    public Highlighter(TextEditor ed, string scope)
    {
        _ed = ed; _doc = ed.Document;
        _reg = Registries[_light ? 1 : 0] ??= Make(_light);
        _grammar = _reg.LoadGrammar(scope);
        _doc.Changed += Changed;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Background, (_, _) => Work(), ed.Dispatcher);
        _timer.Stop();
    }

    static Registry Make(bool light) { var r = new Registry(Grammars.Instance); r.SetTheme(light ? Grammars.Instance.Light : Grammars.Instance.Dark); return r; }

    void Changed(object? s, DocumentChangeEventArgs e)
    {
        int line = _doc.GetLineByOffset(Math.Min(e.Offset, _doc.TextLength)).LineNumber;
        bool pending = _valid < _known; // an earlier edit has not flowed through yet
        int added = Breaks(e.InsertedText), removed = Breaks(e.RemovedText);
        // Keep the states after the edit: they are right again if the state flows on unchanged.
        if (line < _start.Count) _start.RemoveRange(line, Math.Min(removed, _start.Count - line));
        if (line < _start.Count && added > 0) _start.InsertRange(line, new IStateStack?[added]);
        _known = line < _known ? Math.Max(line + added, _known + added - removed) : _known;
        _known = Math.Min(_known, _start.Count);
        _valid = Math.Min(_valid, line);
        if (pending) _known = _valid;
    }

    static int Breaks(ITextSource t) { int n = 0; for (int i = t.IndexOf('\n', 0, t.TextLength); i >= 0; i = t.IndexOf('\n', i + 1, t.TextLength - i - 1)) n++; return n; }

    ITokenizeLineResult2 Tokenize(DocumentLine l, IStateStack? state) => _grammar!.TokenizeLine2(_doc.GetText(l), state, LineTime);

    /// <summary>Moves the known states forward to a line, at most <paramref name="max"/> lines.</summary>
    void Advance(int line, int max)
    {
        while (_valid < line && max-- > 0)
        {
            var end = Tokenize(_doc.GetLineByNumber(_valid), _start[_valid - 1]).RuleStack;
            Next(end);
        }
    }

    void Next(IStateStack end)
    {
        if (_valid < _start.Count)
        {
            if (_valid < _known && Equals(_start[_valid], end)) { _valid = Math.Max(_valid + 1, _known); return; }
            _start[_valid] = end;
            Later();
        }
        else _start.Add(end);
        _valid++;
        _known = Math.Max(_known, _valid);
    }

    /// <summary>AvalonEdit only repaints the edited line, so ask for the lines after it when their state changed.</summary>
    void Later()
    {
        if (_redraw) return;
        _redraw = true;
        _ed.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => { _redraw = false; _ed.TextArea.TextView.Redraw(DispatcherPriority.Render); });
    }

    void Work()
    {
        int goal = Math.Min(_goal, _doc.LineCount);
        Advance(goal, Slice);
        if (_valid < goal) return;
        _timer.Stop();
        _ed.TextArea.TextView.Redraw();
    }
    int _goal;

    protected override void ColorizeLine(DocumentLine line)
    {
        if (_grammar == null || line.Length == 0 && line.LineNumber != _valid) return;
        int n = line.LineNumber;
        if (n - _valid <= Direct) Advance(n, Direct);
        IStateStack? state = null;
        if (n <= _valid) state = _start[n - 1]; else { _goal = Math.Max(n, _goal); _timer.Start(); }
        var r = Tokenize(line, state);
        if (n == _valid) Next(r.RuleStack);
        var t = r.Tokens;
        var theme = _reg.GetTheme();
        for (int i = 0; i + 1 < t.Length; i += 2)
        {
            int a = t[i], b = Math.Min(i + 2 < t.Length ? t[i + 2] : line.Length, line.Length), meta = t[i + 1];
            if (a >= b) continue;
            int fg = EncodedTokenAttributes.GetForeground(meta);
            var style = EncodedTokenAttributes.GetFontStyle(meta);
            if (!BrushCache.TryGetValue((_light, fg), out var brush))
                BrushCache[(_light, fg)] = brush = Ui.Frozen((Color)ColorConverter.ConvertFromString(theme.GetColor(fg) ?? (_light ? "#202020" : "#BDBDBD")));
            bool bold = style > 0 && (style & TextMateSharp.Themes.FontStyle.Bold) != 0, italic = style > 0 && (style & TextMateSharp.Themes.FontStyle.Italic) != 0;
            ChangeLinePart(line.Offset + a, line.Offset + b, e =>
            {
                e.TextRunProperties.SetForegroundBrush(brush);
                if (!bold && !italic) return;
                var f = e.TextRunProperties.Typeface;
                e.TextRunProperties.SetTypeface(new Typeface(f.FontFamily, italic ? FontStyles.Italic : f.Style, bold ? FontWeights.Bold : f.Weight, f.Stretch));
            });
        }
    }

    public void Dispose() { _timer.Stop(); _doc.Changed -= Changed; }
}
