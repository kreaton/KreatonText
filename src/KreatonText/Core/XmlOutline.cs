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
public static class XmlOutline
{
    public const int MaxDepth = 1000;

    public static XmlParseResult Parse(string text) => new Parser(text).Run();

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

        bool At(string t) => string.CompareOrdinal(s, _i, t, 0, t.Length) == 0;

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
            bool inside = false; // between [ and ], where the declarations have a '>' of their own
            for (_i += 9; _i < s.Length; _i++)
            {
                char c = s[_i];
                if (At("<!--")) { int e = s.IndexOf("-->", _i + 4, StringComparison.Ordinal); if (e < 0) break; _i = e + 2; }
                else if (At("<?")) { int e = s.IndexOf("?>", _i, StringComparison.Ordinal); if (e < 0) break; _i = e + 1; }
                else if (c is '"' or '\'') { int e = s.IndexOf(c, _i + 1); if (e < 0) break; _i = e; }
                else if (c == '[') inside = true;
                else if (c == ']') inside = false;
                else if (c == '>' && !inside) { _i++; return; }
            }
            _i = s.Length;
            throw new ParseException(st, "The DOCTYPE is never closed");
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
