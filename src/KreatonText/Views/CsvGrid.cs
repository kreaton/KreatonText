using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>
/// Spreadsheet-style view of a CSV file. Draws only visible cells, so row count hardly matters.
/// It never changes the file itself: edits are handed over as text edits through <see cref="Edit"/>.
/// </summary>
public sealed class CsvGrid : UserControl
{
    const double RowH = 25, HeadH = 28, Pad = 8, MinCol = 36, MaxAuto = 360;

    readonly Surface _surface;
    readonly ScrollBar _v = new() { Orientation = Orientation.Vertical }, _h = new() { Orientation = Orientation.Horizontal };
    readonly TextBox _edit = new() { Visibility = Visibility.Collapsed, Padding = Ui.Th(Pad - 4, 0), MinHeight = 0, MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12.5, AcceptsReturn = false };
    readonly Canvas _overlay = new() { ClipToBounds = true };

    CsvTable _t = CsvTable.Parse("");
    List<int> _view = new();
    double[] _w = [], _x = [0];
    bool[] _num = [];
    bool _header = true;
    string _filter = "";
    int _sort = -1; bool _desc;
    int _row, _col, _aRow, _aCol; // active cell and selection anchor, as view rows
    int _editRow, _editCol;
    int _resize = -1; double _resizeFrom, _resizeW;
    enum Drag { None, Cells, Rows }
    Drag _drag;

    /// <summary>Applies edits (given last to first) as one undo step.</summary>
    public Action<IReadOnlyList<TextEdit>>? Edit { get; set; }
    public event Action? Changed;
    public event Action? ActiveCellChanged;

    public CsvGrid()
    {
        _surface = new Surface(this) { Focusable = true, ClipToBounds = true };
        Look.SetRadius(_edit, new(0));
        _overlay.Children.Add(_edit);
        var g = Ui.MkGrid("*,Auto", "*,Auto");
        g.Children.Add(_surface.At(0, 0)); g.Children.Add(_overlay.At(0, 0)); g.Children.Add(_v.At(0, 1)); g.Children.Add(_h.At(1, 0));
        Content = g;
        _v.ValueChanged += (_, _) => { Commit(); _surface.InvalidateVisual(); };
        _h.ValueChanged += (_, _) => { Commit(); _surface.InvalidateVisual(); };
        _surface.SizeChanged += (_, _) => Layout2();
        _surface.MouseDown += OnDown; _surface.MouseMove += OnMove; _surface.MouseUp += OnUp;
        _surface.LostMouseCapture += (_, _) => { _drag = Drag.None; _resize = -1; };
        _surface.MouseWheel += (_, e) =>
        {
            if (Ui.Mods == ModifierKeys.Shift) _h.Value = Math.Clamp(_h.Value - e.Delta, 0, _h.Maximum);
            else _v.Value = Math.Clamp(_v.Value - e.Delta / 120.0 * RowH * 3, 0, _v.Maximum);
            e.Handled = true;
        };
        _surface.KeyDown += OnKey;
        _surface.TextInput += (_, e) => { if (!string.IsNullOrEmpty(e.Text) && !char.IsControl(e.Text[0]) && HasCells) { BeginEdit(e.Text); e.Handled = true; } };
        _surface.GotKeyboardFocus += (_, _) => _surface.InvalidateVisual(); _surface.LostKeyboardFocus += (_, _) => _surface.InvalidateVisual();
        _edit.PreviewKeyDown += OnEditKey;
        _edit.LostKeyboardFocus += (_, _) => Commit();
        Loaded += (_, _) => App.ThemeChanged += Repaint; Unloaded += (_, _) => App.ThemeChanged -= Repaint;
        _edit.Code();
    }

    void Repaint() => _surface.InvalidateVisual();

    public CsvTable Table => _t;
    public int VisibleRows => _view.Count;
    public int DataRows => Math.Max(0, _t.Rows.Count - FirstRow);
    int FirstRow => _header && _t.Rows.Count > 0 ? 1 : 0;
    bool HasCells => _view.Count > 0 && _t.ColumnCount > 0;
    public (int Row, int Col)? Active => HasCells ? (_view[_row], _col) : null;
    public string ActiveValue => HasCells ? _t[_view[_row], _col] : "";
    public void FocusGrid() => Keyboard.Focus(_surface);

