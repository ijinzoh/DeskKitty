using System;
using System.IO;
using System.Security;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>
/// Puts the Recycle Bin of the desktop away while the Dock shows its own. This is the switch that Windows
/// has in its own settings. A note tells that DeskKitty used it, so one the user hid stays hidden.
/// </summary>
internal static class DesktopBin
{
    public const string File = "bin.json";
    private const string Place = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
    private const string Bin = "{645FF040-5081-101B-9F08-00AA002F954E}";
    private static bool asked;

    public static bool Hidden
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Place);
            return key?.GetValue(Bin) is int and not 0;
        }
        private set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Place)) key.SetValue(Bin, value ? 1 : 0, RegistryValueKind.DWord);
            // The desktop reads the switch again. Windows 11 can leave out the first message while something covers the desktop.
            Native.SHChangeNotify(0x08000000, 0, 0, 0);
            var icons = Native.FindWindowExW(Desk.Host, 0, "SHELLDLL_DefView", null);
            if (icons != 0) Native.PostMessageW(icons, 0x111, 0x7103, 0); // The command Refresh of its menu.
        }
    }

    public static void Hide()
    {
        if (asked) return; // Whoever shows it again in the settings of Windows wants to see it.
        asked = true;
        try
        {
            if (Hidden) return;
            AtomicFile.Write(Store.At(File), "{}");
            Hidden = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }

    public static void Show() => Show(Store.Folder);

    /// <summary>Also for the second process, which only knows where the notes are.</summary>
    public static void Show(string folder)
    {
        asked = false;
        var note = Path.Combine(folder, File);
        if (!System.IO.File.Exists(note)) return;
        try
        {
            if (Hidden) Hidden = false;
            System.IO.File.Delete(note);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }
}
