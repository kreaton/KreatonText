using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KreatonText.Core;

/// <summary>
/// Makes Kreaton Text the program behind Explorer's own "Edit" command. Current user only: the entries lie on top of the ones
/// for the whole PC, so removing them brings the original command back. Double-clicking a file is not changed.
/// </summary>
/// <param name="types">Extensions, and Windows' group "text" for every type it counts as text.</param>
/// <param name="stateKey">Where the list of changed file types is kept, under HKEY_CURRENT_USER.</param>
public sealed partial class EditVerb(IEnumerable<string> types, string stateKey = @"Software\KreatonText")
{
    public static readonly EditVerb Default = new(Languages.All.SelectMany(l => l.Extensions).Where(e => e != ".url").Append("text"));

    const string Classes = @"Software\Classes\", ListValue = "EditClasses", CommandValue = "EditCommand";

    public bool Installed { get { using var k = Registry.CurrentUser.OpenSubKey(stateKey); return k?.GetValue(ListValue) != null; } }

    public void Toggle() { if (Installed) Remove(); else Install(Environment.ProcessPath!); }

    public void Install(string exe)
    {
        var command = $"\"{exe}\" \"%1\"";
        var classes = types.SelectMany(Targets).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using (var state = Registry.CurrentUser.CreateSubKey(stateKey)) // first, so that Remove can undo a run that stopped halfway
        {
            state.SetValue(CommandValue, command);
            state.SetValue(ListValue, classes);
        }
        foreach (var c in classes)
        {
            using var edit = Registry.CurrentUser.CreateSubKey(Classes + c + @"\shell\edit");
            edit.SetValue("NeverDefault", ""); // or a double-click would edit the types that no program opens
            using var k = edit.CreateSubKey("command");
            k.SetValue("", command);
        }
        Notify();
    }

    public void Remove()
    {
        using (var state = Registry.CurrentUser.OpenSubKey(stateKey, true))
        {
            if (state?.GetValue(ListValue) is not string[] classes) return;
            var command = state.GetValue(CommandValue) as string;
            foreach (var c in classes)
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Classes + c + @"\shell\edit\command"))
                    if (k?.GetValue("") as string != command) continue; // changed by someone else since
                Registry.CurrentUser.DeleteSubKeyTree(Classes + c + @"\shell\edit", false);
                DeleteIfEmpty(Classes + c + @"\shell");
                DeleteIfEmpty(Classes + c);
            }
            state.DeleteValue(ListValue, false);
            state.DeleteValue(CommandValue, false);
        }
        DeleteIfEmpty(stateKey);
        Notify();
    }

    /// <summary>When uninstalling: removes the entries unless they start another copy, such as a portable one.</summary>
    public void RemoveOwn()
    {
        try
        {
            using (var state = Registry.CurrentUser.OpenSubKey(stateKey))
                if (state?.GetValue(CommandValue) is not string command || !command.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase)) return;
            Remove();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // never stop the uninstaller
    }

    /// <summary>The classes to put the command in: none where Edit already belongs to another program.</summary>
    static List<string> Targets(string type)
    {
        var found = new List<string>();
        var byType = @"SystemFileAssociations\" + type;
        foreach (var c in ProgIds(type).Append(byType)) // a command on the program's class wins over one on the type
        {
            using var k = Registry.ClassesRoot.OpenSubKey(c + @"\shell\edit\command");
            if (k == null) { if (c == byType) found.Add(c); continue; }
            using var own = Registry.CurrentUser.OpenSubKey(Classes + c + @"\shell\edit");
            if (own != null || k.GetValue("DelegateExecute") != null || k.GetValue("") is not string s || !WindowsEditor().IsMatch(s)) return [];
            found.Add(c);
        }
        return found;
    }

    /// <summary>The classes of the program the user chose for an extension, and of the one it had from the start.</summary>
    static IEnumerable<string> ProgIds(string type)
    {
        if (!type.StartsWith('.')) yield break;
        using var choice = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{type}\UserChoice");
        if (choice?.GetValue("ProgId") is string { Length: > 0 } chosen) yield return chosen;
        using var k = Registry.ClassesRoot.OpenSubKey(type);
        if (k?.GetValue("") is string { Length: > 0 } id) yield return id;
    }

    static void DeleteIfEmpty(string key)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(key))
            if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
        Registry.CurrentUser.DeleteSubKey(key, false);
    }

    [GeneratedRegex(@"(^|[\\""])(notepad|powershell_ise)\.exe", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsEditor();

    static void Notify() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, 0, 0);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
