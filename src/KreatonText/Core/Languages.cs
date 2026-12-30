using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace KreatonText.Core;

public enum FoldStyle { None, Braces, Xml, Markdown, Indent }

/// <param name="Badge">Short text on the coloured file-type badge.</param>
/// <param name="Symbols">Patterns that find declarations for the Structure window. Group "n" is the name.</param>
public sealed record Language(string Id, string Name, string? Scope, string Badge, string Color, string[] Extensions,
    string? LineComment = null, string? BlockOpen = null, string? BlockClose = null, FoldStyle Fold = FoldStyle.None,
    (string Kind, string Pattern)[]? Symbols = null)
{
    public string[] FileNames { get; init; } = [];
    public override string ToString() => Name;
}

public static class Languages
{
    const string Js = @"^[ \t]*(?:export\s+)?(?:default\s+)?";
    static readonly (string, string)[] JsSymbols =
    [
        ("class", Js + @"(?:abstract\s+)?class\s+(?<n>[\w$]+)"),
        ("interface", Js + @"interface\s+(?<n>[\w$]+)"),
        ("type", Js + @"(?:type|enum)\s+(?<n>[\w$]+)"),
        ("function", Js + @"(?:async\s+)?function\s*\*?\s*(?<n>[\w$]+)"),
        ("function", Js + @"(?:const|let|var)\s+(?<n>[\w$]+)\s*=\s*(?:async\s*)?(?:\([^)\n]*\)|[\w$]+)\s*(?::[^=\n]+)?=>"),
    ];
    static readonly (string, string)[] CSymbols =
    [
        ("class", @"^[ \t]*(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|final|typedef|file|template\s*<[^>\n]*>)\s+)*(?:class|struct|record(?:\s+struct)?|interface|enum(?:\s+class)?|namespace)\s+(?<n>[\w.:]+)"),
        ("function", @"^[ \t]*(?:[\w<>\[\],.?:*&~]+[ \t]+)+[*&]*(?<n>[\w:~]+)[ \t]*(?:<[^>\n]*>)?\([^;{}\n]*\)[^;={}\n]*(?:\r?\n[ \t]*)?(?:\{|=>)"),
    ];

    public static readonly Language Plain = new("plaintext", "Plain text", null, "TXT", "#9DA0A8", [".txt", ".text"]);
    public static readonly Language Json = new("json", "JSON", "source.json", "{}", "#E8BF6A", [".json", ".webmanifest", ".har", ".geojson", ".ipynb", ".jsonld", ".map"], "//", Fold: FoldStyle.Braces);
    public static readonly Language Jsonc = new("jsonc", "JSON with comments", "source.json.comments", "{}", "#E8BF6A", [".jsonc", ".json5", ".code-workspace"], "//", Fold: FoldStyle.Braces)
        { FileNames = ["tsconfig.json", "jsconfig.json", ".eslintrc.json", ".babelrc", "settings.json", "launch.json"] };
    public static readonly Language JsonLines = new("jsonl", "JSON Lines", "source.json", "{}", "#E8BF6A", [".jsonl", ".ndjson"]);
    public static readonly Language Csv = new("csv", "CSV", null, "CSV", "#62B543", [".csv", ".tsv", ".tab", ".psv"]);

