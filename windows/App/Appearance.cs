using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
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

/// <summary>
/// A picture of the whole screen in the folder of Windows and in the clipboard. It is taken at once. Windows itself is
/// slower, so it is only asked when DeskKitty may not read the screen or write into the folder.
/// </summary>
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

    /// <returns>The new file, or null when there is none.</returns>
    public static async Task<string?> Take()
    {
        var picture = await Task.Run(() =>
        {
            Native.DwmFlush(); // What was just closed is gone.
            Native.DwmFlush();
            // All monitors together.
            return Shot.Picture(Native.GetSystemMetrics(76), Native.GetSystemMetrics(77), Native.GetSystemMetrics(78), Native.GetSystemMetrics(79));
        });
        if (picture is null) return await Ask();
        if (SystemParameters.ClientAreaAnimation) new Thread(Flash) { IsBackground = true }.Start();
        var saved = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            try { Clipboard.SetImage(picture); }
            catch (ExternalException) { } // Another application keeps it. The file is still there.
            saved.SetResult(Save(picture));
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return await saved.Task ?? await Ask();
    }

    private static string? Save(BitmapSource picture)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var name = Path.Combine(Folder, $"스크린샷 {DateTime.Now:yyyy-MM-dd HHmmss}");
            var file = name + ".png";
            for (var i = 2; File.Exists(file); i++) file = $"{name} ({i}).png";
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var to = new FileStream(file, FileMode.CreateNew);
            png.Save(to);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or ExternalException) { return null; }
    }

    /// <summary>A short light on the main monitor tells that the picture was taken.</summary>
    private static void Flash()
    {
        const double time = 200, strong = 110;
        const long style = Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | 0x80000;
        const uint white = 6, popup = 0x80000000;
        var window = Native.CreateWindowExW((uint)style, "Static", "DeskKitty", popup | white, 0, 0, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1), 0, 0, 0, 0);
        if (window == 0) return;
        try
        {
            Native.SetLayeredWindowAttributes(window, 0, 0, 2);
            Native.ShowWindow(window, 8);
            Native.UpdateWindow(window);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalMilliseconds is var now && now < time)
            {
                Native.SetLayeredWindowAttributes(window, 0, (byte)(strong * (1 - now / time)), 2);
                Next();
            }
        }
        finally { Native.DestroyWindow(window); }
    }

    /// <summary>Waits for the next picture of the screen.</summary>
    private static void Next()
    {
        Answer();
        var from = System.Diagnostics.Stopwatch.GetTimestamp();
        if (Native.DwmFlush() != 0 || System.Diagnostics.Stopwatch.GetTimestamp() - from < System.Diagnostics.Stopwatch.Frequency / 1000) Thread.Sleep(4);
    }

    /// <summary>Other programs wait for the answer of every window.</summary>
    private static void Answer()
    {
        while (Native.PeekMessageW(out var message, 0, 0, 0, 1)) Native.DispatchMessageW(ref message);
    }

    /// <summary>Windows does it, as with the Windows key and Print Screen.</summary>
    /// <returns>The new file, or null when none came because another application has these keys.</returns>
    public static async Task<string?> Ask()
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
