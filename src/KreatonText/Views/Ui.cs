using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KreatonText.Core;

namespace KreatonText.Views;

/// <summary>Attached properties used by the templates in Themes/Controls.xaml.</summary>
public static class Look
{
    static DependencyProperty P<T>(string n, T d, FrameworkPropertyMetadataOptions o = 0) => DependencyProperty.RegisterAttached(n, typeof(T), typeof(Look), new FrameworkPropertyMetadata(d, o));
    public static readonly DependencyProperty RadiusProperty = P("Radius", new CornerRadius(6));
    public static readonly DependencyProperty HintProperty = P<string?>("Hint", "");
    public static readonly DependencyProperty IconProperty = P<string?>("Icon", null);
    /// <summary>Forces the highlighted look: a caption button Windows tracks for us, or a list driven from a search box.</summary>
    public static readonly DependencyProperty HotProperty = P("Hot", false, FrameworkPropertyMetadataOptions.Inherits);
    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius v) => o.SetValue(RadiusProperty, v);
    public static string? GetHint(DependencyObject o) => (string?)o.GetValue(HintProperty);
    public static void SetHint(DependencyObject o, string? v) => o.SetValue(HintProperty, v);
    public static string? GetIcon(DependencyObject o) => (string?)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, string? v) => o.SetValue(IconProperty, v);
    public static bool GetHot(DependencyObject o) => (bool)o.GetValue(HotProperty);
    public static void SetHot(DependencyObject o, bool v) => o.SetValue(HotProperty, v);
}

/// <summary>Stack panel with a gap between the children.</summary>
public sealed class Stack : Panel
{
    public Orientation Orientation { get; init; } = Orientation.Vertical;
    public double Spacing { get; init; }
    bool H => Orientation == Orientation.Horizontal;

    protected override Size MeasureOverride(Size a)
    {
        double along = 0, across = 0; int n = 0;
        foreach (UIElement c in Children)
        {
            c.Measure(H ? new(double.PositiveInfinity, a.Height) : new(a.Width, double.PositiveInfinity));
            if (c.Visibility == Visibility.Collapsed) continue;
            along += H ? c.DesiredSize.Width : c.DesiredSize.Height; across = Math.Max(across, H ? c.DesiredSize.Height : c.DesiredSize.Width); n++;
        }
        along += Math.Max(0, n - 1) * Spacing;
        return H ? new(along, across) : new(across, along);
    }

    protected override Size ArrangeOverride(Size s)
    {
        double at = 0;
        foreach (UIElement c in Children)
        {
            if (c.Visibility == Visibility.Collapsed) { c.Arrange(new()); continue; }
            double d = H ? c.DesiredSize.Width : c.DesiredSize.Height;
            c.Arrange(H ? new(at, 0, d, s.Height) : new(0, at, s.Width, d));
            at += d + Spacing;
        }
        return s;
    }
}

public static class Ui
{
    /// <summary>Binds a property to a theme resource, so it follows light/dark switches.</summary>
    public static T Res<T>(this T c, DependencyProperty p, string key) where T : FrameworkElement { c.SetResourceReference(p, key); return c; }
    public static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Magenta;
    public static T Cls<T>(this T c, params string[] classes) where T : FrameworkElement { c.SetResourceReference(FrameworkElement.StyleProperty, string.Join('.', classes)); return c; }
    public static T At<T>(this T c, int row, int col, int colSpan = 1) where T : UIElement { Grid.SetRow(c, row); Grid.SetColumn(c, col); Grid.SetColumnSpan(c, colSpan); return c; }
    public static T Dock<T>(this T c, Dock d) where T : UIElement { DockPanel.SetDock(c, d); return c; }
    public static T Tip<T>(this T c, string? tip) where T : FrameworkElement { c.ToolTip = tip; return c; }
    public static T Hint<T>(this T c, string hint, string? icon = null) where T : TextBox { Look.SetHint(c, hint); Look.SetIcon(c, icon); return c; }
    public static T Code<T>(this T c) where T : FrameworkElement => c.Res(TextElement.FontFamilyProperty, "CodeFont");
    public static void Show(this UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    public static bool Shown(this UIElement e) => e.Visibility == Visibility.Visible;
    public static Thickness Th(double h, double v) => new(h, v, h, v);

    public static GridLength Len(string s) => s == "Auto" ? GridLength.Auto : s.EndsWith('*') ? new(s.Length > 1 ? double.Parse(s[..^1], CultureInfo.InvariantCulture) : 1, GridUnitType.Star) : new(double.Parse(s, CultureInfo.InvariantCulture));
    public static Grid MkGrid(string rows, string cols)
    {
        var g = new Grid();
        if (rows != "") foreach (var r in rows.Split(',')) g.RowDefinitions.Add(new() { Height = Len(r) });
        if (cols != "") foreach (var c in cols.Split(',')) g.ColumnDefinitions.Add(new() { Width = Len(c) });
        return g;
    }

    public static TextBlock Text(string? s, string? cls = null)
    {
        var t = new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (cls != null) t.Cls(cls);
        return t;
    }

    public static Button Tool(string icon, string tip, Action click)
    {
        var b = new Button { Content = new Icon(icon), Focusable = false }.Cls("tool").Tip(tip);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, tip);
        return b;
    }

