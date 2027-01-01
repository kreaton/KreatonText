using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using KreatonText.Core;
using KreatonText.Views;
using static KreatonText.Tests.Wpf;

namespace KreatonText.Tests;

public class UiTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("kt").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    string Put(string name, string text) { var p = Path.Combine(_dir, name); File.WriteAllText(p, text); return p; }

    /// <summary>The real window, off screen and without taking the focus from other programs.</summary>
    MainWindow Win(Action<Settings>? s = null, bool onScreen = false)
    {
        var store = new Store(Path.Combine(_dir, "data")); var set = store.LoadSettings(); s?.Invoke(set);
        var w = new MainWindow(store, set, true) { ShowInTaskbar = false, Topmost = onScreen, ShowActivated = onScreen };
        if (!onScreen) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = 0; }
        w.Show(); w.OpenFromArgs(new());
        return w;
    }

    [Fact] public Task OpenEditSaveKeepsEncodingAndEol() => Run(async () =>
    {
        var p = Path.Combine(_dir, "a.txt"); File.WriteAllBytes(p, [0x52, 0xF8, 0x64, 13, 10, 0x62, 13, 10]);
        var w = Win(); var d = w.OpenFile(p)!; await Wait();
        Assert.Equal("Windows-1252 (ANSI)", d.Encoding.Name);
        await Type("æ"); await Wait(50);
        Assert.True(d.IsDirty);
        await Press(Key.S, ModifierKeys.Control); await Wait();
        Assert.False(d.IsDirty);
        Assert.Equal([0xE6, 0x52, 0xF8, 0x64, 13, 10, 0x62, 13, 10], File.ReadAllBytes(p));
        Assert.Single(w.Docs); // the empty first tab was replaced
        w.Close();
    });

    /// <summary>The title bar has the colours of the icon and white text. What drops down from it keeps the colours of the theme.</summary>
    [Theory] [InlineData("Dark")] [InlineData("Light")]
    public Task TitleBarIsWhiteOnTheIconColours(string theme) => Run(async () =>
    {
        var w = Win();
        App.SetTheme(theme);
        try
        {
            await Wait();
            var menu = Inside<System.Windows.Controls.Menu>(w).First();
            var bar = (System.Windows.Controls.DockPanel)menu.Parent;
            Assert.IsType<System.Windows.Media.LinearGradientBrush>(bar.Background);
            var top = (System.Windows.Controls.MenuItem)menu.Items[0];
            Assert.Equal("#FFFFFFFF", top.Foreground.ToString());
            Assert.All(bar.Children.OfType<System.Windows.Controls.Button>(), b => Assert.Equal("#FFFFFFFF", b.Foreground.ToString()));
            var tip = new System.Windows.Controls.ToolTip { Content = "Tip", PlacementTarget = bar.Children.OfType<System.Windows.Controls.Button>().Last(), IsOpen = true };
            Assert.Equal(Ui.Brush("Fg").ToString(), tip.Foreground.ToString());
            tip.IsOpen = false;
            var item = top.Items.OfType<System.Windows.Controls.MenuItem>().First();
            Assert.Equal(Ui.Brush("Fg").ToString(), item.Foreground.ToString());
        }
        finally { App.SetTheme("Dark"); w.Close(); }
    });

    static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (c is T t) yield return t;
            foreach (var x in Inside<T>(c)) yield return x;
        }
    }

    [Fact] public Task LineCommands() => Run(async () =>
    {
        var w = Win(); var d = w.OpenFile(Put("a.rs", "one\r\ntwo\r\nthree"))!; await Wait();
        var e = d.View!.Editor;
        await Press(Key.D, ModifierKeys.Control); Assert.Equal("one\r\none\r\ntwo\r\nthree", d.Text.Text);
        await Press(Key.L, ModifierKeys.Control); Assert.Equal("one\r\ntwo\r\nthree", d.Text.Text);
        e.CaretOffset = d.Text.TextLength;
        await Press(Key.Up, ModifierKeys.Control | ModifierKeys.Shift); Assert.Equal("one\r\nthree\r\ntwo", d.Text.Text);
        await Press(Key.Down, ModifierKeys.Control | ModifierKeys.Shift); Assert.Equal("one\r\ntwo\r\nthree", d.Text.Text);
        await Press(Key.Q, ModifierKeys.Control); Assert.Equal("one\r\ntwo\r\n// three", d.Text.Text);
        w.Run("sortdesc"); Assert.Equal("two\r\none\r\n// three", d.Text.Text);
        e.CaretOffset = d.Text.TextLength; await Press(Key.L, ModifierKeys.Control); Assert.Equal("two\r\none", d.Text.Text);
        while (d.Text.UndoStack.CanUndo) w.Run("undo");
        Assert.Equal("one\r\ntwo\r\nthree", d.Text.Text); Assert.False(d.IsDirty);
        w.Close();
    });

    [Fact] public Task GridEditsWriteToTextAndUndo() => Run(async () =>
    {
        const string t = "id;name;sum\r\n2;Bo;1,5\r\n1;\"A;b\";20,0\r\n";
        var w = Win(); var d = w.OpenFile(Put("a.csv", t))!; await Wait();
        var g = d.View!.Grid!;
        Assert.Equal(ViewMode.Rich, d.Mode); Assert.Equal((1, 0), g.Active);
        g.FocusGrid(); await Press(Key.Right); await Wait(50);
        await Type("K"); await Wait(50); await Type("im;x"); await Wait(50); await Press(Key.Enter); await Wait();
        Assert.Equal(t.Replace("Bo", "\"Kim;x\""), d.Text.Text);
        Assert.Equal((2, 1), g.Active);
        g.SortBy(0); await Wait(50); g.Select(2, 0); await Press(Key.Delete); await Wait();
        Assert.Contains("\r\n;\"A;b\"", d.Text.Text);
        w.Run("undo"); w.Run("undo"); await Wait();
        Assert.Equal(t, d.Text.Text); Assert.Equal("Bo", g.Table[1, 1]); Assert.False(d.IsDirty);
        g.SortBy(0); g.SortBy(0); g.Select(1, 1); g.PasteText("p\tq\r\nr\ts\r\nu\tv"); await Wait();
        Assert.Equal("id;name;sum\r\n2;p;q\r\n1;r;s\r\n;u;v\r\n", d.Text.Text.Replace("\"", ""));
        w.Close();
    });

    [Fact] public Task JsonTreeFollowsCaretAndBack() => Run(async () =>
    {
        var t = "{\n  \"a\": 1,\n  \"b\": { \"c\": [10, 20] }\n}\n";
        var w = Win(); var d = w.OpenFile(Put("a.json", t))!; await Wait();
        var v = d.View!;
        Assert.Equal(ViewMode.Split, d.Mode);
        v.Editor.CaretOffset = t.IndexOf("20"); await Wait(100);
        Assert.Equal("$.b.c[1]", v.Tree!.Selected!.Id); Assert.Equal("$.b.c[1]", v.CurrentNode!.Path);
        d.Text.Insert(t.IndexOf("1,"), "x"); await Wait(800);
        Assert.NotNull(v.Info!.Json!.Error);
        w.Run("undo"); await Wait(800);
        Assert.Null(v.Info!.Json!.Error);
        w.Run("minify"); Assert.Equal("{\"a\":1,\"b\":{\"c\":[10,20]}}", d.Text.Text.TrimEnd());
        w.Close();
    });

    [Fact] public Task XmlTreeFollowsCaretAndBack() => Run(async () =>
    {
        const string t = "<p>\n  <item id=\"1\">one</item>\n  <item id=\"2\"><sub>two</sub></item>\n</p>\n";
        var w = Win(); var d = w.OpenFile(Put("a.xml", t))!; await Wait(600);
        var v = d.View!; Assert.Equal(ViewMode.Split, d.Mode); Assert.Equal(3, v.Tree!.RowCount);
        v.GoTo(t.IndexOf("two")); await Wait();
        Assert.Equal("/p/item[2]/sub", v.CurrentXml!.Path); Assert.Equal("/p/item[2]/sub", ((XmlItem)v.Tree.Selected!).Node.Path);
        Assert.Null(v.CurrentNode);
        v.Editor.Document.Insert(t.IndexOf("</sub>"), "<"); await Wait(800);
        Assert.NotNull(v.Info!.Xml!.Error);
        w.Run("undo"); await Wait(800);
        Assert.Null(v.Info!.Xml!.Error);
        w.Run("structure"); w.Run("cycleview"); Assert.Equal(ViewMode.Rich, d.Mode); await Wait();
        d.Text.Text = "<a><b>1</b></a>"; w.Run("format"); Assert.Equal("<a>\r\n    <b>1</b>\r\n</a>", d.Text.Text.ReplaceLineEndings("\r\n"));
        d.Text.Text = "<a><B></a>"; Assert.False(v.Format()); Assert.Equal("<a><B></a>", d.Text.Text);
        w.Close();
    });

    [Fact] public Task HugeXmlOnOneLineOpensAsStructure() => Run(async () =>
    {
        var p = Put("big.xml", "<r>" + string.Concat(Enumerable.Range(0, 200_000).Select(i => $"<i id=\"{i}\"><v>1</v></i>")) + "</r>");
        var w = Win(); var sw = System.Diagnostics.Stopwatch.StartNew(); var d = w.OpenFile(p)!;
        while (d.View!.Info == null && sw.Elapsed.TotalSeconds < 20) await Task.Delay(10);
        Assert.Equal(ViewMode.Rich, d.Mode); Assert.Equal(200_001, d.View.Tree!.RowCount);
        Assert.True(sw.Elapsed.TotalSeconds < 6, sw.Elapsed.ToString());
        w.Close();
    });

    [Fact] public Task StructuredViewsAreOptional() => Run(async () =>
    {
        var w = Win(s => { s.JsonStructure = false; s.XmlStructure = false; s.CsvGrid = false; });
        var j = w.OpenFile(Put("a.json", "{}"))!; var x = w.OpenFile(Put("a.xml", "<a/>"))!; var c = w.OpenFile(Put("a.csv", "a,b"))!; await Wait();
        Assert.Equal(ViewMode.Text, j.Mode); Assert.Equal(ViewMode.Text, x.Mode); Assert.Equal(ViewMode.Text, c.Mode);
        w.Run("cycleview"); Assert.Equal(ViewMode.Split, c.Mode);
        w.Close();
    });

    [Fact] public Task SessionKeepsUnsavedTextAcrossRestart() => Run(async () =>
    {
        var p = Put("a.md", "# hi\n");
        var w = Win(); var d = w.OpenFile(p)!; await Wait(); await Type("X"); w.Run("new"); await Wait(); await Type("note æ"); await Wait(50);
        w.Run("mark"); w.Close(); await Wait(50);
        Assert.Equal("# hi\n", File.ReadAllText(p));
        var w2 = Win(); await Wait();
        Assert.Equal(["X# hi\n", "note æ"], w2.Docs.Select(x => x.Text.Text));
        Assert.All(w2.Docs, x => Assert.True(x.IsDirty));
        Assert.Equal([1], w2.Docs[1].View!.BookmarkLines);
        w2.Close();
    });

    [Fact] public Task ReloadsCleanFileChangedOutside() => Run(async () =>
    {
        var p = Put("a.log", "1\n"); var w = Win(); var d = w.OpenFile(p)!; await Wait();
        File.WriteAllText(p, "1\n2\n"); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddSeconds(5));
        w.Run("new"); w.OpenFile(p); await Wait();
        Assert.Equal("1\n2\n", d.Text.Text); Assert.False(d.IsDirty);
        w.Close();
    });

    [Fact] public Task FailedBackupDoesNotCrash() => Run(async () =>
    {
        var w = Win(); var d = w.OpenFile(Put("a.txt", "x"))!; await Wait(); await Type("y");
        Directory.Delete(Path.Combine(_dir, "data"), true);
        await Wait(5600);
        Assert.Equal("yx", d.Text.Text);
        Directory.CreateDirectory(Path.Combine(_dir, "data", "backup"));
        w.Close();
    });

    [Fact] public Task FindAndReplaceAll() => Run(async () =>
    {
        var w = Win(); var d = w.OpenFile(Put("a.txt", "foo bar foo\nFOO"))!; await Wait();
        var f = d.View!.Find; f.Set(new("foo", false, false, false)); Assert.Equal(3, d.View.Decor.Matches.Count);
        f.Go(1); f.Go(1); Assert.Equal(8, d.View.Editor.SelectionStart);
        f.SetReplacement("$0x"); f.ReplaceAll(); Assert.Equal("$0x bar $0x\n$0x", d.Text.Text);
        w.Run("undo"); Assert.Equal("foo bar foo\nFOO", d.Text.Text);
        w.Close();
    });

    [Fact] public Task HugeMinifiedJsonOpensAsStructure() => Run(async () =>
    {
        var p = Put("big.json", "[" + string.Join(",", Enumerable.Range(0, 200_000).Select(i => $"{{\"id\":{i},\"v\":[1,2]}}")) + "]");
        var w = Win(); var sw = System.Diagnostics.Stopwatch.StartNew(); var d = w.OpenFile(p)!; var opened = sw.Elapsed;
        while (d.View!.Info == null && sw.Elapsed.TotalSeconds < 20) { await Task.Delay(10); }
        Assert.Equal(ViewMode.Rich, d.Mode); Assert.NotNull(d.View!.Info); Assert.Equal(200_001, d.View.Tree!.RowCount);
        Assert.True(sw.Elapsed.TotalSeconds < 6, sw.Elapsed.ToString());
        w.Close();
    });

    [Fact] public Task BigCsv() => Run(async () =>
    {
        var sb = new StringBuilder("a,b,c\n"); for (int i = 0; i < 500_000; i++) sb.Append(i * 7 % 1000).Append(",text,").Append(i).Append('\n');
        var w = Win(); var d = w.OpenFile(Put("big.csv", sb.ToString()))!; await Wait(1500);
        var g = d.View!.Grid!; Assert.Equal(500_000, g.VisibleRows);
        var sw = System.Diagnostics.Stopwatch.StartNew(); g.SortBy(0); Assert.True(sw.Elapsed.TotalSeconds < 6, "sort " + sw.Elapsed);
        w.Close();
    });

    [Fact] public Task EverySampleRenders() => Run(async () =>
    {
        var w = Win();
        foreach (var l in Languages.All.Where(l => l.Extensions.Length > 0)) { w.OpenFile(Put("s" + l.Extensions[0], "a = \"b\" // c\n{ x: 1 }\n")); await Wait(30); }
        w.Run("theme"); await Wait(200); w.Run("whitespace"); w.Run("wrap"); w.Run("foldall"); w.Run("unfoldall"); w.Run("structure"); w.Run("palette"); await Wait(200);
        Assert.True(w.IsVisible);
        w.Close();
    });

    [Fact] public Task SearchBoxesTakeTheKeyboard() => Run(async () =>
    {
        var w = Win(); var d = w.OpenFile(Put("a.txt", "zebra apple"))!; await Wait();
        await Press(Key.P, C); await Wait(100); await Type("zz"); await Press(Key.Escape); await Wait(100);
        await Press(Key.F, C); await Wait(100); await Type("apple"); await Wait(300); Assert.Single(d.View!.Decor.Matches); await Press(Key.Escape); await Wait(100);
        await Press(Key.F, C | ModifierKeys.Shift); await Wait(100); await Type("q"); await Press(Key.Escape); await Wait(100);
        Assert.Equal("zebra apple", d.Text.Text);
        await Type("!"); Assert.Equal("zebra !", d.Text.Text); // focus is back in the text, with the match still selected
        w.Close();
    });

    const ModifierKeys AS = ModifierKeys.Alt | ModifierKeys.Shift, C = ModifierKeys.Control;

    async Task<(MainWindow, Doc, DocView)> Block(string text, string name = "b.txt", bool onScreen = false) { var w = Win(onScreen: onScreen); var d = w.OpenFile(Put(name, text))!; await Wait(); return (w, d, d.View!); }

    [Fact] public Task BlockSelectTypeAndDelete() => Run(async () =>
    {
        var (w, d, v) = await Block("abcd\r\nefgh\r\nijkl\r\n");
        v.Editor.CaretOffset = 1; await Wait(50);
        await Press(Key.Right, AS); await Press(Key.Right, AS); await Press(Key.Down, AS); await Press(Key.Down, AS);
        Assert.Equal((3, 2), v.Block);
        await Type("X"); Assert.Equal("aXd\r\neXh\r\niXl\r\n", d.Text.Text);
        await Type("Y"); Assert.Equal("aXYd\r\neXYh\r\niXYl\r\n", d.Text.Text); // keeps typing on all lines
        await Press(Key.Back); Assert.Equal("aXd\r\neXh\r\niXl\r\n", d.Text.Text);
        await Press(Key.Delete); Assert.Equal("aX\r\neX\r\niX\r\n", d.Text.Text);
        await Press(Key.Back); await Press(Key.Back); await Press(Key.Back); Assert.Equal("\r\n\r\n\r\n", d.Text.Text);
        while (d.Text.UndoStack.CanUndo) w.Run("undo");
        Assert.Equal("abcd\r\nefgh\r\nijkl\r\n", d.Text.Text);
        w.Close();
    });

    [Fact] public Task VerticalBlockActsAsOneCursorPerLine() => Run(async () =>
    {
        var (w, d, v) = await Block("a\nb\nc\n");
        v.GoTo(0); await Press(Key.Down, AS, 2);
        await Type("//"); Assert.Equal("//a\n//b\n//c\n", d.Text.Text);
        await Press(Key.Back); Assert.Equal("/a\n/b\n/c\n", d.Text.Text);
        w.Close();
    });

    [Fact] public Task HighlightingFollowsEdits() => Run(async () =>
    {
        // Opening a block comment recolours the lines below it, closing it restores them.
        var (w, d, v) = await Block("fn a() {}\nfn b() {}\nfn c() {}\n", "h.rs");
        var tv = v.Editor.TextArea.TextView;
        string Color(int line) { tv.EnsureVisualLines(); return tv.GetVisualLine(line)!.Elements[0].TextRunProperties.ForegroundBrush.ToString(); }
        var keyword = Color(3);
        d.Text.Insert(0, "/*\n"); await Wait(300);
        Assert.NotEqual(keyword, Color(4)); Assert.Equal(Color(1), Color(4));
        d.Text.Insert(d.Text.GetLineByNumber(2).EndOffset, "*/"); await Wait(300);
        Assert.Equal(keyword, Color(3)); Assert.Equal(keyword, Color(4)); Assert.NotEqual(keyword, Color(2));
        d.Text.Remove(0, 3); await Wait(300);
        Assert.Equal(keyword, Color(1));
        w.Close();
    });

    [MouseFact] public Task BlockSelectWithMouse() => Run(async () =>
    {
        var (w, d, v) = await Block("abcd\nefgh\nijkl\n", onScreen: true);
        var tv = v.Editor.TextArea.TextView; double cw = tv.WideSpaceWidth, lh = tv.DefaultLineHeight;

        Point P(int line, int col) => new(col * cw + 1, (line + 0.5) * lh);
        w.Run("columnmode"); await Drag(tv, P(0, 1), P(2, 3)); w.Run("columnmode"); w.Run("columnmode"); await Drag(tv, P(0, 1), P(2, 3));
        Assert.Equal((3, 2), v.Block);
        w.Run("upper"); Assert.Equal("aBCd\neFGh\niJKl\n", d.Text.Text); Assert.Equal((3, 2), v.Block);
        await Drag(tv, P(0, 0), P(1, 1));
        Assert.Equal((2, 1), v.Block); await Press(Key.Delete); Assert.Equal("BCd\nFGh\niJKl\n", d.Text.Text);
        await Drag(tv, P(0, 6), P(1, 8));
        await Type("|"); Assert.Equal("BCd   |\nFGh   |\niJKl\n", d.Text.Text); // past the end of short lines
        w.Run("columnmode"); Assert.Null(v.Block);
        w.Close();
    });

    [Fact] public Task BlockCopyPaste() => Run(async () =>
    {
        var (w, d, v) = await Block("ab12\ncd34\nlonger\nx");
        v.SelectBlock(1, 2, 2, 4); await Press(Key.X, C); await Wait(80);
        Assert.Equal("ab\ncd\nlonger\nx", d.Text.Text);
        v.GoTo(0); await Press(Key.V, C); await Wait(80);
        Assert.Equal("12ab\n34cd\nlonger\nx", d.Text.Text);
        v.GoTo(d.Text.TextLength); await Press(Key.V, C); await Wait(80); // adds the missing line
        Assert.Equal("12ab\n34cd\nlonger\nx12\n 34", d.Text.Text);
        v.SelectBlock(1, 0, 3, 2); v.PasteText("Z"); Assert.Equal("Zab\nZcd\nZnger\nx12\n 34", d.Text.Text);
        v.SelectBlock(1, 0, 3, 1); v.PasteText("1\n2\n3\n"); Assert.Equal("1ab\n2cd\n3nger\nx12\n 34", d.Text.Text);
        v.GoTo(0); v.PasteText("p\nq\n"); Assert.StartsWith("p\nq\n1ab", d.Text.Text); // ordinary paste is unchanged
        w.Close();
    });

    [Fact] public Task ColumnEditorFillsNumbers() => Run(async () =>
    {
        var (w, d, v) = await Block("aa\nb\ncc\n");
        v.SelectBlock(1, 2, 3, 2); v.FillBlock(TextOps.Sequence(8, 1, 1, true, false, 3));
        Assert.Equal("aa08\nb 09\ncc10\n", d.Text.Text);
        w.Run("undo"); Assert.Equal("aa\nb\ncc\n", d.Text.Text);
        v.SelectBlock(1, 0, 3, 0); w.Run("duplicate"); w.Run("undo"); await Press(Key.Tab);
        w.Close();
    });

    [Fact] public Task SavingWhileEditingACellSavesTheCell() => Run(async () =>
    {
        var p = Put("a.csv", "a,b\n1,2\n"); var w = Win(); var d = w.OpenFile(p)!; await Wait();
        d.View!.Grid!.FocusGrid(); await Type("9"); await Press(Key.S, C); await Wait();
        Assert.Equal("a,b\n9,2\n", File.ReadAllText(p)); Assert.False(d.IsDirty);
        await Type("8"); w.Close(); // closing keeps the cell too, in the session
        var w2 = Win(); await Wait();
        Assert.Equal("a,b\n8,2\n", w2.Docs.Single().Text.Text); Assert.True(w2.Docs[0].IsDirty);
        w2.Close();
    });

    [Theory] [InlineData("{ not json")] [InlineData(null)]
    public Task UnsavedTextSurvivesALostSessionFile(string? damaged) => Run(async () =>
    {
        var w = Win(); await Wait(); await Type("precious"); w.Close();
        var session = Path.Combine(_dir, "data", "session.json");
        if (damaged == null) File.Delete(session); else File.WriteAllText(session, damaged);
        var w2 = Win(); await Wait();
        Assert.Equal("precious", w2.Docs.Single().Text.Text); Assert.True(w2.Docs[0].IsDirty);
        w2.Close();
        var w3 = Win(); await Wait();
        Assert.Equal("precious", w3.Docs.Single().Text.Text);
        w3.Close();
    });

    [Fact] public Task TextTypedDuringASaveStaysUnsaved() => Run(async () =>
    {
        var p = Put("a.txt", "x"); var w = Win(); var d = w.OpenFile(p)!; await Wait();
        d.Text.Insert(0, string.Concat(Enumerable.Repeat(new string('y', 98) + "\r\n", 100_000)));
        var saving = w.Save(d);
        bool during = !saving.IsCompleted;
        d.Text.Insert(0, "late ");
        Assert.True(await saving);
        Assert.True(during, "the save was over before the test could type");
        Assert.True(d.IsDirty); Assert.StartsWith("yyy", File.ReadAllText(p));
        Assert.True(await w.Save(d)); Assert.False(d.IsDirty); Assert.StartsWith("late yyy", File.ReadAllText(p));
        w.Close();
    });

    [Fact] public Task ShiftTwiceOpensSearchEverywhere() => Run(async () =>
    {
        var w = Win(); var d = w.OpenFile(Put("a.txt", "abc"))!; await Wait();
        await Press(Key.LeftShift, times: 2); await Wait(100);
        await Type("Duplicate line"); await Press(Key.Enter); await Wait(100);
        Assert.Equal("abc\r\nabc", d.Text.Text);
        w.Close();
    });

    [Fact] public Task AboutShowsVersionAndCredits() => Run(async () =>
    {
        var w = Win(); await Wait(50);
        var about = AboutDialog.Make(w); about.Show(); await Wait(100);
        Assert.StartsWith("v2.", BuildInfo.Display); Assert.NotNull(BuildInfo.BuildDate); Assert.Contains("Per Hejndorf", BuildInfo.Copyright);
        Assert.True(about.ActualHeight > 300);
        about.Close(); w.Close();
    });
}