    public static readonly Language[] All =
    [
        Plain, Json, Jsonc, JsonLines, Csv,
        new("bat", "Batch", "source.batchfile", "BAT", "#8FB573", [".bat", ".cmd"], "REM", Symbols: [("label", @"^[ \t]*:(?<n>[A-Za-z_][\w.-]*)")]),
        new("powershell", "PowerShell", "source.powershell", "PS", "#4A9EDB", [".ps1", ".psm1", ".psd1"], "#", "<#", "#>", FoldStyle.Braces,
            [("function", @"^[ \t]*(?:function|filter|workflow)\s+(?<n>[\w:-]+)"), ("class", @"^[ \t]*(?:class|enum)\s+(?<n>\w+)"), ("region", @"^[ \t]*#region\s+(?<n>.+?)\s*$")]),
        new("sql", "SQL", "source.sql", "SQL", "#C191FF", [".sql", ".ddl", ".dml", ".dsql"], "--", "/*", "*/", FoldStyle.None,
            [("table", @"^[ \t]*create\s+(?:or\s+\w+\s+)?(?:global\s+|temp(?:orary)?\s+|unlogged\s+)*table\s+(?:if\s+not\s+exists\s+)?(?<n>[\w.\[\]""`#]+)"),
             ("view", @"^[ \t]*(?:create|alter)\s+(?:or\s+\w+\s+)?(?:materialized\s+)?view\s+(?<n>[\w.\[\]""`]+)"),
             ("function", @"^[ \t]*(?:create|alter)\s+(?:or\s+\w+\s+)?(?:proc(?:edure)?|function|trigger)\s+(?<n>[\w.\[\]""`]+)"),
             ("index", @"^[ \t]*create\s+(?:unique\s+)?(?:(?:non)?clustered\s+)?index\s+(?:if\s+not\s+exists\s+)?(?<n>[\w.\[\]""`]+)")]),
        new("rust", "Rust", "source.rust", "RS", "#E07B53", [".rs"], "//", "/*", "*/", FoldStyle.Braces,
            [("class", @"^[ \t]*(?:pub(?:\([^)]*\))?\s+)?(?:struct|enum|union|trait|mod)\s+(?<n>\w+)"),
             ("impl", @"^[ \t]*(?:unsafe\s+)?impl\b\s*(?:<(?:->|[^<>{\n]|<[^<>\n]*>)*>\s*)?(?<n>[^{\n]+?)\s*(?:where\b.*)?\{"),
             ("function", @"^[ \t]*(?:pub(?:\([^)]*\))?\s+)?(?:default\s+)?(?:const\s+)?(?:async\s+)?(?:unsafe\s+)?(?:extern\s+(?:""[^""]*""\s+)?)?fn\s+(?<n>\w+)"),
             ("macro", @"^[ \t]*macro_rules!\s*(?<n>\w+)")]),
        new("markdown", "Markdown", "text.html.markdown", "MD", "#6C95EB", [".md", ".markdown", ".mkd", ".mdx"], null, "<!--", "-->", FoldStyle.Markdown),
        new("csharp", "C#", "source.cs", "C#", "#39CC9B", [".cs", ".csx"], "//", "/*", "*/", FoldStyle.Braces, CSymbols),
        new("xml", "XML", "text.xml", "XML", "#E8BF6A", [".xml", ".xsd", ".xaml", ".axaml", ".csproj", ".fsproj", ".vbproj", ".vcxproj", ".props", ".targets", ".config", ".nuspec", ".svg", ".resx", ".wxs", ".manifest", ".plist", ".rss", ".slnx"], null, "<!--", "-->", FoldStyle.Xml),
        new("html", "HTML", "text.html.basic", "<>", "#E07B53", [".html", ".htm", ".xhtml", ".aspx"], null, "<!--", "-->", FoldStyle.Xml),
        new("razor", "Razor", "text.html.cshtml", "@", "#C191FF", [".cshtml", ".razor"], null, "@*", "*@"),
        new("css", "CSS", "source.css", "CSS", "#6C95EB", [".css"], null, "/*", "*/", FoldStyle.Braces),
        new("scss", "SCSS", "source.css.scss", "CSS", "#ED94C0", [".scss"], "//", "/*", "*/", FoldStyle.Braces),
        new("less", "Less", "source.css.less", "CSS", "#6C95EB", [".less"], "//", "/*", "*/", FoldStyle.Braces),
        new("javascript", "JavaScript", "source.js", "JS", "#E8BF6A", [".js", ".mjs", ".cjs", ".jsx"], "//", "/*", "*/", FoldStyle.Braces, JsSymbols),
        new("typescript", "TypeScript", "source.ts", "TS", "#4A9EDB", [".ts", ".mts", ".cts"], "//", "/*", "*/", FoldStyle.Braces, JsSymbols),
        new("typescriptreact", "TypeScript JSX", "source.tsx", "TS", "#4A9EDB", [".tsx"], "//", "/*", "*/", FoldStyle.Braces, JsSymbols),
        new("python", "Python", "source.python", "PY", "#4A9EDB", [".py", ".pyw", ".pyi"], "#", Fold: FoldStyle.Indent,
            Symbols: [("class", @"^[ \t]*class\s+(?<n>\w+)"), ("function", @"^[ \t]*(?:async\s+)?def\s+(?<n>\w+)")]),
        new("yaml", "YAML", "source.yaml", "YML", "#ED94C0", [".yml", ".yaml"], "#", Fold: FoldStyle.Indent, Symbols: [("key", @"^(?<n>[\w.\-/""']+)\s*:(?=\s|$)")]),
        new("toml", "TOML", "source.toml", "TOM", "#E07B53", [".toml"], "#", Symbols: [("key", @"^[ \t]*\[\[?\s*(?<n>[^\]\n]+?)\s*\]\]?")]) { FileNames = ["Cargo.lock", "poetry.lock"] },
        new("ini", "INI", "source.ini", "INI", "#9DA0A8", [".ini", ".inf", ".cfg", ".conf", ".reg", ".url"], ";", Symbols: [("key", @"^[ \t]*\[(?<n>[^\]\n]+)\]")]),
        new("properties", "Properties", "source.ini", "ENV", "#9DA0A8", [".properties", ".env", ".editorconfig"], "#") { FileNames = [".gitconfig", ".gitattributes", ".gitmodules"] },
        new("shellscript", "Shell script", "source.shell", "SH", "#8FB573", [".sh", ".bash", ".zsh", ".bashrc", ".profile"], "#", Fold: FoldStyle.Braces,
            Symbols: [("function", @"^[ \t]*(?:function\s+(?<n>[\w-]+)|(?<n>[\w-]+)\s*\(\))")]),
        new("dockerfile", "Dockerfile", "source.dockerfile", "DOC", "#4A9EDB", [".dockerfile"], "#") { FileNames = ["Dockerfile", "Containerfile"] },
        new("makefile", "Makefile", "source.makefile", "MK", "#9DA0A8", [".mk", ".mak"], "#", Symbols: [("function", @"^(?<n>[\w.\-]+)\s*:(?!=)")]) { FileNames = ["Makefile", "GNUmakefile"] },
        new("cpp", "C++", "source.cpp", "C++", "#6C95EB", [".cpp", ".cc", ".cxx", ".hpp", ".hh", ".hxx", ".h", ".ino", ".ixx"], "//", "/*", "*/", FoldStyle.Braces, CSymbols),
        new("c", "C", "source.c", "C", "#6C95EB", [".c"], "//", "/*", "*/", FoldStyle.Braces, CSymbols),
        new("java", "Java", "source.java", "JAV", "#E07B53", [".java"], "//", "/*", "*/", FoldStyle.Braces, CSymbols),
        new("go", "Go", "source.go", "GO", "#48B0C4", [".go"], "//", "/*", "*/", FoldStyle.Braces,
            [("function", @"^func\s+(?:\([^)]*\)\s*)?(?<n>\w+)"), ("class", @"^type\s+(?<n>\w+)")]),
        new("fsharp", "F#", "source.fsharp", "F#", "#48B0C4", [".fs", ".fsi", ".fsx"], "//", "(*", "*)", FoldStyle.Indent),
        new("vb", "Visual Basic", "source.asp.vb.net", "VB", "#6C95EB", [".vb", ".vbs", ".bas"], "'", Symbols: [("function", @"^[ \t]*(?:\w+\s+)*(?:Sub|Function|Class|Module)\s+(?<n>\w+)")]),
        new("php", "PHP", "source.php", "PHP", "#C191FF", [".php", ".phtml"], "//", "/*", "*/", FoldStyle.Braces, [("class", @"^[ \t]*(?:\w+\s+)*(?:class|interface|trait)\s+(?<n>\w+)"), ("function", @"^[ \t]*(?:\w+\s+)*function\s+&?(?<n>\w+)")]),
        new("ruby", "Ruby", "source.ruby", "RB", "#E07B53", [".rb", ".rake", ".gemspec"], "#", Symbols: [("class", @"^[ \t]*(?:class|module)\s+(?<n>[\w:]+)"), ("function", @"^[ \t]*def\s+(?<n>[\w.?!]+)")]) { FileNames = ["Gemfile", "Rakefile"] },
        new("perl", "Perl", "source.perl", "PL", "#6C95EB", [".pl", ".pm"], "#", Fold: FoldStyle.Braces, Symbols: [("function", @"^[ \t]*sub\s+(?<n>\w+)")]),
        new("lua", "Lua", "source.lua", "LUA", "#6C95EB", [".lua"], "--", "--[[", "]]", Symbols: [("function", @"^[ \t]*(?:local\s+)?function\s+(?<n>[\w.:]+)")]),
        new("swift", "Swift", "source.swift", "SW", "#E07B53", [".swift"], "//", "/*", "*/", FoldStyle.Braces, [("class", @"^[ \t]*(?:\w+\s+)*(?:class|struct|enum|protocol|extension)\s+(?<n>\w+)"), ("function", @"^[ \t]*(?:\w+\s+)*func\s+(?<n>\w+)")]),
        new("dart", "Dart", "source.dart", "DRT", "#48B0C4", [".dart"], "//", "/*", "*/", FoldStyle.Braces, CSymbols),
        new("groovy", "Groovy", "source.groovy", "GRV", "#48B0C4", [".groovy", ".gradle"], "//", "/*", "*/", FoldStyle.Braces) { FileNames = ["Jenkinsfile"] },
        new("r", "R", "source.r", "R", "#6C95EB", [".r"], "#", Fold: FoldStyle.Braces),
        new("pascal", "Pascal", "source.pascal", "PAS", "#E8BF6A", [".pas", ".dpr"], "//", "{", "}"),
        new("latex", "LaTeX", "text.tex.latex", "TEX", "#39CC9B", [".tex"], "%"),
        new("diff", "Diff", "source.diff", "+-", "#8FB573", [".diff", ".patch"]),
        new("log", "Log", "text.log", "LOG", "#9DA0A8", [".log"]),
        new("ignore", "Ignore file", "source.ignore", "GIT", "#9DA0A8", [".gitignore", ".dockerignore", ".npmignore"], "#"),
    ];

