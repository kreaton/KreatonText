using System.Globalization;
using System.Text;

namespace KreatonText.Core;

public readonly record struct CsvField(int Start, int Length);

public sealed record TextEdit(int Offset, int Length, string Text);

/// <summary>
/// A CSV file seen as a table. The text stays the single source of truth: every cell knows its position,
/// and each change is a minimal text edit. Quoting, line endings and untouched rows are never rewritten.
/// </summary>
public sealed class CsvTable
{
    public static readonly char[] Delimiters = [',', ';', '\t', '|'];

    public string Text { get; }
    public char Delimiter { get; }
    /// <summary>The line ending of the first row, used for new rows. Line breaks inside quoted cells don't count.</summary>
    public string NewLine { get; private set; } = Environment.NewLine;
    public List<CsvField[]> Rows { get; } = new();
    public int ColumnCount { get; private set; }

    CsvTable(string text, char delimiter)
    {
        Text = text;
        Delimiter = delimiter;
    }

    public static CsvTable Parse(string text, char? delimiter = null)
    {
        var t = new CsvTable(text, delimiter ?? DetectDelimiter(text));
        var fields = new List<CsvField>();
        int i = 0, n = text.Length;
        char d = t.Delimiter;
        while (i < n)
        {
            int start = i;
            if (text[i] == '"')
            {
                i++;
                while (i < n)
                {
                    if (text[i] != '"') { i++; continue; }
                    if (i + 1 < n && text[i + 1] == '"') { i += 2; continue; }
                    i++;
                    break;
                }
            }
            while (i < n && text[i] != d && text[i] is not ('\r' or '\n')) i++;
            fields.Add(new(start, i - start));
            if (i < n && text[i] == d)
            {
                i++;
                if (i < n && text[i] is not ('\r' or '\n')) continue;
                fields.Add(new(i, 0)); // a delimiter at the end of a line means one more, empty, field
            }
            int end = i;
            if (i < n && text[i] == '\r') i++;
            if (i < n && text[i] == '\n') i++;
            if (t.Rows.Count == 0 && i > end) t.NewLine = text[end..i];
            t.AddRow(fields);
        }
        return t;
    }

    void AddRow(List<CsvField> fields)
    {
        ColumnCount = Math.Max(ColumnCount, fields.Count);
        Rows.Add(fields.ToArray());
        fields.Clear();
    }

    /// <summary>Picks the delimiter that splits the first lines most consistently.</summary>
    public static char DetectDelimiter(string text)
    {
        var counts = new List<int[]>();
        var cur = new int[Delimiters.Length];
        bool quoted = false, any = false;
        int limit = Math.Min(text.Length, 200_000);
        for (int i = 0; i < limit && counts.Count < 30; i++)
        {
            char c = text[i];
            if (c == '"') quoted = !quoted;
            else if (c == '\n' && !quoted) { if (any) counts.Add(cur); cur = new int[Delimiters.Length]; any = false; continue; }
            if (quoted) continue;
            int k = Array.IndexOf(Delimiters, c);
            if (k >= 0) cur[k]++;
            if (c != '\r') any = true;
        }
        if (any) counts.Add(cur);
        double best = 0; int pick = 0;
        for (int k = 0; k < Delimiters.Length; k++)
        {
            var hits = counts.Select(c => c[k]).ToList();
            if (hits.Count == 0 || hits.Max() == 0) continue;
            int mode = hits.GroupBy(x => x).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            if (mode == 0) continue;
            double score = hits.Count(x => x == mode) / (double)hits.Count + Math.Min(mode, 50) * 0.001;
            if (score > best) { best = score; pick = k; }
        }
        return Delimiters[pick];
    }

    public string this[int row, int col]
    {
        get
        {
            if (row < 0 || row >= Rows.Count || col < 0 || col >= Rows[row].Length) return "";
            var f = Rows[row][col];
            var raw = Text.AsSpan(f.Start, f.Length);
            if (raw.Length < 2 || raw[0] != '"') return raw.ToString();
            int close = raw.LastIndexOf('"');
            if (close == 0) return raw[1..].ToString();
            return string.Concat(raw[1..close], raw[(close + 1)..]).Replace("\"\"", "\"");
        }
    }

