using System;
using System.IO;
using System.Text;

namespace KreatonText.Core;

/// <summary>An encoding choice as the user sees it: a name, plus whether a byte order mark is written.</summary>
public sealed record FileEncoding(string Name, int CodePage, bool Bom)
{
    public static readonly FileEncoding Utf8 = new("UTF-8", 65001, false);
    public static readonly FileEncoding Utf8Bom = new("UTF-8 with BOM", 65001, true);
    public static readonly FileEncoding Utf16Le = new("UTF-16 LE", 1200, true);
    public static readonly FileEncoding Utf16Be = new("UTF-16 BE", 1201, true);
    public static readonly FileEncoding Windows1252 = new("Windows-1252 (ANSI)", 1252, false);
    public static readonly FileEncoding Latin1 = new("ISO 8859-1", 28591, false);
    public static readonly FileEncoding Windows1250 = new("Windows-1250", 1250, false);
    public static readonly FileEncoding Windows1251 = new("Windows-1251", 1251, false);
    public static readonly FileEncoding Dos850 = new("OEM 850", 850, false);
    public static readonly FileEncoding Dos865 = new("OEM 865 (Nordic)", 865, false);

    public static readonly FileEncoding[] All = [Utf8, Utf8Bom, Utf16Le, Utf16Be, Windows1252, Latin1, Windows1250, Windows1251, Dos850, Dos865];

    static FileEncoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Strict: throws instead of silently writing '?' or reading U+FFFD.</summary>
    public Encoding Strict => Encoding.GetEncoding(CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    public Encoding Lenient => Encoding.GetEncoding(CodePage);

    public static FileEncoding ByName(string? name) => Array.Find(All, e => e.Name == name) ?? Utf8;
}

public static class TextFile
{
    public static (string Text, FileEncoding Encoding) Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return (Encoding.UTF8.GetString(b, 3, b.Length - 3), FileEncoding.Utf8Bom);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode.GetString(b, 2, b.Length - 2), FileEncoding.Utf16Le);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2), FileEncoding.Utf16Be);
        try { return (FileEncoding.Utf8.Strict.GetString(b), FileEncoding.Utf8); }
        catch (DecoderFallbackException) { return (FileEncoding.Windows1252.Lenient.GetString(b), FileEncoding.Windows1252); }
    }

    public static string DecodeAs(byte[] b, FileEncoding e)
    {
        var pre = e.Lenient.GetPreamble();
        int skip = pre.Length > 0 && b.AsSpan().StartsWith(pre) ? pre.Length : 0;
        return e.Lenient.GetString(b, skip, b.Length - skip);
    }

    /// <summary>Throws <see cref="EncoderFallbackException"/> if a character does not exist in the encoding.</summary>
    public static byte[] Encode(string text, FileEncoding e)
    {
        var body = e.Strict.GetBytes(text);
        if (!e.Bom) return body;
        var pre = e.Lenient.GetPreamble();
        var all = new byte[pre.Length + body.Length];
        pre.CopyTo(all, 0);
        body.CopyTo(all, pre.Length);
        return all;
    }

    public static byte[] ReadShared(string path)
    {
        // Share everything, so that log files being written by other programs can be opened.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    public static bool LooksBinary(byte[] b)
    {
        if (b.Length >= 2 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF)) return false;
        return b.AsSpan(0, Math.Min(b.Length, 8000)).IndexOf((byte)0) >= 0;
    }

    public static string EolName(string text)
    {
        bool crlf = false, lf = false, cr = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') { crlf = true; i++; } else cr = true; }
            else if (text[i] == '\n') lf = true;
        }
        return (crlf, lf, cr) switch
        {
            (true, false, false) => "CRLF", (false, true, false) => "LF", (false, false, true) => "CR",
            (false, false, false) => "", _ => "Mixed"
        };
    }

    public static string ConvertEol(string text, string eol) => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", eol);
}
