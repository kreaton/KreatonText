using System;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace KreatonText.Core;

/// <summary>"Edit with KreatonText" for files in Explorer. Current user only, so no administrator rights are needed.</summary>
[SupportedOSPlatform("windows")]
public static class ShellMenu
{
    const string Key = @"Software\Classes\*\shell\KreatonText";

    public static bool Installed { get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k != null; } }

    public static void Toggle()
    {
        if (Installed) { Registry.CurrentUser.DeleteSubKeyTree(Key, false); return; }
        var exe = Environment.ProcessPath!;
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        k.SetValue("", "Edit with KreatonText");
        k.SetValue("Icon", $"\"{exe}\"");
        using var c = k.CreateSubKey("command");
        c.SetValue("", $"\"{exe}\" \"%1\"");
    }
}
