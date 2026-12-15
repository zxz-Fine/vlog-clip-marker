using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ClipMarker.Services;

public static class WindowsIntegrationService
{
    private const string ProgId = "ClipMarker.Video";
    private const string ContextMenuKey = "ClipMarkerOpen";
    private static readonly string[] AssocExts = [".mp4"];

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT fileOp);

    public static bool MoveToRecycleBin(string path)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 3, // FO_DELETE
            pFrom = path + "\0\0",
            fFlags = 0x0040 | 0x0010 | 0x0004 // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT
        };
        return SHFileOperation(ref op) == 0;
    }

    public static bool IsDefaultAssociationRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        return k != null;
    }

    public static void RegisterDefaultDoubleClick(string exePath)
    {
        using (var cmd = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}\shell\open\command"))
            cmd.SetValue("", $"\"{exePath}\" --play \"%1\"");

        foreach (var ext in AssocExts)
        {
            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}");
            var cur = extKey.GetValue("") as string;
            if (!string.IsNullOrEmpty(cur) && cur != ProgId)
                extKey.SetValue("ClipMarker_BackupProgId", cur);
            extKey.SetValue("", ProgId);
            using var openWith = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            openWith.SetValue(ProgId, "");
        }
        NotifyShell();
    }

    public static void UnregisterDefaultDoubleClick()
    {
        foreach (var ext in AssocExts)
        {
            using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}", true);
            if (extKey != null && (extKey.GetValue("") as string) == ProgId)
            {
                var backup = extKey.GetValue("ClipMarker_BackupProgId") as string;
                if (!string.IsNullOrEmpty(backup)) extKey.SetValue("", backup);
                else extKey.DeleteValue("", false);
                extKey.DeleteValue("ClipMarker_BackupProgId", false);
            }
        }
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ProgId}", false);
        NotifyShell();
    }

    public static bool IsContextMenuRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\Directory\shell\{ContextMenuKey}");
        return k != null;
    }

    public static void SetContextMenu(bool enabled, string exePath)
    {
        string[] roots = [@"Software\Classes\Directory\shell", @"Software\Classes\Directory\Background\shell", @"Software\Classes\*\shell"];
        foreach (var r in roots)
        {
            if (enabled)
            {
                using var k = Registry.CurrentUser.CreateSubKey($@"{r}\{ContextMenuKey}");
                k.SetValue("", "用素材快审打开");
                k.SetValue("Icon", $"\"{exePath}\",0");
                using var cmd = k.CreateSubKey("command");
                var arg = r.Contains("Background") ? "--dir \"%V\"" : (r.Contains("\\*") ? "--main \"%1\"" : "--dir \"%1\"");
                cmd.SetValue("", $"\"{exePath}\" {arg}");
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"{r}\{ContextMenuKey}", false);
            }
        }
        NotifyShell();
    }

    private static void NotifyShell() => SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
}