    public static ToggleButton Toggle(object content, string tip, bool on, Action<bool> changed)
    {
        var b = new ToggleButton { Content = content is string s && Icon.Exists(s) ? new Icon(s) : content, IsChecked = on, Focusable = false }.Cls("tool").Tip(tip);
        b.Checked += (_, _) => changed(true); b.Unchecked += (_, _) => changed(false);
        AutomationProperties.SetName(b, tip);
        return b;
    }

    public static Stack Row(double spacing, params UIElement[] c)
    {
        var p = new Stack { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center };
        foreach (var x in c) p.Children.Add(x);
        return p;
    }

    public static MenuItem Item(string header, Action run, bool enabled = true, bool? check = null)
    {
        var m = new MenuItem { Header = header.Replace("_", "__"), IsEnabled = enabled, IsChecked = check == true };
        m.Click += (_, _) => run();
        return m;
    }

    public static ContextMenu Popup(IEnumerable<Control> items, UIElement target, PlacementMode mode = PlacementMode.MousePoint)
    {
        var m = new ContextMenu { PlacementTarget = target, Placement = mode };
        foreach (var i in items) m.Items.Add(i);
        if (m.Items.Count > 0) m.IsOpen = true;
        return m;
    }

    /// <summary>Focuses once layout has run: a control that was hidden a moment ago refuses focus.</summary>
    public static void FocusSoon(this TextBox t, bool selectAll = true)
    {
        void Go() { t.Focus(); Keyboard.Focus(t); if (selectAll) t.SelectAll(); }
        Go();
        if (!t.IsKeyboardFocused) t.Dispatcher.BeginInvoke(DispatcherPriority.Input, Go);
    }

    /// <summary>Another program can hold the clipboard for a moment, so try a few times and never crash.</summary>
    public static void SetClipboard(string text)
    {
        for (int i = 0; i < 5; i++) try { Clipboard.SetDataObject(text, true); return; } catch (ExternalException) { System.Threading.Thread.Sleep(20); }
    }
    public static string GetClipboard()
    {
        for (int i = 0; i < 5; i++) try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (ExternalException) { System.Threading.Thread.Sleep(20); }
        return "";
    }

