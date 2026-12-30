using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace KreatonText.Views;

public abstract class TreeItem
{
    /// <summary>Stable identity. Keeps nodes open when the tree is rebuilt.</summary>
    public abstract string Id { get; }
    public virtual bool HasChildren => false;
    public virtual IEnumerable<TreeItem> Children => [];
    public abstract FrameworkElement Render();
}

public sealed class FlatRow(TreeItem item, int depth, bool open)
{
    public TreeItem Item { get; } = item;
    public int Depth { get; } = depth;
    public bool Open { get; } = open;
}

/// <summary>A tree flattened into a virtualised list, so only visible rows cost anything, however large the data.</summary>
public sealed class FlatTree : UserControl
{
    /// <summary>Changes many rows with a single notification.</summary>
    sealed class RowList : ObservableCollection<FlatRow>
    {
        public void Edit(Action<List<FlatRow>> change) { change((List<FlatRow>)Items); OnPropertyChanged(new("Count")); OnPropertyChanged(new("Item[]")); OnCollectionChanged(new(NotifyCollectionChangedAction.Reset)); }
    }

    /// <summary>Builds a row when the list gives it one, also when a row control is reused while scrolling.</summary>
    sealed class RowHost : Decorator
    {
        public RowHost() => DataContextChanged += (_, _) => Child = DataContext is FlatRow r && Owner(this) is { } t ? t.BuildRow(r) : null;
        static FlatTree? Owner(DependencyObject? d) { while (d != null && d is not FlatTree) d = VisualTreeHelper.GetParent(d); return d as FlatTree; }
        protected override void OnVisualParentChanged(DependencyObject old) { base.OnVisualParentChanged(old); if (Child == null && DataContext is FlatRow r && Owner(this) is { } t) Child = t.BuildRow(r); }
        protected override Size MeasureOverride(Size s) { if (Child == null && DataContext is FlatRow r && Owner(this) is { } t) Child = t.BuildRow(r); return base.MeasureOverride(s); }
    }

    readonly ListBox _list = new ListBox().Cls("flat");
    readonly RowList _rows = new();
    readonly HashSet<string> _open = new();
    IReadOnlyList<TreeItem> _roots = [];
    bool _quiet, _all;

    /// <summary>The user picked a row. True when it was a double click or Enter.</summary>
    public event Action<TreeItem, bool>? Picked;
    public Func<TreeItem, IEnumerable<Control>>? Menu { get; set; }
    public double RowHeight { get; init; } = 24;

