using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>Light or dark windows, as in the settings of Windows under personalization, colors.</summary>
internal static class Appearance
{
    private const string Place = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", Apps = "AppsUseLightTheme", System = "SystemUsesLightTheme";

    public static bool Dark
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Place);
            return key?.GetValue(Apps) is 0;
        }
        set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Place))
                foreach (var name in new[] { Apps, System }) key.SetValue(name, value ? 0 : 1, RegistryValueKind.DWord);
            // Every window is told, and one that hangs is left out.
            const uint settings = 0x1A, orNothing = 2;
            Task.Run(() => Native.SendMessageTimeoutW(0xFFFF, settings, 0, "ImmersiveColorSet", orNothing, 200, out _));
        }
    }
}

/// <summary>
/// Whether a contrast theme of Windows is on, in the settings under accessibility. Read once and again when Windows
/// tells that a setting is another one, because widgets ask for it whenever they are drawn.
/// </summary>
internal static class Contrast
{
    public static bool On { get; private set; } = Read();

    private static bool Read()
    {
        const uint get = 0x42;
        const int on = 1;
        var info = new Native.HIGHCONTRAST { Size = Marshal.SizeOf<Native.HIGHCONTRAST>() };
        return Native.HighContrast(get, info.Size, ref info, 0) && (info.Flags & on) != 0;
    }

    /// <returns>Whether it is different now.</returns>
    public static bool Look()
    {
        var before = On;
        return (On = Read()) != before;
    }
}

/// <summary>A picture of the whole screen, made and saved by Windows itself, as with the Windows key and Print Screen.</summary>
internal static class Capture
{
    private static string Folder
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            return key?.GetValue("{B7BEDE81-DF94-4682-A7D8-57A52620B86F}") is string { Length: > 0 } moved && Path.IsPathFullyQualified(moved)
                ? moved : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        }
    }

    private static HashSet<string> Files()
    {
        try { return [.. Directory.EnumerateFiles(Folder, "*.png")]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } // The first picture makes the folder.
    }

    /// <returns>The new file, or null when none came because another application has these keys.</returns>
    public static async Task<string?> Take()
    {
        var before = await Task.Run(Files);
        const byte windows = 0x5B, print = 0x2C;
        Native.Press(windows, print);
        for (var i = 0; i < 16; i++)
        {
            await Task.Delay(250);
            if (await Task.Run(() => Files().FirstOrDefault(f => !before.Contains(f))) is { } made) return made;
        }
        return null;
    }
}