    /// <summary>WPF reports Alt combinations as Key.System and input-method keys as ImeProcessed.</summary>
    public static Key Real(this KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
    public static ModifierKeys Mods => Keyboard.Modifiers;

    /// <summary>Small coloured badge that identifies a file type.</summary>
    public static FrameworkElement Badge(Language l)
    {
        var c = (Color)ColorConverter.ConvertFromString(l.Color);
        var fg = App.IsLight ? Color.FromRgb((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55)) : c;
        var t = new TextBlock { Text = l.Badge, FontSize = l.Badge.Length > 2 ? 8 : 9.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Frozen(fg) };
        return new Border { Width = 21, Height = 15, CornerRadius = new(4), Background = Frozen(Color.FromArgb(52, c.R, c.G, c.B)), Child = t, VerticalAlignment = VerticalAlignment.Center };
    }
    public static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    /// <summary>Dark title bar and window border on Windows 10 2004 and later. Ignored elsewhere.</summary>
    public static void DarkFrame(Window w)
    {
        int on = App.IsLight ? 0 : 1;
        try { _ = DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle(), 20, ref on, 4); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
}

/// <summary>Line icons on a 16 x 16 grid, drawn in the current foreground colour.</summary>
public sealed class Icon : FrameworkElement
{
    static readonly Dictionary<string, string> Data = new()
    {
        ["folder"] = "M1.5,4 a1,1 0 0 1 1,-1 h3.6 l1.6,1.8 h5.8 a1,1 0 0 1 1,1 v6.7 a1,1 0 0 1 -1,1 h-11 a1,1 0 0 1 -1,-1 z",
        ["structure"] = "M2,2.5 h4 v3 h-4 z M10,6.5 h4 v3 h-4 z M10,11 h4 v3 h-4 z M4,5.5 v7 h6 M4,8 h6",
        ["search"] = "M11,7 a4.2,4.2 0 1 1 -8.4,0 a4.2,4.2 0 1 1 8.4,0 z M10,10 l3.8,3.8",
        ["searchfiles"] = "M2,3.5 h12 M2,7 h4.5 M2,10.5 h4 M2,14 h5 M13,10 a2.6,2.6 0 1 1 -5.2,0 a2.6,2.6 0 1 1 5.2,0 z M12.3,11.9 l2.2,2.2",
        ["settings"] = "M2,4.5 h7 M13,4.5 h1 M2,11.5 h1 M7,11.5 h7 M12.9,4.5 a1.9,1.9 0 1 1 -3.8,0 a1.9,1.9 0 1 1 3.8,0 z M6.9,11.5 a1.9,1.9 0 1 1 -3.8,0 a1.9,1.9 0 1 1 3.8,0 z",
        ["close"] = "M4,4 l8,8 M12,4 l-8,8",
        ["plus"] = "M8,3 v10 M3,8 h10",
        ["minus"] = "M3,8 h10",
        ["chevron-right"] = "M6,3.5 l4.5,4.5 l-4.5,4.5",
        ["chevron-down"] = "M3.5,6 l4.5,4.5 l4.5,-4.5",
        ["up"] = "M8,13 v-10 M4,7 l4,-4 l4,4",
        ["down"] = "M8,3 v10 M4,9 l4,4 l4,-4",
        ["min"] = "M3.5,8 h9",
        ["max"] = "M4,4 h8 v8 h-8 z",
        ["restore"] = "M3.5,5.5 h7 v7 h-7 z M5.5,5.5 v-2 h7 v7 h-2",
        ["text"] = "M2,3.5 h12 M2,6.5 h8 M2,9.5 h12 M2,12.5 h6",
        ["split"] = "M2,2.5 h12 v11 h-12 z M8,2.5 v11",
        ["splitrows"] = "M2,2.5 h12 v11 h-12 z M2,8 h12",
        ["grid"] = "M2,2.5 h12 v11 h-12 z M2,6.2 h12 M2,9.8 h12 M6.5,2.5 v11",
        ["tree"] = "M2,3 h5 M5,7 h7 M5,11 h7 M3,5 v6 h1 M3,7 h1",
        ["expand"] = "M4.5,6 l3.5,-3.5 l3.5,3.5 M4.5,10 l3.5,3.5 l3.5,-3.5",
        ["collapse"] = "M4.5,2.5 l3.5,3.5 l3.5,-3.5 M4.5,13.5 l3.5,-3.5 l3.5,3.5",
        ["refresh"] = "M13,5 a5.5,5.5 0 1 0 0.5,3.5 M13.3,2 v3.4 h-3.4",
        ["format"] = "M2,3 h12 M5,6.3 h9 M5,9.6 h9 M2,13 h12",
        ["replace"] = "M3,6 h9 l-2.5,-2.5 M13,10 h-9 l2.5,2.5",
        ["theme"] = "M8,2 a6,6 0 1 0 0,12 a6,6 0 1 0 0,-12 M8,2 v12 M8,5 l4.5,-0.3 M8,8 h6 M8,11 l4.5,0.3",
        ["file"] = "M4,1.8 h5.2 l3.3,3.3 v9.1 h-8.5 z M9,2 v3.3 h3.3",
        ["warn"] = "M8,2.2 l6.3,11.2 h-12.6 z M8,6.5 v3.2 M8,11.2 v0.6",
        ["command"] = "M3,4.5 l3.5,3.5 l-3.5,3.5 M8,12 h5.5",
    };
    static readonly Dictionary<string, Geometry> Cache = new();
    public static bool Exists(string name) => Data.ContainsKey(name);

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public string? Kind { get => (string?)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Icon() { IsHitTestVisible = false; VerticalAlignment = VerticalAlignment.Center; }
    public Icon(string kind, double size = 16) : this() { Kind = kind; Width = Height = size; }

    protected override void OnRender(DrawingContext g)
    {
        if (Kind == null || !Data.TryGetValue(Kind, out var d)) return;
        if (!Cache.TryGetValue(Kind, out var geo)) { geo = Geometry.Parse(d); geo.Freeze(); Cache[Kind] = geo; }
        double k = (double.IsNaN(Width) ? 16 : Width) / 16;
        g.PushTransform(new ScaleTransform(k, k));
        g.DrawGeometry(null, new Pen(Foreground, 1.2 / Math.Max(k, 0.85)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geo);
        g.Pop();
    }
}