    public FlatTree()
    {
        Focusable = false;
        _list.ItemsSource = _rows;
        _list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(RowHost)) };
        _list.SelectionChanged += (_, _) => { if (!_quiet && Selected is { } i) Picked?.Invoke(i, false); };
        _list.MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left && RowAt(e.OriginalSource) is { } r) { if (r.Item.HasChildren) SetOpen(r, !r.Open); Picked?.Invoke(r.Item, true); } };
        _list.PreviewKeyDown += OnKey;
        _list.MouseRightButtonUp += (_, e) => { if (Menu != null && RowAt(e.OriginalSource) is { } r) { Ui.Popup(Menu(r.Item), _list); e.Handled = true; } };
        Content = _list;
    }

    public TreeItem? Selected => (_list.SelectedItem as FlatRow)?.Item;
    public int RowCount => _rows.Count;
    public IEnumerable<FlatRow> Rows => _rows;

    public void FocusList()
    {
        if (_list.SelectedIndex < 0 && _rows.Count > 0) { _quiet = true; _list.SelectedIndex = 0; _quiet = false; }
        if (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) is ListBoxItem i) i.Focus(); else _list.Focus();
    }

    static FlatRow? RowAt(object src) => (src as FrameworkElement)?.DataContext as FlatRow ?? ((src as FrameworkContentElement)?.DataContext as FlatRow);

    FrameworkElement BuildRow(FlatRow r)
    {
        var chev = new Border { Width = 18, Height = RowHeight, Background = Brushes.Transparent };
        if (r.Item.HasChildren)
        {
            chev.Child = new Icon(r.Open ? "chevron-down" : "chevron-right", 11).Res(Icon.ForegroundProperty, "FgDim");
            chev.MouseLeftButtonDown += (_, e) => { SetOpen(r, !r.Open); e.Handled = true; };
        }
        var p = new DockPanel { Height = RowHeight, Margin = new(4 + r.Depth * 15, 0, 8, 0), Background = Brushes.Transparent };
        p.Children.Add(chev.Dock(Dock.Left));
        p.Children.Add(r.Item.Render());
        return p;
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (_list.SelectedItem is not FlatRow r || Ui.Mods != ModifierKeys.None) return;
        int i = _rows.IndexOf(r);
        switch (e.Key)
        {
            case Key.Right when r.Item.HasChildren && !r.Open: SetOpen(r, true); break;
            case Key.Right when r.Open && i + 1 < _rows.Count: Select(i + 1); break;
            case Key.Left when r.Open: SetOpen(r, false); break;
            case Key.Left: for (int j = i - 1; j >= 0; j--) if (_rows[j].Depth < r.Depth) { Select(j); break; } break;
            case Key.Enter: if (r.Item.HasChildren) SetOpen(r, !r.Open); Picked?.Invoke(r.Item, true); break;
            default: return;
        }
        e.Handled = true;
    }

    void Select(int i) { _list.SelectedIndex = i; _list.ScrollIntoView(_rows[i]); _list.UpdateLayout(); (_list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem)?.Focus(); }

    /// <param name="openAll">Show everything open, e.g. for filter results. Does not change what the user has opened.</param>
    public void SetRoots(IReadOnlyList<TreeItem> roots, bool openAll = false)
    {
        var sel = Selected?.Id;
        _roots = roots;
        _all = openAll;
        var rows = new List<FlatRow>();
        foreach (var r in roots) Add(r, 0, rows);
        _quiet = true;
        _rows.Edit(l => { l.Clear(); l.AddRange(rows); });
        if (sel != null) _list.SelectedIndex = rows.FindIndex(r => r.Item.Id == sel);
        _quiet = false;
    }

    void Add(TreeItem item, int depth, List<FlatRow> into)
    {
        bool open = item.HasChildren && (_all || _open.Contains(item.Id));
        into.Add(new(item, depth, open));
        if (open) foreach (var c in item.Children) Add(c, depth + 1, into);
    }

    public void OpenId(string id) => _open.Add(id);

    void SetOpen(FlatRow row, bool open)
    {
        int i = _rows.IndexOf(row);
        if (i < 0 || !row.Item.HasChildren || row.Open == open) return;
        bool wasSel = _list.SelectedItem == row, focus = _list.IsKeyboardFocusWithin;
        if (open) _open.Add(row.Item.Id); else _open.Remove(row.Item.Id);
        _quiet = true;
        _rows.Edit(l =>
        {
            int n = i + 1;
            while (n < l.Count && l[n].Depth > row.Depth) n++;
            l.RemoveRange(i + 1, n - i - 1);
            l[i] = new(row.Item, row.Depth, open);
            if (!open) return;
            var add = new List<FlatRow>();
            foreach (var c in row.Item.Children) Add(c, row.Depth + 1, add);
            l.InsertRange(i + 1, add);
        });
        if (wasSel) { _list.SelectedIndex = i; if (focus) { _list.UpdateLayout(); (_list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem)?.Focus(); } }
        _quiet = false;
    }

    /// <summary>Opens the ancestors and selects the last id, without raising <see cref="Picked"/>.</summary>
    public void Reveal(IReadOnlyList<string> idPath)
    {
        int i = -1;
        foreach (var id in idPath)
        {
            int j = i + 1;
            while (j < _rows.Count && _rows[j].Item.Id != id) j++;
            if (j >= _rows.Count) break;
            i = j;
            if (id != idPath[^1]) SetOpen(_rows[i], true);
        }
        if (i < 0 || _list.SelectedIndex == i) return;
        _quiet = true;
        _list.SelectedIndex = i;
        _list.ScrollIntoView(_rows[i]);
        _quiet = false;
    }

    /// <summary>Opens levels until about <paramref name="limit"/> rows are showing.</summary>
    public void ExpandAll(int limit = 20000)
    {
        var level = _roots.Where(r => r.HasChildren).ToList();
        int count = _roots.Count;
        while (level.Count > 0 && count < limit)
        {
            var next = new List<TreeItem>();
            foreach (var x in level)
            {
                if (count >= limit) break;
                _open.Add(x.Id);
                foreach (var c in x.Children) { count++; if (c.HasChildren) next.Add(c); }
            }
            level = next;
        }
        SetRoots(_roots, _all);
    }

    public void CollapseAll() { _open.Clear(); foreach (var r in _roots.Take(1)) _open.Add(r.Id); SetRoots(_roots); }
}