    static readonly Dictionary<string, Language> ByExt = All.SelectMany(l => l.Extensions.Select(e => (e, l))).ToDictionary(x => x.e, x => x.l, StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Language> ByFile = All.SelectMany(l => l.FileNames.Select(e => (e, l))).ToDictionary(x => x.e, x => x.l, StringComparer.OrdinalIgnoreCase);

    internal static bool IsCLike(Language l) => ReferenceEquals(l.Symbols, CSymbols);
    public static Language ById(string? id) => All.FirstOrDefault(l => l.Id == id) ?? Plain;

    public static Language ForFile(string name, string? text = null)
    {
        name = Path.GetFileName(name);
        if (ByFile.TryGetValue(name, out var l) || ByExt.TryGetValue(Path.GetExtension(name), out l)) return l;
        if (text != null)
        {
            var head = text.AsSpan(0, Math.Min(text.Length, 200)).ToString();
            if (head.StartsWith("#!")) return ById(head.Contains("python") ? "python" : head.Contains("pwsh") ? "powershell" : "shellscript");
            if (head.StartsWith("<?xml")) return ById("xml");
        }
        return Plain;
    }

    public static bool IsJson(this Language l) => l == Json || l == Jsonc || l == JsonLines;
}

public sealed record Symbol(string Kind, string Name, int Offset, int Level);

public static class Symbols
{
    static readonly HashSet<string> NotNames = ["if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new", "else", "sizeof", "when", "await", "throw"];

