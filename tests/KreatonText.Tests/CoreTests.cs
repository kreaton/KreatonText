using System.IO;
using System.Text;
using KreatonText.Core;

namespace KreatonText.Tests;

public class JsonTests
{
    [Fact] public void PathsAndPositions()
    {
        const string t = "{\"a\": [1, {\"b c\": \"x\"}], \"d\": null}";
        var r = JsonOutline.Parse(t).Root!;
        var n = r.Find(t.IndexOf("\"x\"") + 1);
        Assert.Equal("$.a[1]['b c']", n.Path);
        Assert.Equal("\"x\"", t[n.ValueStart..n.End]);
        Assert.Equal(JsonKind.Null, r.Children[1].Kind);
    }

    [Theory]
    [InlineData("{\"a\":1,}")] [InlineData("// c\n[1, /* x */ 2]")] [InlineData("\"\\u00e6\"")] [InlineData("-1.5e+10")] [InlineData("[]")] [InlineData("  ")]
    public void Accepts(string t) => Assert.Null(JsonOutline.Parse(t).Error);

    [Theory]
    [InlineData("{\"a\":1", 0)] [InlineData("{\"a\" 1}", 5)] [InlineData("[1 2]", 3)] [InlineData("[01]", 1)] [InlineData("{a:1}", 1)] [InlineData("[tru]", 1)]
    [InlineData("[\"a\nb\"]", 1)] [InlineData("1 2", 2)] [InlineData("[1.]", 1)] [InlineData("[1}", 2)] [InlineData("{\"a\":", 5)] [InlineData("[\"\\q\"]", 2)]
    public void ReportsErrorPosition(string t, int at) => Assert.Equal(at, JsonOutline.Parse(t).Error!.Offset);

    [Fact] public void KeepsStructureBeforeError() => Assert.Equal(2, JsonOutline.Parse("{\"a\":1,\"b\":[1,2,\n").Root!.Children.Count);
    [Fact] public void DeepNestingIsAnErrorNotACrash() => Assert.NotNull(JsonOutline.Parse(new string('[', 500_000)).Error);
    [Fact] public void JsonLinesHasOneItemPerLine() => Assert.Equal(3, JsonOutline.Parse("{\"a\":1}\n{\"a\":2}\n3\n", true).Root!.Children.Count);

    [Fact] public void FormatKeepsLiteralsOrderAndComments()
    {
        var f = JsonOutline.Format("{\"b\":1.0,\"a\":[1e5,{}], // note\n\"c\":[ ],\"s\":\"a\\u00e6, {x}\"}", "  ", "\n");
        Assert.Equal("{\n  \"b\": 1.0,\n  \"a\": [\n    1e5,\n    {}\n  ], // note\n  \"c\": [],\n  \"s\": \"a\\u00e6, {x}\"\n}", f);
        Assert.Equal(f, JsonOutline.Format(f, "  ", "\n"));
        Assert.Equal("{\"b\":1.0,\"a\":[1e5,{}],\"c\":[],\"s\":\"a\\u00e6, {x}\"}", JsonOutline.Minify(f));
    }

    [Fact] public void FormatIsLosslessOnRandomJson()
    {
        var rnd = new Random(1);
        string Gen(int d) => (d > 4 ? rnd.Next(4) : rnd.Next(6)) switch
        {
            0 => rnd.Next(-99, 99).ToString(), 1 => "\"" + new[] { "", "a,b", "\\\"q", "{[", "//x" }[rnd.Next(5)] + "\"", 2 => "true", 3 => "null",
            4 => "[" + string.Join(", ", Enumerable.Range(0, rnd.Next(4)).Select(_ => Gen(d + 1))) + "]",
            _ => "{" + string.Join(",", Enumerable.Range(0, rnd.Next(4)).Select(i => $"\"k{i}\" :{Gen(d + 1)}")) + "}"
        };
        for (int i = 0; i < 500; i++)
        {
            var j = Gen(0);
            var f = JsonOutline.Format(j, "\t", "\r\n");
            Assert.Null(JsonOutline.Parse(f).Error);
            Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(j), System.Text.Json.Nodes.JsonNode.Parse(f)));
            Assert.Equal(JsonOutline.Minify(j), JsonOutline.Minify(f));
        }
    }
}

