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
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>
/// Block (rectangular, column) selection and editing. AvalonEdit supplies the selection itself with Alt+drag and
/// Alt+Shift+arrows, and types into every line. This adds what is missing: deleting with an empty-width block,
/// block paste, a column mode without holding Alt, and filling a column with text or numbers.
/// </summary>
public sealed partial class DocView
{
    bool _columnMode, _converting, _dragging;
    (int Line, int Vis) _dragFrom;
    /// <summary>Text last copied from a block. Pasting the same text puts it back as a block.</summary>
    static string? _blockClip;

    TextArea Area => Editor.TextArea;

    /// <summary>While on, dragging the mouse and Shift+arrows select a block.</summary>
    public bool ColumnMode
    {
        get => _columnMode;
        set { _columnMode = value; Editor.Options.EnableVirtualSpace = value; if (!value && Area.Selection is RectangleSelection) Area.ClearSelection(); }
    }

    /// <summary>Size of the current block, or null when the selection is not one.</summary>
    public (int Lines, int Columns)? Block => Area.Selection is RectangleSelection r
        ? (Math.Abs(r.EndPosition.Line - r.StartPosition.Line) + 1, Math.Abs(Vis(r.EndPosition) - Vis(r.StartPosition))) : null;

    /// <summary>Rows the column editor fills: those of the block, or from the cursor to the last line.</summary>
    public int BlockRows => Block?.Lines ?? Doc.Text.LineCount - Area.Caret.Line + 1;

