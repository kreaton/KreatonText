using System.Text;
using System.Text.RegularExpressions;

namespace KreatonText.Core;

public enum XmlKind { Element, Attribute, Text }

/// <summary>An XML element, attribute or piece of text together with its exact position in the source text.</summary>
public sealed class XmlNode
{
    public XmlNode? Parent { get; init; }
    public XmlKind Kind { get; init; }
    public string Name { get; init; } = "";
    /// <summary>The number among the siblings with the same name, from 1 as in XPath.</summary>
    public int Position { get; set; } = 1;
    /// <summary>Whether there are more siblings with this name, so a path needs the number.</summary>
    public bool Repeated { get; set; }
    public int Start { get; init; }
    public int End { get; set; }
    /// <summary>The value between the quotes, or the text. An element has one when text is all it contains.</summary>
    public int ValueStart { get; set; } = -1;
    public int ValueEnd { get; set; }
    public bool HasValue => ValueStart >= 0;
    public bool IsCData { get; set; }
    /// <summary>The attributes of an element, from after its name to before the end of the tag.</summary>
    public int AttributesStart { get; init; }
    public int AttributesEnd { get; set; }
    public List<XmlNode> Children { get; } = new();

    public string Label => Kind switch { XmlKind.Attribute => "@" + Name, XmlKind.Text => "text()", _ => Name };

    /// <summary>The label with its number when siblings have the same name.</summary>
    public string PathSegment => Repeated ? $"{Label}[{Position}]" : Label;

    /// <summary>XPath, e.g. /project/item[2]/@name.</summary>
    public string Path => Join(n => n.PathSegment);

    /// <summary>Like the path, but it stays the same when a sibling is added after this node. The root is always "$".</summary>
    public string Id => Parent == null ? "$" : Join(n => n.Parent == null ? "$" : $"{n.Label}[{n.Position}]");

    string Join(Func<XmlNode, string> segment)
    {
        var parts = new Stack<string>();
        for (var n = this; n != null; n = n.Parent) parts.Push("/" + segment(n));
        return string.Concat(parts);
    }

    /// <summary>The innermost node covering an offset.</summary>
    public XmlNode Find(int offset)
    {
        var node = this;
        while (true)
        {
            // Children are in source order, so binary search for the last one starting at or before offset.
            int lo = 0, hi = node.Children.Count - 1, hit = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (node.Children[mid].Start <= offset) { hit = mid; lo = mid + 1; } else hi = mid - 1;
            }
            if (hit < 0 || node.Children[hit].End < offset) return node;
            node = node.Children[hit];
        }
    }
}

public sealed record XmlParseResult(XmlNode? Root, ParseError? Error);

/// <summary>
/// Position-tracking XML parser. Everything read before an error is kept, so the structure stays usable while the user
/// is in the middle of typing. Comments, processing instructions and the DOCTYPE are skipped, and no DTD is ever loaded.
/// </summary>
public static partial class XmlOutline
{
    public const int MaxDepth = 1000;

    public static XmlParseResult Parse(string text) => new Parser(text).Run();

    static bool At(string s, int i, string t) => string.CompareOrdinal(s, i, t, 0, t.Length) == 0;

    /// <summary>Where the DOCTYPE that starts at i ends, or -1.</summary>
    static int DocTypeEnd(string s, int i)
    {
        bool inside = false; // between [ and ], where the declarations have a '>' of their own
        for (i += 9; i < s.Length; i++)
        {
            char c = s[i];
            int e = i;
            if (At(s, i, "<!--")) { e = s.IndexOf("-->", i + 4, StringComparison.Ordinal); if (e >= 0) e += 2; }
            else if (At(s, i, "<?")) { e = s.IndexOf("?>", i, StringComparison.Ordinal); if (e >= 0) e++; }
            else if (c is '"' or '\'') e = s.IndexOf(c, i + 1);
            else if (c == '[') inside = true;
            else if (c == ']') inside = false;
            else if (c == '>' && !inside) return i + 1;
            if (e < 0) return -1;
            i = e;
        }
        return -1;
    }

    // ---- Formatting. Only moves the white space between tags, so text, attributes, entities and comments survive. ----

    enum TokenKind { Open, Close, Empty, Text, CData, Comment, Other }

    /// <param name="Lines">For text that is only white space: the line breaks in it. Otherwise -1.</param>
    record struct Token(TokenKind Kind, int Start, int End, int Lines = -1);

