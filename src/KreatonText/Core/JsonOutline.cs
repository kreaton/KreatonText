using System.Text;

namespace KreatonText.Core;

public enum JsonKind { Object, Array, String, Number, Boolean, Null }

/// <summary>A JSON value together with its exact position in the source text.</summary>
public sealed class JsonNode
{
    public JsonNode? Parent { get; init; }
    public string? Key { get; init; }
    public int Index { get; init; }
    public JsonKind Kind { get; set; }
    /// <summary>Start of the key if there is one, otherwise start of the value.</summary>
    public int Start { get; init; }
    public int ValueStart { get; set; }
    public int End { get; set; }
    public List<JsonNode> Children { get; } = new();
    public bool IsContainer => Kind is JsonKind.Object or JsonKind.Array;

    /// <summary>JSONPath, e.g. $.servers[2]["host name"].</summary>
    public string Path
    {
        get
        {
            var parts = new Stack<string>();
            for (var n = this; n.Parent != null; n = n.Parent) parts.Push(n.PathSegment);
            return "$" + string.Concat(parts);
        }
    }

    public string PathSegment => Key == null ? $"[{Index}]"
        : IsIdentifier(Key) ? "." + Key
        : "['" + Key.Replace("\\", "\\\\").Replace("'", "\\'") + "']";

    public string Label => Parent == null ? "$" : Key ?? $"[{Index}]";

    static bool IsIdentifier(string s)
    {
        if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
        foreach (var c in s) if (!char.IsLetterOrDigit(c) && c != '_') return false;
        return true;
    }

    /// <summary>The innermost node covering an offset.</summary>
    public JsonNode Find(int offset)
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

/// <summary>What is wrong with a JSON or XML text, and where.</summary>
public sealed record ParseError(int Offset, string Message);

public sealed record JsonParseResult(JsonNode? Root, ParseError? Error);

/// <summary>
/// Position-tracking JSON parser. Accepts comments and trailing commas (JSONC), and several
/// top-level values (JSON Lines) when asked. Everything read before an error is kept, so the
/// structure stays usable while the user is in the middle of typing.
/// </summary>
public static class JsonOutline
{
    public const int MaxDepth = 1000;

    public static JsonParseResult Parse(string text, bool jsonLines = false)
    {
        var p = new Parser(text);
        return p.Run(jsonLines);
    }

    sealed class ParseException(int offset, string message) : System.Exception(message)
    {
        public int Offset { get; } = offset;
    }

    sealed class Parser(string s)
    {
        int _i;

        public JsonParseResult Run(bool lines)
        {
            JsonNode? root = null;
            try
            {
                SkipTrivia();
                if (_i >= s.Length) return new(null, null);
                if (!lines)
                {
                    root = Value(null, null, 0, _i, n => root = n);
                    SkipTrivia();
                    if (_i < s.Length) throw new ParseException(_i, "Unexpected text after the end of the JSON value");
                }
                else
                {
                    root = new JsonNode { Kind = JsonKind.Array, Start = 0, ValueStart = 0, End = s.Length };
                    for (int n = 0; _i < s.Length; n++) { Value(root, null, n, _i, root.Children.Add); SkipTrivia(); }
                }
                return new(root, null);
            }
            catch (ParseException e) { return new(root, new ParseError(System.Math.Min(e.Offset, s.Length), e.Message)); }
        }