    void InitBlock()
    {
        Area.SelectionChanged += (_, _) =>
        {
            if (!_columnMode || _converting || Area.Selection is RectangleSelection || Area.Selection.IsEmpty) return;
            _converting = true;
            Area.Selection = new RectangleSelection(Area, Area.Selection.StartPosition, Area.Selection.EndPosition);
            _converting = false;
        };
        var tv = Area.TextView;
        tv.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // Handled here also for Alt+drag, so that a block can start past the end of a short line.
            if (!_columnMode && !Ui.Mods.HasFlag(ModifierKeys.Alt) || Ui.Mods.HasFlag(ModifierKeys.Control)) return;
            Keyboard.Focus(Area);
            var p = CellAt(e.GetPosition(tv));
            if (!Ui.Mods.HasFlag(ModifierKeys.Shift)) _dragFrom = p;
            SelectBlock(_dragFrom.Line, _dragFrom.Vis, p.Line, p.Vis);
            _dragging = tv.CaptureMouse();
            e.Handled = true;
        };
        tv.PreviewMouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var p = CellAt(e.GetPosition(tv));
            SelectBlock(_dragFrom.Line, _dragFrom.Vis, p.Line, p.Vis);
            Area.Caret.BringCaretToView();
            e.Handled = true;
        };
        tv.PreviewMouseLeftButtonUp += (_, e) => { if (!_dragging) return; tv.ReleaseMouseCapture(); e.Handled = true; };
        tv.LostMouseCapture += (_, _) => _dragging = false;
        Area.PreviewKeyDown += BlockKeys;
    }

    (int Line, int Vis) CellAt(Point p)
    {
        var tv = Area.TextView;
        double y = Math.Clamp(p.Y + tv.ScrollOffset.Y, 0, Math.Max(0, tv.DocumentHeight - 1)), x = Math.Max(0, p.X + tv.ScrollOffset.X);
        var line = tv.GetDocumentLineByVisualTop(y);
        return (line.LineNumber, tv.GetOrConstructVisualLine(line).GetVisualColumn(new Point(x, y), true));
    }

    int Vis(TextViewPosition p) => p.VisualColumn >= 0 ? p.VisualColumn : Area.TextView.GetOrConstructVisualLine(Doc.Text.GetLineByNumber(p.Line)).GetVisualColumn(p.Column - 1);

    /// <summary>Selects the same visual columns on a range of lines, including past the end of short lines.</summary>
    public void SelectBlock(int line1, int vis1, int line2, int vis2)
    {
        TextViewPosition P(int line, int vis)
        {
            var dl = Doc.Text.GetLineByNumber(line);
            var vl = Area.TextView.GetOrConstructVisualLine(dl);
            int off = vis >= vl.VisualLength ? dl.Length : vl.GetRelativeOffset(vis);
            return new(line, off + 1, vis);
        }
        Area.Caret.Position = P(line2, vis2);
        Area.Selection = new RectangleSelection(Area, P(line1, vis1), P(line2, vis2));
    }

    void BlockKeys(object s, KeyEventArgs e)
    {
        var mod = Ui.Mods;
        if (e.Key == Key.V && mod == ModifierKeys.Control || e.Key == Key.Insert && mod == ModifierKeys.Shift) { e.Handled = true; PasteSmart(); return; }
        if (Area.Selection is not RectangleSelection r) return;
        if (e.Key is Key.C or Key.X or Key.Insert && mod == ModifierKeys.Control || e.Key == Key.Delete && mod == ModifierKeys.Shift)
        {
            if (Block!.Value.Columns == 0) { e.Handled = true; return; } // do not fall back to copying the whole line
            _blockClip = Normal(r.GetText());
            e.Handled = true;
            Copy(r.GetText());
            if (e.Key is Key.X or Key.Delete) r.ReplaceSelectionWithText("");
            return;
        }
        if (e.Key == Key.Tab && mod == ModifierKeys.None) { r.ReplaceSelectionWithText(Editor.Options.ConvertTabsToSpaces ? new string(' ', Editor.Options.IndentationSize) : "\t"); e.Handled = true; return; }
        if (e.Key == Key.Escape) { Area.ClearSelection(); e.Handled = true; return; }
        if (e.Key is not (Key.Back or Key.Delete) || mod != ModifierKeys.None) return;
        e.Handled = true;
        int a = Vis(r.StartPosition), b = Vis(r.EndPosition);
        if (a != b) { r.ReplaceSelectionWithText(""); return; }
        if (e.Key == Key.Back && a == 0) return;
        // An empty-width block works like one cursor per line: take one character on every line that has one there.
        int col = e.Key == Key.Back ? a - 1 : a, first = Math.Min(r.StartPosition.Line, r.EndPosition.Line), last = Math.Max(r.StartPosition.Line, r.EndPosition.Line);
        int from = r.StartPosition.Line, to = r.EndPosition.Line;
        using (Doc.Text.RunUpdate())
            for (int i = last; i >= first; i--)
            {
                var dl = Doc.Text.GetLineByNumber(i);
                var vl = Area.TextView.GetOrConstructVisualLine(dl);
                if (col >= vl.VisualLength) continue;
                int x = vl.GetRelativeOffset(col), y = vl.GetRelativeOffset(col + 1);
                if (y > x) Doc.Text.Remove(dl.Offset + x, y - x);
            }
        Area.TextView.EnsureVisualLines();
        SelectBlock(from, col, to, col);
    }

    /// <summary>For the menu: block copy when a block is selected, the normal command otherwise.</summary>
    void CopyBlockOr(RoutedUICommand c)
    {
        if (Area.Selection is RectangleSelection r) { var t = r.GetText(); _blockClip = Normal(t); Copy(t); if (c == ApplicationCommands.Cut) r.ReplaceSelectionWithText(""); }
        else c.Execute(null, Area);
    }

    static string Normal(string s) => s.Replace("\r\n", "\n");

    void PasteSmart()
    {
        if (Ui.GetClipboard() is { Length: > 0 } text) PasteText(text);
    }

    public void PasteText(string text)
    {
        bool block = _blockClip != null && Normal(text) == _blockClip;
        var lines = Normal(text).Replace('\r', '\n').Split('\n');
        if (lines.Length > 1 && lines[^1].Length == 0 && !block) lines = lines[..^1];
        if (Area.Selection is RectangleSelection r)
        {
            int n = Block!.Value.Lines;
            // One line goes on every row. The same number of lines goes one per row.
            if (lines.Length == 1) { r.ReplaceSelectionWithText(lines[0]); return; }
            if (block || lines.Length == n) { FillBlock(i => i < lines.Length ? lines[i] : ""); return; }
        }
        if (block && lines.Length > 1)
        {
            if (!Area.Selection.IsEmpty) Area.Selection.ReplaceSelectionWithText("");
            var start = Area.Caret.Position;
            int col = Vis(start), missing = start.Line + lines.Length - 1 - Doc.Text.LineCount;
            using (Doc.Text.RunUpdate())
            {
                if (missing > 0) Doc.Text.Insert(Doc.Text.TextLength, string.Concat(Enumerable.Repeat(NewLine(), missing)));
                InsertColumn(start.Line, col, lines.Length, i => lines[i]);
            }
            return;
        }
        var nl = NewLine();
        Area.Selection.ReplaceSelectionWithText(TextFile.ConvertEol(text, nl));
        Area.Caret.BringCaretToView();
    }

    /// <summary>Replaces each row of the block. With no block, inserts at the cursor column from here to the last line.</summary>
    public void FillBlock(Func<int, string> make)
    {
        using var _ = Doc.Text.RunUpdate();
        if (Area.Selection is RectangleSelection r)
        {
            int first = Math.Min(r.StartPosition.Line, r.EndPosition.Line), n = Block!.Value.Lines, col = Math.Min(Vis(r.StartPosition), Vis(r.EndPosition));
            if (Block.Value.Columns > 0) r.ReplaceSelectionWithText("");
            InsertColumn(first, col, n, make);
        }
        else { var p = Area.Caret.Position; InsertColumn(p.Line, Vis(p), Doc.Text.LineCount - p.Line + 1, make); }
    }

    void InsertColumn(int line, int col, int rows, Func<int, string> make)
    {
        for (int i = rows - 1; i >= 0; i--)
        {
            var text = make(i);
            if (text.Length == 0) continue;
            var dl = Doc.Text.GetLineByNumber(line + i);
            var vl = Area.TextView.GetOrConstructVisualLine(dl);
            if (col <= vl.VisualLength) Doc.Text.Insert(dl.Offset + vl.GetRelativeOffset(col), text);
            else Doc.Text.Insert(dl.EndOffset, new string(' ', col - vl.VisualLength) + text); // reach the column on short lines
        }
        Area.ClearSelection();
        Editor.CaretOffset = Math.Min(Editor.CaretOffset, Doc.Text.TextLength);
    }

    /// <summary>Applies a function to each row of the block. False when the selection is not a block.</summary>
    bool EditBlock(Func<string, string> f)
    {
        if (Area.Selection is not RectangleSelection r) return false;
        var segs = r.Segments.Where(x => x.Length > 0).OrderByDescending(x => x.StartOffset).ToList();
        var (l1, c1, l2, c2) = (r.StartPosition.Line, Vis(r.StartPosition), r.EndPosition.Line, Vis(r.EndPosition));
        using (Doc.Text.RunUpdate()) foreach (var g in segs) Doc.Text.Replace(g.StartOffset, g.Length, f(Doc.Text.GetText(g.StartOffset, g.Length)));
        SelectBlock(l1, c1, l2, c2);
        return true;
    }
}