public class XmlTests
{
    [Fact] public void PathsAndPositions()
    {
        const string t = "<?xml version=\"1.0\"?>\n<!-- c -->\n<a:p xmlns:a='u'>\n  <item id=\"1\">x &amp; y</item><one/>\n  <item id='2 > 1'><b/>mixed</item>\n</a:p>\n";
        var r = XmlOutline.Parse(t); Assert.Null(r.Error);
        XmlNode At(string s) => r.Root!.Find(t.IndexOf(s) + 1);
        Assert.Equal("/a:p/item[2]/@id", At("id='2").Path);
        Assert.Equal("/a:p/item[1]", At("x &amp;").Path);
        Assert.Equal("/a:p/one", At("<one").Path);
        Assert.Equal("/a:p/item[2]/text()", At("mixed").Path);
        var id = At("id='2"); Assert.Equal("2 > 1", t[id.ValueStart..id.ValueEnd]);
        var first = At("x &amp;"); Assert.Equal("x &amp; y", t[first.ValueStart..first.ValueEnd]); Assert.Equal("<item id=\"1\">x &amp; y</item>", t[first.Start..first.End]);
        Assert.Equal(["@xmlns:a", "item", "one", "item"], r.Root!.Children.Select(c => c.Label));
    }

    [Theory]
    [InlineData("<a/>")] [InlineData("\uFEFF<?xml version='1.0'?><a></a >")] [InlineData("<a><![CDATA[ <b> & ]]></a>")] [InlineData("  ")] [InlineData("<æ.ø-1 å='&#230;&#xE6;&q;'/>")]
    [InlineData("<!DOCTYPE a [ <!ENTITY b \"]>\"> <!-- ' --> ]><a>&b;</a>")] [InlineData("<?xml-stylesheet href='x'?><a><?p > ?></a><!-- end -->")]
    public void Accepts(string t) => Assert.Null(XmlOutline.Parse(t).Error);

    [Theory]
    [InlineData("<a><b></a>", 6)] [InlineData("<a>", 0)] [InlineData("<a", 0)] [InlineData("<a/><b/>", 4)] [InlineData("x<a/>", 0)] [InlineData("<a/>x", 4)] [InlineData("</a>", 0)]
    [InlineData("<a b=1/>", 5)] [InlineData("<a b/>", 4)] [InlineData("<a b='1' b='2'/>", 9)] [InlineData("<a b='1'c='2'/>", 8)] [InlineData("<a b='<'/>", 6)] [InlineData("<a b='1/>", 5)]
    [InlineData("<a>1 < 2</a>", 5)] [InlineData("<a>b & c</a>", 5)] [InlineData("<a>&#x;</a>", 3)] [InlineData("<a>&;</a>", 3)] [InlineData("<a>&#", 3)] [InlineData("<a>&", 3)]
    [InlineData("<a><!-- </a>", 3)] [InlineData("<a><![CDATA[</a>", 3)] [InlineData("<!DOCTYPE a [", 0)] [InlineData("<!-- c -->", 10)] [InlineData(" <?xml version='1.0'?><a/>", 1)] [InlineData("<", 0)]
    public void ReportsErrorPosition(string t, int at) => Assert.Equal(at, XmlOutline.Parse(t).Error!.Offset);

    [Fact] public void KeepsStructureBeforeError() => Assert.Equal(2, XmlOutline.Parse("<a><b>1</b><c><d>").Root!.Children.Count);
    [Fact] public void DeepNestingIsAnErrorNotACrash() => Assert.NotNull(XmlOutline.Parse(string.Concat(Enumerable.Repeat("<a>", 200_000))).Error);

