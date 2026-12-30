using System;
using System.Collections.Generic;
using System.Linq;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>Search hits, other occurrences of the selected word, matching brackets and indent guides.</summary>
public sealed class Decorations(ICSharpCode.AvalonEdit.TextEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;
    public List<(int Start, int Length)> Matches { get; set; } = new();
    public int Current { get; set; } = -1;
    public string? Word { get; set; }
    public (int A, int B)? Brace { get; set; }
    public bool Guides { get; set; }

    public void Draw(TextView view, DrawingContext g)
    {
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return;
        int from = view.VisualLines[0].FirstDocumentLine.Offset, to = view.VisualLines[^1].LastDocumentLine.EndOffset;
        int len = view.Document.TextLength;
        if (Guides) DrawGuides(view, g);

        void Box(int start, int length, Brush b)
        {
            if (start < 0 || length <= 0 || start + length > len) return;
            var bg = new BackgroundGeometryBuilder { CornerRadius = 3, AlignToWholePixels = true };
            bg.AddSegment(view, new TextSegment { StartOffset = start, Length = length });
            if (bg.CreateGeometry() is { } geo) g.DrawGeometry(b, null, geo);
        }

        if (Word is { Length: > 1 } w)
        {
            var text = view.Document.GetText(from, to - from);
            var brush = Ui.Brush("Occurrence");
            bool word = w.All(IsWord);
            for (int i = text.IndexOf(w, StringComparison.Ordinal); i >= 0; i = text.IndexOf(w, i + w.Length, StringComparison.Ordinal))
            {
                if (word && (i > 0 && IsWord(text[i - 1]) || i + w.Length < text.Length && IsWord(text[i + w.Length]))) continue;
                if (from + i != editor.SelectionStart) Box(from + i, w.Length, brush);
            }
        }
        if (Matches.Count > 0)
        {
            int lo = 0, hi = Matches.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (Matches[mid].Start + Matches[mid].Length < from) lo = mid + 1; else hi = mid; }
            Brush m = Ui.Brush("Match"), cur = Ui.Brush("MatchCurrent");
            for (; lo < Matches.Count && Matches[lo].Start <= to; lo++) Box(Matches[lo].Start, Matches[lo].Length, lo == Current ? cur : m);
        }
        if (Brace is { } br) { var b = Ui.Brush("Brace"); Box(br.A, 1, b); Box(br.B, 1, b); }
    }

    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    void DrawGuides(TextView view, DrawingContext g)
    {
        int tab = editor.Options.IndentationSize;
        double cw = view.WideSpaceWidth;
        var pen = new Pen(Ui.Brush("Guide"), 1);
        int carry = 0;
        foreach (var vl in view.VisualLines)
        {
            var line = vl.FirstDocumentLine;
            int col = 0, i = line.Offset;
            for (; i < line.EndOffset; i++) { char c = view.Document.GetCharAt(i); if (c == ' ') col++; else if (c == '\t') col += tab - col % tab; else break; }
            if (i == line.EndOffset) col = carry; else carry = col; // blank lines continue the guides from above
            double y = vl.VisualTop - view.ScrollOffset.Y;
            for (int k = tab; k < col; k += tab)
            {
                double x = Math.Round(k * cw - view.ScrollOffset.X) + 0.5;
                if (x > 0) g.DrawLine(pen, new(x, y), new(x, y + vl.Height));
            }
        }
    }
}

/// <summary>Bookmark strip left of the line numbers. Click it to set or clear a bookmark.</summary>
public sealed class BookmarkMargin : AbstractMargin
{
    public List<TextAnchor> Marks { get; } = new();
    public event Action<int>? Toggled;