    public bool HasHeader { get => _header; set { _header = value; _sort = -1; Rebuild(true); } }
    public string Filter { get => _filter; set { _filter = value; _row = _aRow = 0; _v.Value = 0; Rebuild(false); } }

    public void SetTable(CsvTable t)
    {
        bool shape = t.ColumnCount != _t.ColumnCount || _w.Length == 0;
        int keep = HasCells ? _view[_row] : -1;
        _t = t;
        if (_sort >= t.ColumnCount) _sort = -1;
        Rebuild(shape);
        if (keep >= 0) { int i = _view.IndexOf(keep); if (i >= 0) { int d = _aRow - _row; _row = i; _aRow = Math.Clamp(i + d, 0, _view.Count - 1); } }
        _surface.InvalidateVisual();
    }

    void Rebuild(bool columns)
    {
        _view = _t.View(FirstRow, _filter, _sort, _desc);
        int n = _t.ColumnCount;
        if (columns || _w.Length != n)
        {
            var old = _w;
            _w = new double[n];
            for (int c = 0; c < n; c++) _w[c] = old.Length == n ? old[c] : AutoWidth(c);
        }
        _num = Enumerable.Range(0, n).Select(c => _t.IsNumericColumn(c, FirstRow)).ToArray();
        _row = Math.Clamp(_row, 0, Math.Max(0, _view.Count - 1)); _aRow = Math.Clamp(_aRow, 0, Math.Max(0, _view.Count - 1));
        _col = Math.Clamp(_col, 0, Math.Max(0, n - 1)); _aCol = Math.Clamp(_aCol, 0, Math.Max(0, n - 1));
        Layout2();
        Changed?.Invoke();
        ActiveCellChanged?.Invoke();
    }

    double GutterW => Math.Max(38, 16 + _t.Rows.Count.ToString().Length * 7.8);

    void Layout2()
    {
        _x = new double[_w.Length + 1];
        for (int i = 0; i < _w.Length; i++) _x[i + 1] = _x[i] + _w[i];
        double vh = Math.Max(0, _surface.ActualHeight - HeadH), vw = Math.Max(0, _surface.ActualWidth - GutterW);
        void Set(ScrollBar b, double total, double page, double small)
        {
            b.Maximum = Math.Max(0, total - page); b.ViewportSize = page; b.LargeChange = page; b.SmallChange = small;
            b.Show(total > page + 0.5); if (b.Value > b.Maximum) b.Value = b.Maximum;
        }
        Set(_v, _view.Count * RowH + 8, vh, RowH);
        Set(_h, _x[^1] + 24, vw, 40);
        _surface.InvalidateVisual();
    }

    FontFamily? _code;
    double _dpi = 1;

    FormattedText Ft(string s, Brush b, double size = 12.5, bool bold = false, bool ui = false)
    {
        // Drawing text is the main cost, so give up early on what cannot be seen.
        int cut = s.AsSpan().IndexOfAny('\r', '\n');
        if (cut >= 0) s = s.Replace("\r\n", "⏎").Replace('\n', '⏎').Replace('\r', '⏎');
        if (s.Length > 400) s = s[..400] + "…";
        _code ??= (FontFamily)FindResource("CodeFont");
        return new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(ui ? FontFamily : _code, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b, null, TextOptions.GetTextFormattingMode(this), _dpi);
    }

    double AutoWidth(int c)
    {
        double w = Ft(HeaderText(c), Brushes.Black, 12.5, true, true).Width + 22;
        for (int r = FirstRow; r < Math.Min(_t.Rows.Count, 200); r++) w = Math.Max(w, Math.Min(_t[r, c].Length, 60) * 7.6);
        return Math.Clamp(w + Pad * 2 + 4, 64, MaxAuto);
    }

    string HeaderText(int c) => FirstRow == 1 && _t[0, c] is { Length: > 0 } h ? h : CsvTable.ColumnName(c);

    (int R0, int C0, int R1, int C1) Sel => (Math.Min(_row, _aRow), Math.Min(_col, _aCol), Math.Max(_row, _aRow), Math.Max(_col, _aCol));

    static Rect Shrink(Rect r, double d) { r.Inflate(-d, -d); return r; }