    [Fact] public void FormatIndentsElementsAndKeepsText()
    {
        const string t = "<?xml version='1.0'?><!-- top --><!DOCTYPE a [<!ENTITY x \"y\">]><a  b = '1'><!-- c --><d>x &amp; <i>y</i> z</d><e/><f> </f><g><h>1</h></g>\n\n\n<p xml:space=\"preserve\"> <q/> </p><r><![CDATA[ > ]]></r></a>\n";
        var f = XmlOutline.Format(t, "  ", "\n");
        Assert.Equal("<?xml version='1.0'?>\n<!-- top -->\n<!DOCTYPE a [<!ENTITY x \"y\">]>\n<a  b = '1'> <!-- c -->\n  <d>x &amp; <i>y</i> z</d>\n  <e/>\n  <f> </f>\n  <g>\n    <h>1</h>\n  </g>\n\n  <p xml:space=\"preserve\"> <q/> </p>\n  <r><![CDATA[ > ]]></r>\n</a>\n", f);
        Assert.Equal(f, XmlOutline.Format(f, "  ", "\n"));
    }

    [Fact] public void FormatMovesAttributeLinesAlongWithTheirTag() =>
        Assert.Equal("<a>\r\n  <b>\r\n    <c x='1'\r\n       y='2\r\n            3' />\r\n  </b>\r\n</a>",
            XmlOutline.Format("<a>\r\n    <b>\r\n        <c x='1'\r\n           y='2\r\n            3' />\r\n    </b>\r\n</a>", "  ", "\r\n"));

    [Fact] public void FormatIsLosslessOnRandomXml()
    {
        var rnd = new Random(1);
        string Gen(int d) => (d > 4 ? rnd.Next(5) : rnd.Next(9)) switch
        {
            0 => "<e/>", 1 => "<t>a &lt; b</t>", 2 => "<!-- <x> ' -->", 3 => "<?p '> ?>", 4 => "<c k='>' l=\"'/\"><![CDATA[ </c> ]]></c>",
            5 => "<m> mixed " + Gen(d + 1) + " </m>",
            _ => "<n>" + string.Concat(Enumerable.Range(0, rnd.Next(4)).Select(_ => Gen(d + 1) + new[] { "", "\n", " ", "\n\n  " }[rnd.Next(4)])) + "</n>"
        };
        for (int i = 0; i < 1000; i++)
        {
            var x = "<r>" + Gen(0) + Gen(0) + "</r>";
            var f = XmlOutline.Format(x, "\t", "\n");
            Assert.Null(XmlOutline.Parse(f).Error);
            Assert.True(System.Xml.Linq.XNode.DeepEquals(System.Xml.Linq.XDocument.Parse(x), System.Xml.Linq.XDocument.Parse(f)), x + "\n=>\n" + f);
            Assert.Equal(f, XmlOutline.Format(f, "\t", "\n"));
        }
    }

    [Fact] public void AgreesWithDotNetOnDamagedXml()
    {
        const string good = "<r a='1'>\n <b c=\"x\">t &lt; u</b><b/><d><![CDATA[&]]></d><!-- n -->\n</r>";
        var rnd = new Random(1);
        for (int i = 0; i < 3000; i++)
        {
            var t = good; // changes that only touch the markup, where both must agree
            for (int k = rnd.Next(1, 3); k > 0; k--) { int p = rnd.Next(t.Length); t = rnd.Next(2) == 0 ? t.Remove(p, 1) : t.Insert(p, "<>/='\"& b"[rnd.Next(9)].ToString()); }
            bool ok; try { System.Xml.Linq.XDocument.Parse(t); ok = true; } catch (System.Xml.XmlException) { ok = false; }
            var r = XmlOutline.Parse(t);
            if (ok) Assert.True(r.Error == null, t + " => " + r.Error?.Message);
            if (r.Error == null && !ok) Assert.Matches("]]>|--|&", t); // rules this outline does not check
        }
    }
}