        /// <summary>Iterative, so deeply nested input cannot overflow the stack.</summary>
        JsonNode Value(JsonNode? parent, string? key, int index, int start, System.Action<JsonNode> attach)
        {
            var top = Open(parent, key, index, start, attach);
            if (!top.IsContainer) return top;
            var cur = top;
            int depth = 1;
            try
            {
                while (true)
                {
                    char close = cur.Kind == JsonKind.Object ? '}' : ']';
                    SkipTrivia();
                    if (_i >= s.Length) throw new ParseException(cur.ValueStart, $"This '{(close == '}' ? '{' : '[')}' is never closed");
                    if (s[_i] == close)
                    {
                        cur.End = ++_i;
                        if (cur == top) return top;
                        cur = cur.Parent!;
                        depth--;
                        AfterItem(cur);
                        continue;
                    }
                    int itemStart = _i;
                    string? k = null;
                    if (cur.Kind == JsonKind.Object)
                    {
                        if (s[_i] != '"') throw new ParseException(_i, "Expected a property name in double quotes");
                        k = String();
                        SkipTrivia();
                        if (_i >= s.Length || s[_i] != ':') throw new ParseException(_i, "Expected ':' after the property name");
                        _i++;
                        SkipTrivia();
                    }
                    var child = Open(cur, k, cur.Children.Count, itemStart, cur.Children.Add);
                    if (child.IsContainer)
                    {
                        if (++depth > MaxDepth) throw new ParseException(child.ValueStart, $"Nested deeper than {MaxDepth} levels");
                        cur = child;
                    }
                    else AfterItem(cur);
                }
            }
            catch (ParseException) { for (var n = cur; n != null; n = n.Parent) n.End = System.Math.Max(n.End, _i); throw; }
        }

        void AfterItem(JsonNode container)
        {
            SkipTrivia();
            if (_i >= s.Length) return; // reported as an unclosed container by the caller
            char close = container.Kind == JsonKind.Object ? '}' : ']';
            if (s[_i] == ',') _i++;
            else if (s[_i] != close) throw new ParseException(_i, $"Expected ',' or '{close}'");
        }

        JsonNode Open(JsonNode? parent, string? key, int index, int start, System.Action<JsonNode> attach)
        {
            if (_i >= s.Length) throw new ParseException(_i, "Expected a value");
            var n = new JsonNode { Parent = parent, Key = key, Index = index, Start = start, ValueStart = _i };
            char c = s[_i];
            switch (c)
            {
                case '{': n.Kind = JsonKind.Object; _i++; break;
                case '[': n.Kind = JsonKind.Array; _i++; break;
                case '"': n.Kind = JsonKind.String; String(); break;
                case 't': Word("true"); n.Kind = JsonKind.Boolean; break;
                case 'f': Word("false"); n.Kind = JsonKind.Boolean; break;
                case 'n': Word("null"); n.Kind = JsonKind.Null; break;
                default:
                    if (c != '-' && !char.IsAsciiDigit(c)) throw new ParseException(_i, "Expected a value");
                    Number(); n.Kind = JsonKind.Number; break;
            }
            n.End = _i;
            attach(n);
            return n;
        }

        void Word(string w)
        {
            if (string.CompareOrdinal(s, _i, w, 0, w.Length) != 0 || (_i + w.Length < s.Length && char.IsLetterOrDigit(s[_i + w.Length])))
                throw new ParseException(_i, "Expected a value");
            _i += w.Length;
        }

        void Number()
        {
            int st = _i;
            if (s[_i] == '-') _i++;
            int d = Digits();
            if (d == 0 || (d > 1 && s[_i - d] == '0')) throw new ParseException(st, "Invalid number");
            if (_i < s.Length && s[_i] == '.') { _i++; if (Digits() == 0) throw new ParseException(st, "Invalid number"); }
            if (_i < s.Length && s[_i] is 'e' or 'E' && _i < s.Length)
            {
                _i++;
                if (_i < s.Length && s[_i] is '+' or '-') _i++;
                if (Digits() == 0) throw new ParseException(st, "Invalid number");
            }
        }

        int Digits() { int st = _i; while (_i < s.Length && char.IsAsciiDigit(s[_i])) _i++; return _i - st; }

        string String()
        {
            int st = _i++;
            StringBuilder? sb = null;
            int run = _i;
            while (true)
            {
                if (_i >= s.Length || s[_i] is '\n' or '\r') throw new ParseException(st, "This string is never closed");
                char c = s[_i];
                if (c == '"') break;
                if (c == '\\')
                {
                    sb ??= new();
                    sb.Append(s, run, _i - run);
                    int esc = _i++;
                    if (_i >= s.Length) throw new ParseException(st, "This string is never closed");
                    switch (s[_i++])
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u' when _i + 4 <= s.Length && ushort.TryParse(s.AsSpan(_i, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var u):
                            sb.Append((char)u); _i += 4; break;
                        default: throw new ParseException(esc, "Invalid escape sequence");
                    }
                    run = _i;
                }
                else _i++;
            }
            var result = sb == null ? s.Substring(run, _i - run) : sb.Append(s, run, _i - run).ToString();
            _i++;
            return result;
        }