    /// <summary>
    /// Puts each element on a line of its own, indented by its depth. An element that contains text, or has
    /// xml:space="preserve", keeps its content exactly, because white space can mean something there.
    /// The text must be well-formed.
    /// </summary>
    public static string Format(string text, string indent, string newline)
    {
        var tokens = Tokens(text);

        // For each start tag its end tag, and whether the content must stay as it is
        var close = new int[tokens.Count];
        var keep = new bool[tokens.Count];
        var open = new Stack<(int Token, bool Nodes)>();
        for (int t = 0; t < tokens.Count; t++)
        {
            var k = tokens[t];
            if (k.Kind == TokenKind.Close) { var (o, nodes) = open.Pop(); close[o] = t; keep[o] |= !nodes; }
            else if (open.Count > 0)
            {
                if (k.Kind == TokenKind.CData || k is { Kind: TokenKind.Text, Lines: < 0 }) keep[open.Peek().Token] = true;
                else if (k.Kind != TokenKind.Text) { var (o, _) = open.Pop(); open.Push((o, true)); }
            }
            if (k.Kind == TokenKind.Open) { open.Push((t, false)); keep[t] = KeepsSpace().IsMatch(text.AsSpan(k.Start, k.End - k.Start)); }
        }

        var sb = new StringBuilder(text.Length * 2);
        if (text.StartsWith('\uFEFF')) sb.Append('\uFEFF');
        int depth = 0, lines = 1;
        bool first = true, afterOther = false;
        for (int t = 0; t < tokens.Count; t++)
        {
            var k = tokens[t];
            if (k.Kind == TokenKind.Text) { lines = k.Lines; continue; }
            if (k.Kind == TokenKind.Close) depth--;
            if (!first)
            {
                // A comment after something on the same line stays there. One empty line between elements is kept.
                if (k.Kind == TokenKind.Comment && lines == 0 && !afterOther) sb.Append(' ');
                else
                {
                    if (lines > 1 && k.Kind != TokenKind.Close && tokens[t - 2].Kind != TokenKind.Open) sb.Append(newline);
                    sb.Append(newline); Indent();
                }
            }
            first = false;
            afterOther = k.Kind == TokenKind.Other;
            lines = 0;
            if (k.Kind is TokenKind.Open or TokenKind.Empty or TokenKind.Comment) Aligned(k); else sb.Append(text, k.Start, k.End - k.Start);
            if (k.Kind != TokenKind.Open) continue;
            if (!keep[t]) { depth++; continue; }
            sb.Append(text, k.End, tokens[close[t]].End - k.End);
            t = close[t];
        }
        if (text.EndsWith('\n')) sb.Append(newline);
        return sb.ToString();

        void Indent() { for (int d = 0; d < depth; d++) sb.Append(indent); }

        // The next lines of a tag or comment move along with its first line. Attribute values are left alone.
        void Aligned(Token k)
        {
            int line = k.Start;
            while (line > 0 && text[line - 1] is ' ' or '\t') line--;
            var old = text.AsSpan(line, k.Start - line);
            bool alone = line == 0 || text[line - 1] is '\n' or '\r';
            char quote = '\0';
            for (int i = k.Start; i < k.End; i++)
            {
                char c = text[i];
                sb.Append(c);
                if (k.Kind != TokenKind.Comment) { if (quote != 0) { if (c == quote) quote = '\0'; } else if (c is '"' or '\'') quote = c; }
                if (c == '\n' && quote == 0 && alone && text.AsSpan(i + 1, k.End - i - 1).StartsWith(old)) { Indent(); i += old.Length; }
            }
        }
    }

    [GeneratedRegex("""\sxml:space\s*=\s*["']preserve["']""")] private static partial Regex KeepsSpace();

    static List<Token> Tokens(string s)
    {
        var list = new List<Token>();
        int i = s.StartsWith('\uFEFF') ? 1 : 0;
        while (i < s.Length)
        {
            int st = i;
            if (s[i] != '<')
            {
                i = s.IndexOf('<', i);
                if (i < 0) i = s.Length;
                var text = s.AsSpan(st, i - st);
                list.Add(new(TokenKind.Text, st, i, text.IsWhiteSpace() ? text.Count('\n') : -1));
                continue;
            }
            int To(string end, int from) { int e = s.IndexOf(end, from, StringComparison.Ordinal); return e < 0 ? s.Length : e + end.Length; }
            TokenKind kind;
            if (At(s, i, "<!--")) { kind = TokenKind.Comment; i = To("-->", i + 4); }
            else if (At(s, i, "<![CDATA[")) { kind = TokenKind.CData; i = To("]]>", i); }
            else if (At(s, i, "<?")) { kind = TokenKind.Other; i = To("?>", i); }
            else if (At(s, i, "<!")) { kind = TokenKind.Other; i = DocTypeEnd(s, i); if (i < 0) i = s.Length; }
            else if (At(s, i, "</")) { kind = TokenKind.Close; i = To(">", i); }
            else
            {
                char q = '\0';
                for (i++; i < s.Length && (q != 0 || s[i] != '>'); i++)
                    if (q != 0) { if (s[i] == q) q = '\0'; } else if (s[i] is '"' or '\'') q = s[i];
                i = Math.Min(i + 1, s.Length);
                kind = s[i - 2] == '/' ? TokenKind.Empty : TokenKind.Open;
            }
            list.Add(new(kind, st, i));
        }
        return list;
    }