public class CsvTests
{
    static string Apply(string t, params TextEdit?[] e) { foreach (var x in e.Where(x => x != null).OrderByDescending(x => x!.Offset)) t = t.Remove(x!.Offset, x.Length).Insert(x.Offset, x.Text); return t; }

    [Theory]
    [InlineData("a;b;c\n1,5;2;3\n1,5;2;3", ';')] [InlineData("a,b\n1,2", ',')] [InlineData("a\tb\n1\t2", '\t')] [InlineData("a|b\n1|2", '|')] [InlineData("\"x;y;z\",b\n1,2", ',')]
    public void Detects(string t, char d) => Assert.Equal(d, CsvTable.DetectDelimiter(t));

    [Fact] public void ParsesQuotesBreaksAndUnevenRows()
    {
        var t = CsvTable.Parse("a,b,c\r\n\"x, \"\"y\"\"\",\"l1\r\nl2\",\r\n1\r\n");
        Assert.Equal(3, t.Rows.Count); Assert.Equal(3, t.ColumnCount);
        Assert.Equal("x, \"y\"", t[1, 0]); Assert.Equal("l1\r\nl2", t[1, 1]); Assert.Equal("", t[1, 2]); Assert.Equal(3, t.Rows[1].Length);
        Assert.Equal("1", t[2, 0]); Assert.Equal("", t[2, 2]);
    }

    [Fact] public void EditTouchesOnlyTheCell()
    {
        const string s = "a;b\r\n\"1\";  2\r\n3;4\r\n";
        var t = CsvTable.Parse(s);
        Assert.Equal("a;b\r\n\"9\";  2\r\n3;4\r\n", Apply(s, t.SetCell(1, 0, "9")));
        Assert.Equal("a;b\r\n\"1\";  2\r\n3;\"x;\"\"y\"\r\n", Apply(s, t.SetCell(2, 1, "x;\"y")));
        Assert.Null(t.SetCell(1, 0, "1"));
    }

    [Fact] public void EditPastEndOfShortRowPadsIt() => Assert.Equal("a,b,c\n1,,x\n", Apply("a,b,c\n1\n", CsvTable.Parse("a,b,c\n1\n").SetCell(1, 2, "x")));

    [Fact] public void RowsAndColumns()
    {
        const string s = "a,b\n1,2\n3,4";
        var t = CsvTable.Parse(s);
        Assert.Equal("a,b\n3,4", Apply(s, t.DeleteRows([1]).ToArray()));
        Assert.Equal("a,b\n1,2\n3,4\n,", Apply(s, t.InsertRow(3)));
        Assert.Equal("a,b\n,\n1,2\n3,4", Apply(s, t.InsertRow(1)));
        Assert.Equal("a\n1\n3", Apply(s, t.DeleteColumn(1).ToArray()));
        Assert.Equal("b\n2\n4", Apply(s, t.DeleteColumn(0).ToArray()));
        Assert.Equal("a,,b\n1,,2\n3,,4", Apply(s, t.InsertColumn(1).ToArray()));
        Assert.Equal("a,b,\n1,2,\n3,4,", Apply(s, t.InsertColumn(2).ToArray()));
    }

    [Fact] public void SortsNumbersAsNumbersBlanksLast()
    {
        var t = CsvTable.Parse("n\n10\n9\n\"\"\n-2");
        Assert.Equal([4, 2, 1, 3], t.View(1, null, 0, false));
        Assert.Equal([1, 2, 4, 3], t.View(1, null, 0, true).ToArray());
    }

    [Fact] public void SortsDecimalComma()
    {
        var t = CsvTable.Parse("n;x\n1.234,5;a\n99,25;b\n100,00;c");
        Assert.True(t.IsNumericColumn(0, 1));
        Assert.Equal([2, 3, 1], t.View(1, null, 0, false));
        Assert.Equal([3], t.View(1, "C", -1, false));
    }

