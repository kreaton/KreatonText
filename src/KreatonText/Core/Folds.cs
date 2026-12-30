using System;
using System.Collections.Generic;

namespace KreatonText.Core;

public readonly record struct Fold(int Start, int End, string Label);

public static class Folds
{
    public static List<Fold> Find(string text, Language lang)
    {
        var r = lang.Fold switch
        {
            FoldStyle.Braces => Braces(text, lang),
            FoldStyle.Markdown => Headings(text, lang),
            FoldStyle.Indent => Indent(text),
            FoldStyle.Xml => Xml(text),
            _ => new()
        };
        r.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        return r;
    }

    static bool MultiLine(string t, int a, int b) => t.AsSpan(a, b - a).Contains('\n');

    static List<Fold> Braces(string t, Language lang)
    {
        var r = new List<Fold>();
        foreach (var (a, b) in Pairs(t, lang))
            if (t[a] != '(' && MultiLine(t, a, b)) r.Add(new(a, b + 1, t[a] == '{' ? "{…}" : "[…]"));
        return r;
    }

    /// <summary>Matching brackets outside strings and comments.</summary>
    public static List<(int Open, int Close)> Pairs(string t, Language lang)
    {
        var r = new List<(int, int)>();
        var stack = new Stack<int>();
        bool single = lang.Id is not ("rust" or "vb" or "json" or "jsonc" or "jsonl" or "plaintext" or "markdown" or "log");
        char esc = lang.Id == "powershell" ? '`' : '\\';
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (c == '"' || c == '\'' && single || c == '`' && lang.Id is "javascript" or "typescript" or "typescriptreact" or "go")
            {
                int j = i + 1;
                bool closed = false;
                for (; j < t.Length; j++)
                {
                    if (t[j] == esc) { j++; continue; }
                    if (t[j] == c) { closed = true; break; }
                    if (t[j] == '\n' && c != '`') break;
                }
                i = closed ? j : i;
                continue;
            }
            if (lang.BlockOpen != null && string.CompareOrdinal(t, i, lang.BlockOpen, 0, lang.BlockOpen.Length) == 0)
            {
                int e = t.IndexOf(lang.BlockClose!, i + lang.BlockOpen.Length, StringComparison.Ordinal);
                if (e < 0) break;
                i = e + lang.BlockClose!.Length - 1;
                continue;
            }
            if (lang.LineComment is { } lc && c == lc[0] && !char.IsLetter(c) && string.CompareOrdinal(t, i, lc, 0, lc.Length) == 0 && !(lc == "//" && i > 0 && t[i - 1] == ':'))
            {
                int e = t.IndexOf('\n', i);
                if (e < 0) break;
                i = e;
                continue;
            }
            if (c is '{' or '[' or '(') stack.Push(i);
            else if (c is '}' or ']' or ')' && stack.Count > 0)
            {
                char want = c == '}' ? '{' : c == ']' ? '[' : '(';
                if (t[stack.Peek()] == want) r.Add((stack.Pop(), i));
                else if (stack.Count > 1) { var top = stack.Pop(); if (t[stack.Peek()] == want) r.Add((stack.Pop(), i)); else stack.Push(top); }
            }
        }
        return r;
    }

    static List<Fold> Headings(string t, Language lang)
    {
        var h = Symbols.Find(t, lang);
        var r = new List<Fold>();
        for (int i = 0; i < h.Count; i++)
        {
            int j = i + 1;
            while (j < h.Count && h[j].Level > h[i].Level) j++;
            int end = j < h.Count ? h[j].Offset : t.Length;
            while (end > h[i].Offset && char.IsWhiteSpace(t[end - 1])) end--;
            int eol = t.IndexOf('\n', h[i].Offset);
            if (eol > 0 && eol < end) r.Add(new(t[eol - 1] == '\r' ? eol - 1 : eol, end, " …"));
        }
        return r;
    }

    static List<Fold> Indent(string t)
    {
        var r = new List<Fold>();
        var stack = new Stack<(int Indent, int Eol)>();
        int i = 0, lastEnd = 0;
        void Close(int indent)
        {
            while (stack.Count > 0 && stack.Peek().Indent >= indent)
            {
                var s = stack.Pop();
                if (lastEnd > s.Eol) r.Add(new(s.Eol, lastEnd, " …"));
            }
        }
        while (i < t.Length)
        {
            int e = t.IndexOf('\n', i); if (e < 0) e = t.Length;
            int end = e > i && t[e - 1] == '\r' ? e - 1 : e;
            int p = i, ind = 0;
            while (p < end && t[p] is ' ' or '\t') { ind += t[p] == '\t' ? 4 : 1; p++; }
            if (p < end) { Close(ind); stack.Push((ind, end)); lastEnd = end; }
            i = e + 1;
        }
        Close(0);
        return r;
    }

    static List<Fold> Xml(string t)
    {
        var r = new List<Fold>();
        var stack = new List<(string Name, int Start)>();
        for (int i = 0; i < t.Length;)
        {
            int a = t.IndexOf('<', i);
            if (a < 0 || a + 1 >= t.Length) break;
            if (string.CompareOrdinal(t, a, "<!--", 0, 4) == 0)
            {
                int e = t.IndexOf("-->", a, StringComparison.Ordinal); if (e < 0) break;
                if (MultiLine(t, a, e)) r.Add(new(a, e + 3, "<!--…-->"));
                i = e + 3; continue;
            }
            if (string.CompareOrdinal(t, a, "<![CDATA[", 0, 9) == 0) { int e = t.IndexOf("]]>", a, StringComparison.Ordinal); if (e < 0) break; i = e + 3; continue; }
            bool close = t[a + 1] == '/';
            int n = a + (close ? 2 : 1), m = n;
            while (m < t.Length && (char.IsLetterOrDigit(t[m]) || t[m] is ':' or '_' or '-' or '.')) m++;
            if (m == n) { i = a + 1; continue; }
            var name = t[n..m];
            char q = '\0';
            while (m < t.Length && (q != 0 || t[m] != '>')) { if (q != 0) { if (t[m] == q) q = '\0'; } else if (t[m] is '"' or '\'') q = t[m]; m++; }
            if (m >= t.Length) break;
            if (close)
            {
                int k = stack.FindLastIndex(s => s.Name == name);
                if (k >= 0) { if (MultiLine(t, stack[k].Start, m)) r.Add(new(stack[k].Start, m + 1, $"<{name}>…</{name}>")); stack.RemoveRange(k, stack.Count - k); }
            }
            else if (t[m - 1] != '/') stack.Add((name, a));
            i = m + 1;
        }
        return r;
    }
}