    sealed class ParseException(int offset, string message) : Exception(message)
    {
        public int Offset { get; } = offset;
    }

    sealed class Parser(string s)
    {
        int _i, _depth;
        XmlNode? _root, _cur;
        /// <summary>For each open element, the first child and the number of children with each name.</summary>
        readonly Stack<Dictionary<string, (XmlNode First, int Count)>> _names = new();

        public XmlParseResult Run()
        {
            try
            {
                if (s.StartsWith('\uFEFF')) _i++;
                if (string.IsNullOrWhiteSpace(s[_i..])) return new(null, null);
                int first = _i;
                while (_i < s.Length)
                {
                    if (s[_i] != '<') Text();
                    else if (At("<!--")) { int st = _i; _i += 4; SkipPast("-->", st, "This comment is never closed"); }
                    else if (At("<![CDATA[")) CData();
                    else if (At("<!DOCTYPE")) DocType();
                    else if (At("<?"))
                    {
                        int st = _i;
                        if (At("<?xml") && st != first && st + 5 < s.Length && char.IsWhiteSpace(s[st + 5])) throw new ParseException(st, "The XML declaration must come first in the file");
                        SkipPast("?>", st, "This '<?' is never closed");
                    }
                    else if (At("</")) CloseTag();
                    else OpenTag();
                }
                if (_cur != null) throw new ParseException(_cur.Start, $"<{_cur.Name}> is never closed");
                if (_root == null) throw new ParseException(s.Length, "There is no root element");
                return new(_root, null);
            }
            catch (ParseException e)
            {
                for (var n = _cur; n != null; n = n.Parent) { n.End = Math.Max(n.End, _i); TakeText(n); }
                return new(_root, new(Math.Min(e.Offset, s.Length), e.Message));
            }
        }

        bool At(string t) => XmlOutline.At(s, _i, t);

        void SkipPast(string end, int start, string error)
        {
            int e = s.IndexOf(end, _i, StringComparison.Ordinal);
            if (e < 0) throw new ParseException(start, error);
            _i = e + end.Length;
        }

        void SkipSpace() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }

        string Name(string what)
        {
            int st = _i;
            if (_i < s.Length && (char.IsLetter(s[_i]) || s[_i] is '_' or ':' || char.IsSurrogate(s[_i])))
                while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] is '_' or ':' or '-' or '.' or '\u00B7' || char.IsSurrogate(s[_i])
                    || char.GetUnicodeCategory(s[_i]) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark)) _i++;
            if (_i == st) throw new ParseException(st, $"Expected {what}");
            return s[st.._i];
        }

        void OpenTag()
        {
            int st = _i++;
            if (_cur == null && _root != null) throw new ParseException(st, "There can be only one root element");
            string name;
            try { name = Name("an element name"); }
            catch (ParseException) { throw new ParseException(st, "Expected an element name after '<'. A '<' in text is written as &lt;"); }
            var n = new XmlNode { Parent = _cur, Kind = XmlKind.Element, Name = name, Start = st, AttributesStart = _i, AttributesEnd = _i, End = _i };
            if (_cur == null) _root = n; else Attach(n);
            _cur = n;
            _names.Push(new());
            if (++_depth > MaxDepth) throw new ParseException(st, $"Nested deeper than {MaxDepth} levels");

            HashSet<string>? seen = null;
            while (true)
            {
                int before = _i;
                SkipSpace();
                if (_i >= s.Length || s[_i] == '<') throw new ParseException(st, $"The tag <{name} is never closed with '>'");
                if (s[_i] == '>') { _i++; return; }
                if (At("/>")) { _i += 2; Close(); return; }
                if (before == _i) throw new ParseException(_i, "Expected a space, '>' or '/>'");
                int a = _i;
                var key = Name("an attribute name, '>' or '/>'");
                if (!(seen ??= new()).Add(key)) throw new ParseException(a, $"The attribute {key} is there twice");
                SkipSpace();
                if (_i >= s.Length || s[_i] != '=') throw new ParseException(_i, $"Expected '=' after the attribute {key}");
                _i++;
                SkipSpace();
                if (_i >= s.Length || s[_i] is not ('"' or '\'')) throw new ParseException(_i, $"The value of {key} must be in quotes");
                int q = _i, end = s.IndexOf(s[q], q + 1);
                if (end < 0) throw new ParseException(q, "This value is never closed");
                int lt = s.IndexOf('<', q, end - q);
                if (lt >= 0) throw new ParseException(lt, "A '<' in a value is written as &lt;");
                CheckReferences(q + 1, end);
                _i = end + 1;
                n.Children.Add(new() { Parent = n, Kind = XmlKind.Attribute, Name = key, Start = a, ValueStart = q + 1, ValueEnd = end, End = _i });
                n.AttributesEnd = n.End = _i;
            }
        }

        void CloseTag()
        {
            int st = _i;
            _i += 2;
            var name = Name("an element name");
            if (_cur == null) { _i = st; throw new ParseException(st, $"</{name}> has no start tag"); }
            if (name != _cur.Name) { _i = st; throw new ParseException(st, $"Expected </{_cur.Name}> here, not </{name}>"); }
            SkipSpace();
            if (_i >= s.Length || s[_i] != '>') throw new ParseException(_i, "Expected '>'");
            _i++;
            Close();
        }

        void Close()
        {
            _cur!.End = _i;
            TakeText(_cur);
            _cur = _cur.Parent;
            _names.Pop();
            _depth--;
        }

        /// <summary>Text that is all an element contains becomes the value of the element itself.</summary>
        static void TakeText(XmlNode n)
        {
            if (n.Children.Count == 0 || n.Children[^1] is not { Kind: XmlKind.Text } text) return;
            if (n.Children.Count > 1 && n.Children[^2].Kind != XmlKind.Attribute) return;
            (n.ValueStart, n.ValueEnd, n.IsCData) = (text.ValueStart, text.ValueEnd, text.IsCData);
            n.Children.RemoveAt(n.Children.Count - 1);
        }

        void Attach(XmlNode n)
        {
            var names = _names.Peek();
            if (names.TryGetValue(n.Label, out var x))
            {
                x.First.Repeated = n.Repeated = true;
                n.Position = x.Count + 1;
                names[n.Label] = (x.First, n.Position);
            }
            else names[n.Label] = (n, 1);
            _cur!.Children.Add(n);
        }

        void Text()
        {
            int a = _i, end = s.IndexOf('<', _i);
            if (end < 0) end = s.Length;
            int b = end;
            while (a < b && char.IsWhiteSpace(s[a])) a++;
            while (b > a && char.IsWhiteSpace(s[b - 1])) b--;
            if (a < b)
            {
                if (_cur == null) throw new ParseException(a, _root == null ? "Unexpected text before the root element" : "Unexpected text after the root element");
                CheckReferences(a, b);
                Attach(new() { Parent = _cur, Kind = XmlKind.Text, Start = a, ValueStart = a, ValueEnd = b, End = b });
            }
            _i = end;
        }

        void CData()
        {
            int st = _i;
            if (_cur == null) throw new ParseException(st, "CDATA must be inside an element");
            SkipPast("]]>", st, "This CDATA section is never closed");
            Attach(new() { Parent = _cur, Kind = XmlKind.Text, IsCData = true, Start = st, ValueStart = st + 9, ValueEnd = _i - 3, End = _i });
        }

        void DocType()
        {
            int st = _i;
            if (_root != null) throw new ParseException(st, "The DOCTYPE must come before the root element");
            int end = DocTypeEnd(s, st);
            _i = end < 0 ? s.Length : end;
            if (end < 0) throw new ParseException(st, "The DOCTYPE is never closed");
        }

        /// <summary>Every '&amp;' must start a reference such as &amp;amp; or &amp;#230;.</summary>
        void CheckReferences(int from, int to)
        {
            for (int a = s.IndexOf('&', from, to - from); a >= 0; a = s.IndexOf('&', a + 1, to - a - 1))
            {
                int p = a + 1, e = s.IndexOf(';', p, to - p);
                bool ok = e > p;
                if (ok && s[p] == '#')
                {
                    bool hex = s[p + 1] == 'x';
                    int d = p + (hex ? 2 : 1);
                    ok = d < e;
                    for (; ok && d < e; d++) ok = hex ? char.IsAsciiHexDigit(s[d]) : char.IsAsciiDigit(s[d]);
                }
                else for (int d = p; ok && d < e; d++) ok = char.IsLetterOrDigit(s[d]) || s[d] is '_' or ':' or '-' or '.';
                if (!ok) throw new ParseException(a, "A '&' in text is written as &amp;");
            }
        }
    }
}