    public static List<Symbol> Find(string text, Language lang)
    {
        var list = new List<Symbol>();
        if (lang.Id == "markdown") return Headings(text);
        if (lang.Symbols == null) return list;
        foreach (var (kind, pattern) in lang.Symbols)
        {
            var rx = new Regex(pattern, RegexOptions.Multiline | (lang.Id is "sql" or "powershell" or "vb" or "bat" ? RegexOptions.IgnoreCase : 0), TimeSpan.FromSeconds(1));
            try
            {
                foreach (Match m in rx.Matches(text))
                {
                    var g = m.Groups["n"];
                    if (Languages.IsCLike(lang) && (NotNames.Contains(g.Value) || Regex.IsMatch(m.Value, @"^\s*(return|else|await|throw|new)\b"))) continue;
                    int line = text.LastIndexOf('\n', Math.Max(0, g.Index - 1)) + 1, indent = 0;
                    while (line < text.Length && text[line] is ' ' or '\t') { indent += text[line] == '\t' ? 4 : 1; line++; }
                    list.Add(new(kind, g.Value.Trim(), g.Index, indent));
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        return list.OrderBy(s => s.Offset).DistinctBy(s => s.Offset).ToList();
    }

    static List<Symbol> Headings(string text)
    {
        var list = new List<Symbol>();
        string? fence = null;
        int i = 0;
        while (i < text.Length)
        {
            int e = text.IndexOf('\n', i); if (e < 0) e = text.Length;
            var line = text[i..e].TrimEnd('\r');
            var t = line.TrimStart();
            if (t.StartsWith("```") || t.StartsWith("~~~")) { var f = t[..3]; if (fence == null) fence = f; else if (fence == f) fence = null; }
            else if (fence == null && Regex.Match(line, @"^ {0,3}(#{1,6})\s+(.+?)\s*#*$") is { Success: true } m)
                list.Add(new("heading", m.Groups[2].Value, i, m.Groups[1].Length));
            i = e + 1;
        }
        return list;
    }
}

/// <summary>TextMate grammars bundled with TextMateSharp, plus TOML and the two KreatonText colour themes.</summary>
public sealed class Grammars : IRegistryOptions
{
    public static readonly Grammars Instance = new();
    readonly RegistryOptions _inner = new(ThemeName.DarkPlus);
    public IRawTheme Dark { get; } = Load("Themes/Dark.json", r => ThemeReader.ReadThemeSync(r));
    public IRawTheme Light { get; } = Load("Themes/Light.json", r => ThemeReader.ReadThemeSync(r));

    static T Load<T>(string asset, Func<StreamReader, T> read)
    {
        using var s = typeof(Grammars).Assembly.GetManifestResourceStream("KreatonText.Assets." + asset.Replace('/', '.'))!;
        using var r = new StreamReader(s);
        return read(r);
    }

    public IRawTheme GetTheme(string scopeName) => _inner.GetTheme(scopeName);
    public IRawGrammar GetGrammar(string scopeName) => scopeName == "source.toml"
        ? Load("Grammars/toml.json", r => GrammarReader.ReadGrammarSync(r)) : _inner.GetGrammar(scopeName);
    public ICollection<string> GetInjections(string scopeName) => _inner.GetInjections(scopeName);
    public IRawTheme GetDefaultTheme() => Dark;
}