    [Fact] public void ClipboardRoundTrip()
    {
        string[][] rows = [["a", "b\"c"], ["l1\nl2", "x\ty"]];
        Assert.Equal(rows, CsvTable.ParseClipboard(CsvTable.ToClipboard(rows)));
    }

    [Fact] public void RandomEditsMatchAModel()
    {
        var rnd = new Random(7);
        string[] vals = ["", "a", "x,y", "q\"q", " pad ", "l\nm", "æøå"];
        for (int round = 0; round < 200; round++)
        {
            int cols = rnd.Next(2, 5);
            var model = Enumerable.Range(0, rnd.Next(2, 6)).Select(_ => Enumerable.Range(0, cols).Select(_ => "v" + rnd.Next(9)).ToList()).ToList();
            var text = string.Join("\n", model.Select(r => string.Join(",", r)));
            for (int k = 0; k < 15; k++)
            {
                var t = CsvTable.Parse(text, ',');
                int r = rnd.Next(model.Count), c = rnd.Next(cols);
                switch (rnd.Next(4))
                {
                    case 0 when model.Count > 2: text = Apply(text, t.DeleteRows([r]).ToArray()); model.RemoveAt(r); break;
                    case 1: text = Apply(text, t.InsertRow(r)); model.Insert(r, Enumerable.Repeat("", cols).ToList()); break;
                    default: var v = vals[rnd.Next(vals.Length)]; text = Apply(text, t.SetCell(r, c, v)); model[r][c] = v; break;
                }
                var now = CsvTable.Parse(text, ',');
                Assert.Equal(model, now.Rows.Select((x, i) => x.Select((_, j) => now[i, j]).ToList()).ToList());
            }
        }
    }

    [Fact] public void ColumnNames() { Assert.Equal("Z", CsvTable.ColumnName(25)); Assert.Equal("AA", CsvTable.ColumnName(26)); }
}

public class TextTests
{
    [Fact] public void EncodingsRoundTrip()
    {
        foreach (var e in FileEncoding.All.Where(e => e.CodePage is not 1251 and not 1250))
        {
            var b = TextFile.Encode("Rødgrød\r\n", e);
            Assert.Equal("Rødgrød\r\n", TextFile.DecodeAs(b, e));
            if (e.Bom) Assert.Equal(e, TextFile.Decode(b).Encoding);
        }
        Assert.Equal(FileEncoding.Windows1252, TextFile.Decode([0x52, 0xF8, 0x64]).Encoding);
        Assert.Equal(FileEncoding.Utf8, TextFile.Decode(Encoding.UTF8.GetBytes("ø")).Encoding);
    }

    [Fact] public void NeverLosesCharactersSilently() => Assert.Throws<EncoderFallbackException>(() => TextFile.Encode("日本", FileEncoding.Windows1252));

    [Fact] public void Search()
    {
        Assert.Equal(2, TextOps.FindAll("cat Cat concat", new("cat", false, true, false)).Count);
        Assert.Equal(2, TextOps.FindAll("a.b\r\na.b\r\n", new(@"\.b$", true, false, true)).Count);
        Assert.Equal("b-a", TextOps.ReplaceAll("a-b", new(@"(\w)-(\w)", true, false, true), "$2-$1", out int n)); Assert.Equal(1, n);
        Assert.Equal("$1", TextOps.ReplaceAll("x", new("x", true, false, false), "$1", out _));
        Assert.Equal("a\nb", TextOps.ReplaceAll("a,b", new(",", true, false, true), @"\n", out _));
        Assert.ThrowsAny<ArgumentException>(() => TextOps.BuildRegex(new("(", true, false, true)));
    }

    [Fact] public void Comments()
    {
        string[] l = ["  a", "", "    b"];
        var c = TextOps.ToggleComment(l, "//", null).ToArray();
        Assert.Equal(["  // a", "", "  //   b"], c);
        Assert.Equal(l, TextOps.ToggleComment(c, "//", null));
        Assert.Equal(["<!-- x -->"], TextOps.ToggleComment(["x"], "<!--", "-->"));
        Assert.Equal(["x"], TextOps.ToggleComment(["<!-- x -->"], "<!--", "-->"));
        Assert.Equal(["a"], TextOps.ToggleComment(["rem a"], "REM", null));
    }