    string Encode(string value, bool forceQuotes = false)
    {
        bool quote = forceQuotes || value.IndexOfAny([Delimiter, '"', '\r', '\n']) >= 0
            || value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]));
        return quote ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    public TextEdit? SetCell(int row, int col, string value)
    {
        if (row < 0 || row >= Rows.Count || this[row, col] == value) return null;
        var fields = Rows[row];
        if (col < fields.Length)
        {
            var f = fields[col];
            bool wasQuoted = f.Length > 0 && Text[f.Start] == '"';
            return new(f.Start, f.Length, Encode(value, wasQuoted));
        }
        int end = RowEnd(row);
        return new(end, 0, new string(Delimiter, col - fields.Length + 1) + Encode(value));
    }

    int RowEnd(int row) { var f = Rows[row][^1]; return f.Start + f.Length; }

    /// <summary>Inserts an empty row before <paramref name="row"/>, or at the end when it equals the row count.</summary>
    public TextEdit InsertRow(int row, string[]? values = null)
    {
        int cols = Math.Max(1, ColumnCount);
        var line = values == null ? new string(Delimiter, cols - 1) : string.Join(Delimiter, values.Select(v => Encode(v)));
        if (line.Length == 0) line = "\"\"";
        if (row < Rows.Count) return new(Rows[row][0].Start, 0, line + NewLine);
        return Text.Length == 0 || Text[^1] is '\n' or '\r' ? new(Text.Length, 0, line + NewLine) : new(Text.Length, 0, NewLine + line);
    }

    /// <summary>Edits that delete rows, ordered last to first so that offsets stay valid.</summary>
    public List<TextEdit> DeleteRows(IEnumerable<int> rows)
    {
        var edits = new List<TextEdit>();
        foreach (var r in rows.Distinct().Where(r => r >= 0 && r < Rows.Count).OrderByDescending(r => r))
        {
            int start = Rows[r][0].Start;
            int end = r + 1 < Rows.Count ? Rows[r + 1][0].Start : Text.Length;
            edits.Add(new(start, end - start, ""));
        }
        return edits;
    }

    public List<TextEdit> InsertColumn(int col)
    {
        var edits = new List<TextEdit>();
        for (int r = Rows.Count - 1; r >= 0; r--)
        {
            var f = Rows[r];
            if (col < f.Length) edits.Add(new(f[col].Start, 0, Delimiter.ToString()));
            else edits.Add(new(RowEnd(r), 0, new string(Delimiter, col - f.Length + 1)));
        }
        return edits;
    }

    public List<TextEdit> DeleteColumn(int col)
    {
        var edits = new List<TextEdit>();
        for (int r = Rows.Count - 1; r >= 0; r--)
        {
            var f = Rows[r];
            if (col >= f.Length) continue;
            if (col + 1 < f.Length) edits.Add(new(f[col].Start, f[col + 1].Start - f[col].Start, ""));
            else if (col > 0) { int s = f[col - 1].Start + f[col - 1].Length; edits.Add(new(s, RowEnd(r) - s, "")); }
            else edits.Add(new(f[0].Start, f[0].Length, ""));
        }
        return edits;
    }

    /// <summary>True when the column writes decimals with a comma (1.234,56), as in much of Europe.</summary>
    public bool UsesDecimalComma(int col, int firstRow)
    {
        if (Delimiter == ',') return false;
        for (int r = firstRow; r < Math.Min(Rows.Count, firstRow + 1000); r++)
        {
            var v = this[r, col];
            int c = v.LastIndexOf(',');
            if (c > 0 && c > v.LastIndexOf('.') && TryNumber(v, true, out _)) return true;
        }
        return false;
    }

    public static bool TryNumber(string s, bool decimalComma, out double value)
    {
        s = s.Trim();
        if (decimalComma) s = s.Replace(".", "").Replace(',', '.');
        return double.TryParse(s, decimalComma ? NumberStyles.Float : NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value)
               && !double.IsNaN(value) && !double.IsInfinity(value);
    }

    public bool IsNumericColumn(int col, int firstRow)
    {
        bool comma = UsesDecimalComma(col, firstRow);
        int num = 0, other = 0;
        for (int r = firstRow; r < Math.Min(Rows.Count, firstRow + 200); r++)
        {
            var v = this[r, col];
            if (v.Length == 0) continue;
            if (TryNumber(v, comma, out _)) num++; else other++;
        }
        return num > 0 && num >= other * 9;
    }

    /// <summary>Row indexes to show: filtered, then sorted (stable). Changes the view only, never the file.</summary>
    public List<int> View(int firstRow, string? filter, int sortCol, bool descending)
    {
        var rows = new List<int>(Rows.Count);
        for (int r = firstRow; r < Rows.Count; r++)
            if (string.IsNullOrEmpty(filter) || Matches(r, filter)) rows.Add(r);
        if (sortCol < 0) return rows;
        bool comma = UsesDecimalComma(sortCol, firstRow);
        var keys = rows.ToDictionary(r => r, r => { var v = this[r, sortCol]; return (v, num: TryNumber(v, comma, out var d) ? d : (double?)null); });
        int Cmp(int a, int b)
        {
            var (va, na) = keys[a]; var (vb, nb) = keys[b];
            if (va.Length == 0 || vb.Length == 0) return (va.Length == 0).CompareTo(vb.Length == 0); // blanks always last
            int c = na.HasValue && nb.HasValue ? na.Value.CompareTo(nb.Value)
                : na.HasValue != nb.HasValue ? (na.HasValue ? -1 : 1)
                : string.Compare(va, vb, StringComparison.CurrentCultureIgnoreCase);
            return descending ? -c : c;
        }
        return rows.OrderBy(r => r, Comparer<int>.Create(Cmp)).ToList();
    }

    bool Matches(int row, string filter)
    {
        for (int c = 0; c < Rows[row].Length; c++)
            if (this[row, c].Contains(filter, StringComparison.CurrentCultureIgnoreCase)) return true;
        return false;
    }

    public static string ColumnName(int i)
    {
        var sb = new StringBuilder();
        for (i++; i > 0; i = (i - 1) / 26) sb.Insert(0, (char)('A' + (i - 1) % 26));
        return sb.ToString();
    }

    /// <summary>Parses clipboard text copied from Excel or from this grid.</summary>
    public static string[][] ParseClipboard(string text)
    {
        var t = Parse(text, text.Contains('\t') ? '\t' : '\0');
        return t.Rows.Select((r, i) => r.Select((_, c) => t[i, c]).ToArray()).ToArray();
    }

    public static string ToClipboard(IEnumerable<IEnumerable<string>> rows) =>
        string.Join(Environment.NewLine, rows.Select(r => string.Join('\t', r.Select(v =>
            v.IndexOfAny(['\t', '\n', '\r', '"']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v))));
}
