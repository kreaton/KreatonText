using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using KreatonText.Core;
using Microsoft.Win32;

namespace KreatonText.Tests;

/// <summary>Uses made-up file types only, so the real ones on the PC are never changed.</summary>
public sealed class EditVerbTests : IDisposable
{
    const string Classes = @"Software\Classes\", Exe = @"C:\Test\KreatonText.exe", Command = "\"" + Exe + "\" \"%1\"";
    readonly string _id = "kreatontest" + Guid.NewGuid().ToString("N")[..8];
    string Ext => "." + _id;
    string State => @"Software\" + _id;
    EditVerb Verb => new([Ext], State);

    public void Dispose()
    {
        foreach (var k in new[] { State, Classes + Ext, Classes + _id, Classes + @"SystemFileAssociations\" + Ext })
            Registry.CurrentUser.DeleteSubKeyTree(k, false);
    }

    static void Set(string key, string value) { using var k = Registry.CurrentUser.CreateSubKey(key); k.SetValue("", value); }
    static bool Exists(string key) { using var k = Registry.CurrentUser.OpenSubKey(key); return k != null; }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(int flags, int what, string assoc, string? verb, StringBuilder? result, ref int length);

    /// <summary>What Windows itself would run.</summary>
    static string? Shell(string ext, string? verb)
    {
        int n = 1000;
        var s = new StringBuilder(n);
        return AssocQueryString(0, 1, ext, verb, s, ref n) == 0 ? s.ToString() : null;
    }

    [Fact] public void AddsEditAndRemovesEveryTrace()
    {
        Verb.Install(Exe);
        Assert.True(Verb.Installed);
        Assert.Equal(Command, Shell(Ext, "edit"));
        Verb.Remove();
        Assert.False(Verb.Installed);
        Assert.False(Exists(State));
        Assert.False(Exists(Classes + @"SystemFileAssociations\" + Ext));
    }

    [Fact] public void WinsOverTheTextGroupAndLeavesOpenAlone()
    {
        Set(Classes + Ext, _id);
        using (var k = Registry.CurrentUser.CreateSubKey(Classes + Ext)) k.SetValue("PerceivedType", "text");
        Set(Classes + _id + @"\shell\open\command", "open.exe \"%1\"");
        Verb.Install(Exe);
        Assert.Equal(Command, Shell(Ext, "edit"));
        Assert.Equal("open.exe \"%1\"", Shell(Ext, null));
    }

    [Theory] [InlineData("\"C:\\Office\\MSOXMLED.EXE\" \"%1\"")] [InlineData("\"C:\\Program Files\\Notepad++\\notepad++.exe\" \"%1\"")] [InlineData("C:\\Windows\\notepad.exe %1")]
    public void LeavesTheUsersOwnEditCommand(string other)
    {
        Set(Classes + Ext, _id);
        Set(Classes + _id + @"\shell\edit\command", other);
        Verb.Install(Exe);
        Assert.Equal(other, Shell(Ext, "edit"));
        Verb.Remove();
        Assert.Equal(other, Shell(Ext, "edit"));
    }

    [Fact] public void RemoveLeavesACommandChangedSince()
    {
        var key = Classes + @"SystemFileAssociations\" + Ext + @"\shell\edit\command";
        Verb.Install(Exe);
        Set(key, "other.exe");
        Verb.Remove();
        Assert.True(Exists(key));
        Assert.False(Verb.Installed);
    }

    [Fact] public void DoubleClickStillAsksForAnUnknownType()
    {
        var file = Path.Combine(Path.GetTempPath(), _id + Ext);
        File.WriteAllText(file, "");
        try
        {
            var before = OnStaThread(() => DefaultVerb(file));
            Verb.Install(Exe);
            Assert.Equal(before, OnStaThread(() => DefaultVerb(file)));
            Assert.NotEqual("edit", before);
        }
        finally { File.Delete(file); }
    }

    static string OnStaThread(Func<string> read)
    {
        string? result = null;
        Exception? error = null;
        var t = new Thread(() => { try { result = read(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        return error == null ? result! : throw new InvalidOperationException("Could not read the menu", error);
    }

    /// <summary>The command in bold in Explorer's menu: what a double-click does.</summary>
    static string DefaultVerb(string file)
    {
        SHCreateItemFromParsingName(file, 0, typeof(IShellItem).GUID, out var item);
        item.BindToHandler(0, new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"), typeof(IContextMenu).GUID, out var menu);
        var h = CreatePopupMenu();
        try
        {
            menu.QueryContextMenu(h, 0, 1, 0x7fff, 1 /* CMF_DEFAULTONLY */);
            int id = GetMenuDefaultItem(h, 0, 0);
            var s = new StringBuilder(300);
            return id > 0 && menu.GetCommandString(id - 1, 4 /* GCS_VERBW */, 0, s, 300) == 0 ? s.ToString() : "";
        }
        finally { DestroyMenu(h); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string name, nint context, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern int GetMenuDefaultItem(nint menu, uint byPosition, uint flags);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { void BindToHandler(nint context, in Guid handler, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu); }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand(nint info);
        [PreserveSig] int GetCommandString(nint id, uint type, nint reserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint size);
    }
}