    [Fact] public void Sequences()
    {
        string S(Func<int, string> f, int n) => string.Join(" ", Enumerable.Range(0, n).Select(f));
        Assert.Equal("1 1 3 3", S(TextOps.Sequence(1, 2, 2, false, false, 4), 4));
        Assert.Equal("-1 00 01".Replace("00", "0").Replace("01", "1"), S(TextOps.Sequence(-1, 1, 1, false, false, 3), 3));
        Assert.Equal("0F 10", S(TextOps.Sequence(15, 1, 1, true, true, 2), 2));
    }

    [Fact] public void Eol() { Assert.Equal("Mixed", TextFile.EolName("a\r\nb\n")); Assert.Equal("a\nb\nc", TextFile.ConvertEol("a\r\nb\rc", "\n")); }

    [Theory] [InlineData("x.PS1", "powershell")] [InlineData("a.bat", "bat")] [InlineData("q.sql", "sql")] [InlineData("m.rs", "rust")] [InlineData("README.md", "markdown")] [InlineData("Dockerfile", "dockerfile")] [InlineData("Cargo.toml", "toml")] [InlineData("d.tsv", "csv")]
    public void LanguageByName(string f, string id) => Assert.Equal(id, Languages.ForFile(f).Id);

    [Fact] public void EveryLanguageHasAGrammar()
    {
        foreach (var l in Languages.All.Where(l => l.Scope != null)) Assert.True(Grammars.Instance.GetGrammar(l.Scope!) != null, l.Name);
    }

    [Fact] public void FindsSymbols()
    {
        string[] Names(string t, string id) => Symbols.Find(t, Languages.ById(id)).Select(s => s.Name).ToArray();
        Assert.Equal(["Lexer<'a>", "new", "next"], Names("impl<'a> Lexer<'a> {\n  pub fn new() -> Self {}\n  fn next(&mut self) {}\n}", "rust"));
        Assert.Equal(["Display for X"], Names("impl<T: Fn() -> u8> Display for X {", "rust"));
        Assert.Equal(["dbo.T", "V"], Names("create table dbo.T (a int)\nCREATE VIEW V as", "sql"));
        Assert.Equal(["A", "B"], Names("# A\n```\n# no\n```\n## B", "markdown"));
        Assert.Equal(["C", "Run"], Names("public class C\n{\n    public void Run(int a)\n    {\n        if (x) { return Foo(1); }\n        foreach (var y in z) {}\n    }\n}", "csharp"));
        Assert.Equal(["Get-X"], Names("function Get-X {\n}", "powershell"));
        Assert.Equal(["loop"], Names("goto :eof\n:loop\n:: note\n", "bat"));
    }

    [Fact] public void FoldsIgnoreStringsAndComments()
    {
        var f = Folds.Find("fn a() { // }\n  let s = \"}\";\n  let c = 'x';\n}\n", Languages.ById("rust"));
        Assert.Single(f); Assert.Equal(7, f[0].Start);
        Assert.Equal(2, Folds.Find("<a>\n<b x='>'>\n</b>\n<br/>\n</a>", Languages.ById("xml")).Count);
        Assert.Equal(2, Folds.Find("def a():\n  if x:\n    y\n\nz", Languages.ById("python")).Count);
    }
}

public class RegressionTests
{
    [Theory]
    [InlineData("[1 // one\n, 2]")] [InlineData("{\"a\" // key\n: 1, // x\n\"b\": 2 // last\n}")] [InlineData("[ // first\n 1, /* two */ 2]")]
    public void FormatKeepsPunctuationOutOfComments(string t)
    {
        var f = JsonOutline.Format(t, "  ", "\n");
        Assert.Null(JsonOutline.Parse(f).Error);
        Assert.Equal(JsonOutline.Minify(t), JsonOutline.Minify(f));
        Assert.Equal(f, JsonOutline.Format(f, "  ", "\n"));
    }

