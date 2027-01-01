using Microsoft.Win32;

namespace KreatonText.Core;

/// <summary>"Edit with Kreaton Text" for files in Explorer. Current user only, so no administrator rights are needed.</summary>
public static class ShellMenu
{
    const string Key = @"Software\Classes\*\shell\KreatonText", Label = "Edit with Kreaton Text";

    public static bool Installed { get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k != null; } }

    public static void Toggle()
    {
        if (Installed) { Registry.CurrentUser.DeleteSubKeyTree(Key, false); return; }
        var exe = Environment.ProcessPath!;
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        k.SetValue("", Label);
        k.SetValue("Icon", $"\"{exe}\"");
        using var c = k.CreateSubKey("command");
        c.SetValue("", $"\"{exe}\" \"%1\"");
    }

    /// <summary>After an update: gives an entry made by an earlier version the current name of the app.</summary>
    public static void Relabel()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            k?.SetValue("", Label);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // never stop the update
    }

    /// <summary>When uninstalling: removes the entry unless it starts another copy, such as a portable one.</summary>
    public static void RemoveOwn()
    {
        try
        {
            using (var c = Registry.CurrentUser.OpenSubKey(Key + @"\command"))
                if (c?.GetValue("") is not string command || !command.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase)) return;
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // never stop the uninstaller
    }
}
