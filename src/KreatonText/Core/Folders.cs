using System.IO;

namespace KreatonText.Core;

public static class Folders
{
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", ".vs", ".idea", "node_modules", "bin", "obj", "target", "dist", "__pycache__", ".venv" };
    static readonly EnumerationOptions AllFiles = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };
    // Links are not followed: they can lead back to a folder above and never end.
    static readonly EnumerationOptions RealDirs = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>Every file in a folder and its subfolders, without build output and version control. Skips what can't be read.</summary>
    public static IEnumerable<string> Walk(string root)
    {
        var todo = new Stack<string>([root]);
        while (todo.Count > 0)
        {
            var dir = todo.Pop();
            string[] files, dirs;
            try { files = Directory.GetFiles(dir, "*", AllFiles); dirs = Directory.GetDirectories(dir, "*", RealDirs); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files) yield return f;
            foreach (var d in dirs.OrderDescending()) if (!SkipDirs.Contains(Path.GetFileName(d))) todo.Push(d);
        }
    }

    /// <summary>True for a path inside the folder. C:\foobar is not inside C:\foo.</summary>
    public static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The part of a folder's path below <paramref name="root"/>, or the whole path when it is somewhere else.</summary>
    public static string Below(string dir, string? root) =>
        root == null ? dir : IsUnder(dir + "\\", root) ? dir[Math.Min(dir.Length, root.Length)..].Trim('\\', '/') : dir;
}