    [Theory]
    [InlineData("\"l1\nl2\",b\r\n1,2\r\n", "\r\n")] [InlineData("a,b\n1,2", "\n")] [InlineData("a,b\r1,2\r", "\r")]
    public void NewRowsUseTheLineEndingOfTheFile(string t, string eol)
    {
        var table = CsvTable.Parse(t);
        Assert.Equal(eol, table.NewLine);
        var e = table.InsertRow(table.Rows.Count);
        Assert.Equal(table.Rows.Count + 1, CsvTable.Parse(t.Insert(e.Offset, e.Text)).Rows.Count);
    }

    [Theory]
    [InlineData(@"C:\foo\a.txt", @"C:\foo", true)] [InlineData(@"C:\foobar\a.txt", @"C:\foo", false)] [InlineData(@"c:\FOO\a.txt", @"C:\foo\", true)] [InlineData(@"C:\a.txt", @"C:\", true)]
    public void PathsInsideAFolder(string path, string folder, bool inside) => Assert.Equal(inside, Folders.IsUnder(path, folder));

    [Fact] public void PathsBelowAFolder()
    {
        Assert.Equal("", Folders.Below(@"C:\foo", @"C:\foo")); Assert.Equal(@"x\y", Folders.Below(@"C:\foo\x\y", @"C:\foo"));
        Assert.Equal(@"C:\foobar", Folders.Below(@"C:\foobar", @"C:\foo")); Assert.Equal("x", Folders.Below(@"C:\x", @"C:\"));
    }

    [Fact] public void WalkSkipsBuildOutputAndSurvivesMissingFolders() => InTemp(dir =>
    {
        foreach (var f in new[] { @"a.txt", @"sub\b.txt", @"bin\c.txt", @"gone\d.txt" }) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!); File.WriteAllText(Path.Combine(dir, f), ""); }
        var seen = new List<string>();
        foreach (var f in Folders.Walk(dir)) { seen.Add(Path.GetFileName(f)); if (seen.Count == 1) Directory.Delete(Path.Combine(dir, "gone"), true); }
        Assert.Equal(["a.txt", "b.txt"], seen);
        Assert.Empty(Folders.Walk(Path.Combine(dir, "nothing")));
    });

    [Fact] public void PortableDataSurvivesUpdates() => InTemp(dir =>
    {
        var app = Directory.CreateDirectory(Path.Combine(dir, "current")).FullName;
        Assert.Null(Store.PortableDir(app + "\\"));
        File.WriteAllText(Path.Combine(app, "portable"), "");
        Assert.Equal(Path.Combine(app, "data"), Store.PortableDir(app)); // an ordinary folder that happens to have this name
        File.WriteAllText(Path.Combine(dir, "Update.exe"), "");
        Assert.Null(Store.PortableDir(app)); // Velopack replaces this folder, so nothing in it counts
        File.WriteAllText(Path.Combine(dir, ".portable"), "");
        Assert.Equal(Path.Combine(dir, "data"), Store.PortableDir(app + "\\"));
    });

    [Fact] public void FilesSentBeforeTheWindowIsReadyAreOpenedLater()
    {
        SingleInstance.Deliver(new() { Files = ["a"] }); SingleInstance.Deliver(new() { Files = ["b"] });
        var got = new List<string>();
        SingleInstance.Handle(c => got.AddRange(c.Files));
        SingleInstance.Deliver(new() { Files = ["c"] });
        Assert.Equal(["a", "b", "c"], got);
    }

    static void InTemp(Action<string> test)
    {
        var dir = Directory.CreateTempSubdirectory("kt").FullName;
        try { test(dir); } finally { Directory.Delete(dir, true); }
    }
}