    void Paint(DrawingContext g, Size size)
    {
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double gut = GutterW, ox = _h.Value, oy = _v.Value;
        g.DrawRectangle(Brushes.Transparent, null, new Rect(size)); // makes the empty area clickable
        Brush fg = Ui.Brush("Fg"), dim = Ui.Brush("FgDim"), head = Ui.Brush("GridHead"), num = Ui.Brush("SynNum");
        var line = new Pen(Ui.Brush("GridLine"), 1);
        bool focus = _surface.IsKeyboardFocused || _edit.Shown();
        int n = _w.Length, c0 = 0;
        while (c0 < n && _x[c0 + 1] <= ox) c0++;
        int r0 = (int)(oy / RowH);
        double bottom = Math.Min(size.Height, HeadH + _view.Count * RowH - oy), right = Math.Min(size.Width, gut + _x[^1] - ox);
        var s = Sel;

        g.PushClip(new RectangleGeometry(new Rect(gut, HeadH, Math.Max(0, size.Width - gut), Math.Max(0, size.Height - HeadH))));
        {
            for (int r = r0; r < _view.Count; r++)
            {
                double y = HeadH + r * RowH - oy;
                if (y > size.Height) break;
                for (int c = c0; c < n; c++)
                {
                    double x = gut + _x[c] - ox;
                    if (x > size.Width) break;
                    var cell = new Rect(x, y, _w[c], RowH);
                    if (r >= s.R0 && r <= s.R1 && c >= s.C0 && c <= s.C1 && (s.R0 != s.R1 || s.C0 != s.C1)) g.DrawRectangle(Ui.Brush(focus ? "SelActive" : "Sel"), null, cell);
                    if (c >= _t.Rows[_view[r]].Length) { g.DrawRectangle(Ui.Brush("Hover"), null, Shrink(cell, 1)); continue; } // the row is shorter than the table
                    var v = _t[_view[r], c];
                    if (v.Length == 0) continue;
                    var ft = Ft(v, _num[c] ? num : fg);
                    ft.MaxLineCount = 1;
                    double room = Math.Max(1, _w[c] - Pad * 2);
                    double tx = _num[c] && ft.Width < room ? x + _w[c] - Pad - ft.Width : x + Pad;
                    if (ft.Width > room) { ft.Trimming = TextTrimming.CharacterEllipsis; ft.MaxTextWidth = room; }
                    g.DrawText(ft, new(tx, y + (RowH - ft.Height) / 2));
                }
                double ly = Math.Floor(y + RowH) - 0.5;
                g.DrawLine(line, new(gut, ly), new(right, ly));
            }
            for (int c = c0; c < n; c++) { double x = Math.Floor(gut + _x[c + 1] - ox) - 0.5; if (x > size.Width) break; g.DrawLine(line, new(x, HeadH), new(x, bottom)); }
            if (HasCells) g.DrawRoundedRectangle(null, new Pen(Ui.Brush(focus ? "Accent" : "FgDim"), 2), Shrink(new Rect(gut + _x[_col] - ox, HeadH + _row * RowH - oy, _w[_col], RowH), 1), 2, 2);
        }
        g.Pop();

        // Header
        g.DrawRectangle(head, null, new Rect(0, 0, size.Width, HeadH));
        g.PushClip(new RectangleGeometry(new Rect(gut, 0, Math.Max(0, size.Width - gut), HeadH)));
            for (int c = c0; c < n; c++)
            {
                double x = gut + _x[c] - ox;
                if (x > size.Width) break;
                if (c >= s.C0 && c <= s.C1 && HasCells) g.DrawRectangle(Ui.Brush("Hover"), null, new Rect(x, 0, _w[c], HeadH));
                var ft = Ft(HeaderText(c), fg, 12.5, true, true);
                ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; ft.MaxTextWidth = Math.Max(1, _w[c] - Pad * 2 - (c == _sort ? 14 : 0));
                g.DrawText(ft, new(x + Pad, (HeadH - ft.Height) / 2));
                if (c == _sort)
                {
                    double ax = x + _w[c] - 16, ay = HeadH / 2;
                    var p = new Pen(Ui.Brush("Accent"), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    double k = _desc ? 2 : -2;
                    g.DrawLine(p, new(ax, ay - k), new(ax + 4, ay + k)); g.DrawLine(p, new(ax + 4, ay + k), new(ax + 8, ay - k));
                }
                double lx = Math.Floor(x + _w[c]) - 0.5;
                g.DrawLine(line, new(lx, 6), new(lx, HeadH - 6));
            }
        g.Pop();

        // Row numbers show the row's position in the file, also when sorted or filtered.
        g.DrawRectangle(head, null, new Rect(0, HeadH, gut, Math.Max(0, bottom - HeadH)));
        g.PushClip(new RectangleGeometry(new Rect(0, HeadH, gut, Math.Max(0, size.Height - HeadH))));
            for (int r = r0; r < _view.Count; r++)
            {
                double y = HeadH + r * RowH - oy;
                if (y > size.Height) break;
                var ft = Ft((_view[r] + 1 - FirstRow).ToString(), r >= s.R0 && r <= s.R1 ? fg : Ui.Brush("LineNo"), 11.5);
                g.DrawText(ft, new(gut - 8 - ft.Width, y + (RowH - ft.Height) / 2));
            }
        g.Pop();
        g.DrawLine(line, new(0, HeadH - 0.5), new(size.Width, HeadH - 0.5));

        if (_view.Count == 0)
        {
            var ft = Ft(_filter.Length > 0 ? "No rows match the filter" : "No data rows", dim, 13, false, true);
            g.DrawText(ft, new(Math.Max(gut + 10, (size.Width - ft.Width) / 2), HeadH + 40));
        }
    }

    // ---- Mouse ----
    int ColAt(double px) { double x = px - GutterW + _h.Value; if (px < GutterW) return -1; for (int c = 0; c < _w.Length; c++) if (x < _x[c + 1]) return c; return _w.Length; }
    int RowAt(double py) => (int)Math.Floor((py - HeadH + _v.Value) / RowH);
    int BorderAt(Point p) { if (p.Y > HeadH || p.X < GutterW) return -1; double x = p.X - GutterW + _h.Value; for (int c = 0; c < _w.Length; c++) if (Math.Abs(x - _x[c + 1]) < 4) return c; return -1; }

    void OnDown(object s, MouseButtonEventArgs e)
    {
        Commit();
        FocusGrid();
        e.Handled = true;
        var p = e.GetPosition(_surface);
        bool left = e.ChangedButton == MouseButton.Left, right = e.ChangedButton == MouseButton.Right;
        if (left && e.ClickCount == 2) { OnDouble(p); return; }
        int c = ColAt(p.X), r = RowAt(p.Y);
        if (left && BorderAt(p) is >= 0 and var b) { _resize = b; _resizeFrom = p.X; _resizeW = _w[b]; _surface.CaptureMouse(); return; }
        if (p.Y < HeadH)
        {
            if (left && c >= 0 && c < _w.Length) SortBy(c);
            return;
        }
        if (r < 0 || r >= _view.Count) return;
        bool shift = Ui.Mods.HasFlag(ModifierKeys.Shift);
        if (c < 0)
        {
            if (!left && r >= Sel.R0 && r <= Sel.R1) return;
            _aCol = 0; _col = _w.Length - 1; _row = r; if (!shift) _aRow = r; _drag = Drag.Rows;
        }
        else
        {
            c = Math.Min(c, _w.Length - 1);
            var q = Sel;
            if (right && r >= q.R0 && r <= q.R1 && c >= q.C0 && c <= q.C1) return;
            _row = r; _col = c; if (!shift) { _aRow = r; _aCol = c; }
            _drag = Drag.Cells;
        }
        if (!left) _drag = Drag.None; else _surface.CaptureMouse();
        Moved();
    }

    void OnUp(object s, MouseButtonEventArgs e)
    {
        _drag = Drag.None; _resize = -1;
        if (_surface.IsMouseCaptured) _surface.ReleaseMouseCapture();
        if (e.ChangedButton == MouseButton.Right) OnContext(e.GetPosition(_surface));
        e.Handled = true;
    }

    void OnMove(object s, MouseEventArgs e)
    {
        var p = e.GetPosition(_surface);
        if (_resize >= 0) { _w[_resize] = Math.Max(MinCol, _resizeW + p.X - _resizeFrom); Layout2(); return; }
        if (_drag != Drag.None && HasCells)
        {
            _row = Math.Clamp(RowAt(p.Y), 0, _view.Count - 1);
            if (_drag == Drag.Cells) _col = Math.Clamp(ColAt(p.X), 0, _w.Length - 1);
            Moved();
            return;
        }
        _surface.Cursor = BorderAt(p) >= 0 ? Cursors.SizeWE : Cursors.Arrow;
    }

    void OnDouble(Point p)
    {
        if (BorderAt(p) is >= 0 and var b) { _w[b] = AutoWidth(b); Layout2(); }
        else if (p.Y > HeadH && p.X > GutterW && RowAt(p.Y) < _view.Count && ColAt(p.X) < _w.Length) BeginEdit(null);
    }

    public void SortBy(int c)
    {
        if (_sort != c) { _sort = c; _desc = false; } else if (!_desc) _desc = true; else _sort = -1;
        Rebuild(false);
    }

    // ---- Keyboard ----
    void OnKey(object s, KeyEventArgs e)
    {
        if (!HasCells) return;
        bool ctrl = Ui.Mods.HasFlag(ModifierKeys.Control), shift = Ui.Mods.HasFlag(ModifierKeys.Shift);
        if (Ui.Mods.HasFlag(ModifierKeys.Alt)) return;
        int page = Math.Max(1, (int)((_surface.ActualHeight - HeadH) / RowH) - 1);
        void Go(int r, int c, bool ext) { _row = Math.Clamp(r, 0, _view.Count - 1); _col = Math.Clamp(c, 0, _w.Length - 1); if (!ext) { _aRow = _row; _aCol = _col; } Moved(); }
        switch (e.Key)
        {
            case Key.Up: Go(ctrl ? 0 : _row - 1, _col, shift); break;
            case Key.Down: Go(ctrl ? _view.Count - 1 : _row + 1, _col, shift); break;
            case Key.Left: Go(_row, ctrl ? 0 : _col - 1, shift); break;
            case Key.Right: Go(_row, ctrl ? _w.Length - 1 : _col + 1, shift); break;
            case Key.PageUp when !ctrl: Go(_row - page, _col, shift); break;
            case Key.PageDown when !ctrl: Go(_row + page, _col, shift); break;
            case Key.Home: Go(ctrl ? 0 : _row, 0, shift); break;
            case Key.End: Go(ctrl ? _view.Count - 1 : _row, _w.Length - 1, shift); break;
            case Key.Tab when !ctrl: Go(_row, _col + (shift ? -1 : 1), false); break;
            case Key.Enter or Key.F2 when !ctrl && !shift: BeginEdit(null); break;
            case Key.A when ctrl: _aRow = 0; _aCol = 0; _row = _view.Count - 1; _col = _w.Length - 1; _surface.InvalidateVisual(); ActiveCellChanged?.Invoke(); break;
            case Key.C when ctrl: Copy(); break;
            case Key.X when ctrl: Copy(); ClearCells(); break;
            case Key.V when ctrl: Paste(); break;
            case Key.Delete when !ctrl && !shift: ClearCells(); break;
            default: return;
        }
        e.Handled = true;
    }

    void Moved()
    {
        double vh = _surface.ActualHeight - HeadH, vw = _surface.ActualWidth - GutterW, y = _row * RowH, x = _x[_col];
        if (vh > RowH) { if (y < _v.Value) _v.Value = y; else if (y + RowH > _v.Value + vh) _v.Value = Math.Min(_v.Maximum, y + RowH - vh); }
        if (vw > 0 && _drag != Drag.Rows) { if (x < _h.Value) _h.Value = x; else if (x + _w[_col] > _h.Value + vw) _h.Value = Math.Min(_h.Maximum, Math.Min(x, x + _w[_col] - vw)); }
        _surface.InvalidateVisual();
        ActiveCellChanged?.Invoke();
    }

    public void Select(int fileRow, int col)
    {
        int i = _view.IndexOf(fileRow);
        if (i < 0 || _w.Length == 0) return;
        _row = _aRow = i; _col = _aCol = Math.Clamp(col, 0, _w.Length - 1);
        Moved();
    }

    // ---- Editing ----
    void Apply(IEnumerable<TextEdit?> edits)
    {
        var list = edits.Where(x => x != null).Select(x => x!).OrderByDescending(x => x.Offset).ToList();
        if (list.Count > 0) Edit?.Invoke(list);
    }

    public void BeginEdit(string? typed)
    {
        if (!HasCells) return;
        Moved();
        _editRow = _view[_row]; _editCol = _col;
        Canvas.SetLeft(_edit, GutterW + _x[_col] - _h.Value); Canvas.SetTop(_edit, HeadH + _row * RowH - _v.Value);
        _edit.Width = Math.Max(_w[_col], 120); _edit.Height = RowH;
        _edit.AcceptsReturn = false;
        _edit.Text = typed ?? _t[_editRow, _editCol];
        if (_edit.Text.Contains('\n')) { _edit.AcceptsReturn = true; _edit.Height = RowH * 4; _edit.Width = Math.Max(_w[_col], 240); }
        _edit.Show(true);
        _edit.UpdateLayout();
        Keyboard.Focus(_edit);
        if (typed != null) _edit.CaretIndex = typed.Length; else _edit.SelectAll();
    }

    void Commit()
    {
        if (!_edit.Shown()) return;
        _edit.Show(false);
        Apply([_t.SetCell(_editRow, _editCol, _edit.Text ?? "")]);
    }

    /// <summary>Finishes a cell edit in progress, so that saving or closing includes it.</summary>
    public void CommitEdit()
    {
        if (!_edit.Shown()) return;
        bool focus = _edit.IsKeyboardFocused;
        Commit();
        if (focus) FocusGrid();
    }

    void OnEditKey(object s, KeyEventArgs e)
    {
        int dr = 0, dc = 0;
        var key = e.Real();
        if (key == Key.Escape) { _edit.Show(false); FocusGrid(); e.Handled = true; return; }
        if (key == Key.Enter && Ui.Mods.HasFlag(ModifierKeys.Alt)) // a line break inside the cell, as in Excel
        {
            _edit.AcceptsReturn = true; _edit.Height = RowH * 4;
            int c = _edit.CaretIndex; _edit.Text = (_edit.Text ?? "").Insert(c, _t.NewLine); _edit.CaretIndex = c + _t.NewLine.Length;
            e.Handled = true; return;
        }
        if (key == Key.Enter) dr = Ui.Mods.HasFlag(ModifierKeys.Shift) ? -1 : 1;
        else if (key == Key.Tab) dc = Ui.Mods.HasFlag(ModifierKeys.Shift) ? -1 : 1;
        else return;
        e.Handled = true;
        Commit();
        FocusGrid();
        if (HasCells) { _row = _aRow = Math.Clamp(_row + dr, 0, _view.Count - 1); _col = _aCol = Math.Clamp(_col + dc, 0, _w.Length - 1); Moved(); }
    }

    void Copy()
    {
        var s = Sel;
        var text = CsvTable.ToClipboard(Enumerable.Range(s.R0, s.R1 - s.R0 + 1).Select(r => Enumerable.Range(s.C0, s.C1 - s.C0 + 1).Select(c => _t[_view[r], c])));
        Ui.SetClipboard(text);
    }

    void Paste()
    {
        if (Ui.GetClipboard() is { Length: > 0 } text) PasteText(text);
    }

    public void PasteText(string text)
    {
        var data = CsvTable.ParseClipboard(text);
        var s = Sel;
        // One copied value fills the whole selection.
        bool fill = data.Length == 1 && data[0].Length == 1;
        int rows = fill ? s.R1 - s.R0 + 1 : data.Length, below = _view.Count - s.R0;
        var edits = new List<TextEdit?>();
        for (int r = 0; r < Math.Min(rows, below); r++)
        {
            var vals = fill ? Enumerable.Repeat(data[0][0], s.C1 - s.C0 + 1).ToArray() : data[r];
            int file = _view[s.R0 + r], len = _t.Rows[file].Length;
            for (int c = 0; c < vals.Length && s.C0 + c < len; c++) edits.Add(_t.SetCell(file, s.C0 + c, vals[c]));
            if (s.C0 + vals.Length > len) // continue past the end of a short row, in one edit
            {
                int from = Math.Max(len, s.C0);
                var tail = vals.Skip(from - s.C0).ToArray();
                var row = _t.Rows[file]; int end = row[^1].Start + row[^1].Length;
                edits.Add(new(end, 0, new string(_t.Delimiter, from - len + 1) + _t.InsertRow(int.MaxValue, tail).Text.Trim('\r', '\n')));
            }
        }
        if (rows > below)
        {
            var extra = data.Skip(below).Select(v => _t.InsertRow(int.MaxValue, Enumerable.Repeat("", s.C0).Concat(v).Concat(Enumerable.Repeat("", Math.Max(0, _t.ColumnCount - s.C0 - v.Length))).ToArray()).Text);
            edits.Insert(0, new(_t.Text.Length, 0, string.Concat(extra)));
        }
        Apply(edits);
    }

    void ClearCells()
    {
        var s = Sel;
        var edits = new List<TextEdit?>();
        for (int r = s.R0; r <= s.R1; r++) for (int c = s.C0; c <= s.C1 && c < _t.Rows[_view[r]].Length; c++) edits.Add(_t.SetCell(_view[r], c, ""));
        Apply(edits);
    }

    public void InsertRow(bool below)
    {
        int at = !HasCells ? _t.Rows.Count : below ? _view[Sel.R1] + 1 : _view[Sel.R0];
        Apply([_t.InsertRow(at)]);
        Select(at, 0);
    }

    public void AddRowAtEnd()
    {
        int at = _t.Rows.Count;
        Apply([_t.InsertRow(at)]);
        Select(at, 0);
        FocusGrid();
    }

    public void DeleteRows() { if (HasCells) Apply(_t.DeleteRows(Enumerable.Range(Sel.R0, Sel.R1 - Sel.R0 + 1).Select(r => _view[r]))); }
    void InsertColumn(int c) { _w = _w.Take(c).Append(110).Concat(_w.Skip(c)).ToArray(); Apply(_t.InsertColumn(c)); }
    void DeleteColumn(int c) { _w = _w.Where((_, i) => i != c).ToArray(); if (_sort == c) _sort = -1; Apply(_t.DeleteColumn(c)); }

    void OnContext(Point p)
    {
        int c = ColAt(p.X); bool head = p.Y < HeadH;
        if (c >= _w.Length) c = -1;
        var m = new ContextMenu { PlacementTarget = _surface };
        if (!head)
        {
            m.Items.Add(Ui.Item("Copy", Copy, HasCells)); m.Items.Add(Ui.Item("Paste", Paste, HasCells)); m.Items.Add(Ui.Item("Clear cells", ClearCells, HasCells)); m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("Insert row above", () => InsertRow(false))); m.Items.Add(Ui.Item("Insert row below", () => InsertRow(true)));
            m.Items.Add(Ui.Item(Sel.R0 == Sel.R1 ? "Delete row" : $"Delete {Sel.R1 - Sel.R0 + 1} rows", DeleteRows, HasCells));
        }
        if (c >= 0)
        {
            if (!head) m.Items.Add(new Separator());
            m.Items.Add(Ui.Item("Sort ascending", () => { _sort = c; _desc = false; Rebuild(false); })); m.Items.Add(Ui.Item("Sort descending", () => { _sort = c; _desc = true; Rebuild(false); }));
            if (_sort >= 0) m.Items.Add(Ui.Item("Clear sorting", () => { _sort = -1; Rebuild(false); }));
            m.Items.Add(new Separator());
            if (head && FirstRow == 1) m.Items.Add(Ui.Item("Rename column…", () => RenameColumn(c)));
            m.Items.Add(Ui.Item("Insert column left", () => InsertColumn(c))); m.Items.Add(Ui.Item("Insert column right", () => InsertColumn(c + 1)));
            m.Items.Add(Ui.Item("Delete column", () => DeleteColumn(c), _w.Length > 1));
        }
        m.IsOpen = m.Items.Count > 0;
    }

    void RenameColumn(int c)
    {
        _editRow = 0; _editCol = c;
        Canvas.SetLeft(_edit, GutterW + _x[c] - _h.Value); Canvas.SetTop(_edit, 1);
        _edit.Width = Math.Max(_w[c], 120); _edit.Height = HeadH - 2; _edit.Text = _t[0, c]; _edit.Show(true); _edit.UpdateLayout(); Keyboard.Focus(_edit); _edit.SelectAll();
    }

    sealed class Surface(CsvGrid owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext g) => owner.Paint(g, RenderSize);
    }
}
