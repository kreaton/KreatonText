using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KreatonText.Core;

public sealed record SearchOptions(string Pattern, bool MatchCase, bool WholeWord, bool Regex);

public static class TextOps
{
    public const int MaxMatches = 50_000;

    /// <summary>Throws <see cref="ArgumentException"/> when a regex pattern is invalid.</summary>
    public static Regex BuildRegex(SearchOptions o)
    {
        var p = o.Regex ? o.Pattern : Regex.Escape(o.Pattern);
        if (o.WholeWord) p = $@"(?<!\w)(?:{p})(?!\w)";
        // CRLF files: let $ match before \r as people expect.
        if (o.Regex) p = Regex.Replace(p, @"(?<!\\)((?:\\\\)*)\$(?!\{)(?![^\[]*\])", @"$1(?=\r?$)");
        var opt = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!o.MatchCase) opt |= RegexOptions.IgnoreCase;
        return new Regex(p, opt, TimeSpan.FromSeconds(3));
    }

    public static List<(int Start, int Length)> FindAll(string text, SearchOptions o)
    {
        var list = new List<(int, int)>();
        if (o.Pattern.Length == 0) return list;
        for (var m = BuildRegex(o).Match(text); m.Success && list.Count < MaxMatches; m = m.NextMatch())
            if (m.Length > 0) list.Add((m.Index, m.Length));
        return list;
    }

    /// <summary>In regex mode $1 and \n, \r, \t work in the replacement. Otherwise it is literal.</summary>
    public static string ReplaceAll(string text, SearchOptions o, string with, out int count)
    {
        int n = 0;
        var rx = BuildRegex(o);
        var repl = o.Regex ? Unescape(with) : with;
        var result = rx.Replace(text, m => { if (m.Length == 0) return ""; n++; return o.Regex ? m.Result(repl) : repl; });
        count = n;
        return result;
    }

    public static string? ReplaceOne(string text, SearchOptions o, string with, int start, int length)
    {
        var m = BuildRegex(o).Match(text, start);
        if (!m.Success || m.Index != start || m.Length != length) return null;
        return o.Regex ? m.Result(Unescape(with)) : with;
    }

    static string Unescape(string s) => Regex.Replace(s, @"\\([nrt\\])", m => m.Groups[1].Value switch { "n" => "\n", "r" => "\r", "t" => "\t", _ => "\\" });

    /// <summary>Numbers for the column editor: row index to text.</summary>
    public static Func<int, string> Sequence(long start, long step, int repeat, bool zeros, bool hex, int rows)
    {
        string F(long v) => hex ? (v < 0 ? "-" : "") + Math.Abs(v).ToString("X") : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        long At(int i) => start + i / Math.Max(1, repeat) * step;
        int width = zeros && rows > 0 ? Math.Max(F(At(0)).TrimStart('-').Length, F(At(rows - 1)).TrimStart('-').Length) : 0;
        return i => { var s = F(At(i)); return s[0] == '-' ? "-" + s[1..].PadLeft(width, '0') : s.PadLeft(width, '0'); };
    }

    // ---- Whole-line operations: take lines, give back lines ----
    public static IEnumerable<string> SortAscending(IEnumerable<string> l) => l.OrderBy(x => x, StringComparer.CurrentCulture);
    public static IEnumerable<string> SortDescending(IEnumerable<string> l) => l.OrderByDescending(x => x, StringComparer.CurrentCulture);
    public static IEnumerable<string> SortNumeric(IEnumerable<string> l) => l.OrderBy(x =>
    {
        var m = Regex.Match(x, @"-?\d+(\.\d+)?");
        return m.Success ? double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) : double.MaxValue;
    });
    public static IEnumerable<string> RemoveDuplicates(IEnumerable<string> l) { var seen = new HashSet<string>(); return l.Where(seen.Add).ToList(); }
    public static IEnumerable<string> RemoveEmpty(IEnumerable<string> l) => l.Where(x => x.Trim().Length > 0);
    public static IEnumerable<string> TrimTrailing(IEnumerable<string> l) => l.Select(x => x.TrimEnd(' ', '\t'));
    public static IEnumerable<string> Reverse(IEnumerable<string> l) => l.Reverse();
    public static IEnumerable<string> Join(IEnumerable<string> l) { var a = l.ToList(); return [string.Join(" ", a.Select((x, i) => i == 0 ? x.TrimEnd() : x.Trim()).Where((x, i) => i == 0 || x.Length > 0))]; }

    public static IEnumerable<string> ToggleComment(IEnumerable<string> lines, string open, string? close)
    {
        var l = lines.ToList();
        var used = l.Where(x => x.Trim().Length > 0).ToList();
        if (used.Count == 0) return l;
        bool all = used.All(x => x.TrimStart().StartsWith(open, StringComparison.OrdinalIgnoreCase) && (close == null || x.TrimEnd().EndsWith(close)));
        if (all) return l.Select(x =>
        {
            if (x.Trim().Length == 0) return x;
            int i = x.IndexOf(open, StringComparison.OrdinalIgnoreCase);
            var rest = x[(i + open.Length)..];
            if (rest.StartsWith(' ')) rest = rest[1..];
            if (close != null) { rest = rest.TrimEnd(); rest = rest[..^close.Length]; if (rest.EndsWith(' ')) rest = rest[..^1]; }
            return x[..i] + rest;
        }).ToList();
        int indent = used.Min(x => x.Length - x.TrimStart().Length);
        return l.Select(x => x.Trim().Length == 0 ? x : x[..indent] + open + " " + x[indent..] + (close == null ? "" : " " + close)).ToList();
    }
}