        void SkipTrivia()
        {
            while (_i < s.Length)
            {
                char c = s[_i];
                if (c is ' ' or '\t' or '\r' or '\n' or '\uFEFF') _i++;
                else if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '/')
                    while (_i < s.Length && s[_i] != '\n') _i++;
                else if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '*')
                {
                    int e = s.IndexOf("*/", _i + 2, System.StringComparison.Ordinal);
                    if (e < 0) throw new ParseException(_i, "This comment is never closed");
                    _i = e + 2;
                }
                else break;
            }
        }
    }

    // ---- Formatting. Works on tokens, so number spelling, escapes, key order and comments survive. ----

    public static string Format(string text, string indent, string newline)
    {
        var sb = new StringBuilder(text.Length * 2);
        int depth = 0;
        bool lineStart = true, needBreak = false, lineComment = false;
        void Break() { sb.Append(newline); for (int d = 0; d < depth; d++) sb.Append(indent); lineStart = true; needBreak = false; }
        var tokens = Tokens(text);
        for (int t = 0; t < tokens.Count; t++)
        {
            var (tok, comment, sameLine) = tokens[t];
            if (comment)
            {
                if (sb.Length > 0 && !lineStart || needBreak) { if (sameLine) sb.Append(' '); else Break(); }
                sb.Append(tok); lineStart = false; needBreak = true;
                lineComment = tok.StartsWith("//");
                continue;
            }
            if (lineComment && tok is ("," or ":")) Break(); // on the same line it would become part of the comment
            lineComment = false;
            switch (tok)
            {
                case "{" or "[":
                    if (needBreak) Break();
                    sb.Append(tok); depth++;
                    if (t + 1 < tokens.Count && tokens[t + 1].Text is "}" or "]") { sb.Append(tokens[++t].Text); depth--; lineStart = false; needBreak = depth == 0; continue; }
                    needBreak = true; lineStart = false; break;
                case "}" or "]":
                    depth = System.Math.Max(0, depth - 1);
                    Break(); sb.Append(tok); lineStart = false; needBreak = depth == 0; break;
                case ",":
                    sb.Append(tok); needBreak = true; break;
                case ":":
                    sb.Append(": "); break;
                default:
                    if (needBreak) Break();
                    sb.Append(tok); lineStart = false; needBreak = depth == 0; break;
            }
        }
        if (text.EndsWith('\n')) sb.Append(newline);
        return sb.ToString();
    }

    /// <summary>Removes whitespace and comments. With several top-level values, keeps one per line.</summary>
    public static string Minify(string text, string newline = "\n")
    {
        var sb = new StringBuilder(text.Length);
        int depth = 0;
        foreach (var (tok, comment, _) in Tokens(text))
        {
            if (comment) continue;
            if (depth == 0 && sb.Length > 0) sb.Append(newline);
            if (tok is "}" or "]") depth--;
            sb.Append(tok);
            if (tok is "{" or "[") depth++;
        }
        return sb.ToString();
    }

    static List<(string Text, bool Comment, bool SameLine)> Tokens(string s)
    {
        var list = new List<(string, bool, bool)>();
        int i = 0;
        bool same = true;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == '\uFEFF') { if (c == '\n') same = false; i++; continue; }
            int st = i;
            bool comment = false;
            if (c == '"') { i++; while (i < s.Length && s[i] != '"') i += s[i] == '\\' ? 2 : 1; i++; }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { comment = true; while (i < s.Length && s[i] is not ('\n' or '\r')) i++; }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { comment = true; int e = s.IndexOf("*/", i + 2, System.StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; }
            else if (c is '{' or '}' or '[' or ']' or ',' or ':') i++;
            else while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '[' or ']' or ',' or ':' or '"' or '/')) i++;
            if (i == st) i++;
            i = System.Math.Min(i, s.Length);
            list.Add((s[st..i], comment, same));
            same = true;
        }
        return list;
    }
}