    public BookmarkMargin() { Cursor = Cursors.Hand; }
    protected override Size MeasureOverride(Size availableSize) => new(18, 0);
    protected override void OnTextViewChanged(TextView oldView, TextView newView)
    {
        if (oldView != null) oldView.VisualLinesChanged -= Repaint;
        base.OnTextViewChanged(oldView!, newView);
        if (newView != null) newView.VisualLinesChanged += Repaint;
    }
    void Repaint(object? s, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (TextView is not { VisualLinesValid: true } v) return;
        var lines = Marks.Where(m => !m.IsDeleted).Select(m => m.Line).ToHashSet();
        foreach (var vl in v.VisualLines)
        {
            if (!lines.Contains(vl.FirstDocumentLine.LineNumber)) continue;
            double y = vl.VisualTop - v.ScrollOffset.Y + v.DefaultLineHeight / 2 - 5.5;
            var geo = new StreamGeometry();
            using (var c = geo.Open()) { c.BeginFigure(new(6, y), true, true); c.PolyLineTo([new(14, y), new(14, y + 11), new(10, y + 8), new(6, y + 11)], true, false); }
            g.DrawGeometry(Ui.Brush("Accent"), null, geo);
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (TextView == null || e.ChangedButton != MouseButton.Left) return;
        if (TextView.GetVisualLineFromVisualTop(e.GetPosition(TextView).Y + TextView.ScrollOffset.Y) is { } vl) Toggled?.Invoke(vl.FirstDocumentLine.LineNumber);
        e.Handled = true;
    }
}

/// <summary>Fold arrows. Folded ones always show, the others while the mouse is over the margin.</summary>
public sealed class FoldMargin : AbstractMargin
{
    bool _over;
    public ICSharpCode.AvalonEdit.Folding.FoldingManager? Manager { get; set; }

    public FoldMargin() { Cursor = Cursors.Hand; }
    protected override Size MeasureOverride(Size availableSize) => new(16, 0);
    protected override void OnTextViewChanged(TextView oldView, TextView newView)
    {
        if (oldView != null) oldView.VisualLinesChanged -= Repaint;
        base.OnTextViewChanged(oldView!, newView);
        if (newView != null) newView.VisualLinesChanged += Repaint;
    }
    void Repaint(object? s, EventArgs e) => InvalidateVisual();
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); _over = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _over = false; InvalidateVisual(); }

    ICSharpCode.AvalonEdit.Folding.FoldingSection? At(VisualLine vl)
    {
        int from = vl.FirstDocumentLine.Offset;
        return Manager?.GetNextFolding(from) is { } f && f.StartOffset <= vl.LastDocumentLine.EndOffset ? f : null;
    }

    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (TextView is not { VisualLinesValid: true } v || Manager == null) return;
        var pen = new Pen(Ui.Brush("FgDim"), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (var vl in v.VisualLines)
        {
            if (At(vl) is not { } f || !f.IsFolded && !_over) continue;
            double y = vl.VisualTop - v.ScrollOffset.Y + v.DefaultLineHeight / 2;
            Point a = f.IsFolded ? new(6, y - 4) : new(4, y - 2), b = f.IsFolded ? new(10, y) : new(8, y + 2), c = f.IsFolded ? new(6, y + 4) : new(12, y - 2);
            g.DrawLine(pen, a, b); g.DrawLine(pen, b, c);
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (TextView?.GetVisualLineFromVisualTop(e.GetPosition(TextView).Y + TextView.ScrollOffset.Y) is { } vl && At(vl) is { } f) { f.IsFolded = !f.IsFolded; InvalidateVisual(); }
        e.Handled = true;
    }
}

/// <summary>Gives every CSV column its own colour in the text view.</summary>
public sealed class RainbowCsv : DocumentColorizingTransformer
{
    static readonly string[] Keys = ["Fg", "SynKey", "SynStr", "SynKw", "SynFn", "SynNum", "SynType"];
    public char Delimiter { get; set; } = ',';

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length > 5000) return;
        var s = CurrentContext.Document.GetText(line);
        int col = 0, start = 0; bool q = false;
        for (int i = 0; i <= s.Length; i++)
        {
            if (i < s.Length && s[i] == '"') q = !q;
            if (i < s.Length && (q || s[i] != Delimiter)) continue;
            if (i > start) { var b = Ui.Brush(Keys[col % Keys.Length]); ChangeLinePart(line.Offset + start, line.Offset + i, e => e.TextRunProperties.SetForegroundBrush(b)); }
            col++; start = i + 1;
        }
    }
}
