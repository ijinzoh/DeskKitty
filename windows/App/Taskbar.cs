using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// Puts the taskbar of the main monitor away while the Dock takes its place. What it was like before is
/// written down first, and a second process brings it back when DeskKitty ends without doing so.
/// </summary>
internal static class Taskbar
{
    public const string Watch = "--watch";
    private const uint GetState = 4, SetState = 10;
    private const nint AutoHide = 1;
    private const nint Layered = 0x80000;
    private const uint Alpha = 2;
    private static Process? guard;
    private static volatile bool lent;

    private sealed class Before
    {
        public bool AutoHide { get; set; }
    }

    public static bool Away { get; private set; }
    public static bool Lent => lent;
    public static nint Bar => Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
    private static string Note => Store.At("taskbar.json");

    private static Native.APPBARDATA Data => new() { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = Bar };

    public static nint State
    {
        get
        {
            var data = Data;
            return Native.SHAppBarMessage(GetState, ref data);
        }
        private set
        {
            var data = Data;
            data.lParam = value;
            Native.SHAppBarMessage(SetState, ref data);
        }
    }

    public static void Hide()
    {
        if (!Away)
        {
            if (Bar == 0) return;
            if (Settings.Now.TopBar) HiddenIcons.Learn();
            var state = State;
            // A note left by a crash describes the original state better than what is there now.
            if (!File.Exists(Note) && !Store.Save("taskbar.json", new Before { AutoHide = (state & AutoHide) != 0 })) return;
            Guard();
            State = state | AutoHide; // Gives its space back. Hiding the window alone would leave a gap.
            Away = true;
        }
        Keep();
    }

    /// <summary>Windows shows the taskbar again by itself, for example with the Start menu.</summary>
    public static void Keep()
    {
        if (Away && !lent && Bar is not 0 and var bar && Native.IsWindowVisible(bar)) Native.ShowWindow(bar, 0);
    }

    /// <summary>
    /// Its buttons only answer while it is shown. So it is shown for a moment, but completely transparent,
    /// which also lets every click through.
    /// </summary>
    /// <param name="unfolded">
    /// In Windows 11 it has no buttons at all while it is folded away at the edge. Unfolding makes
    /// maximized windows smaller for a moment, so it is only for what cannot be done in another way.
    /// </param>
    public static T Lend<T>(bool unfolded, Func<nint, T> use)
    {
        var bar = Bar;
        if (!Away || bar == 0) return use(bar);
        lent = true;
        var style = Native.GetWindowLongPtr(bar, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(bar, Native.GWL_EXSTYLE, style | Layered);
        try
        {
            if (Native.SetLayeredWindowAttributes(bar, 0, 0, Alpha))
            {
                if (unfolded) State &= ~AutoHide;
                Native.ShowWindow(bar, 8);
            }
            return use(bar);
        }
        finally
        {
            if (Away)
            {
                Native.ShowWindow(bar, 0);
                if (unfolded) State |= AutoHide;
            }
            Native.SetLayeredWindowAttributes(bar, 0, 255, Alpha);
            Native.SetWindowLongPtr(bar, Native.GWL_EXSTYLE, style);
            lent = false;
        }
    }

    public static void Show()
    {
        if (guard is not null)
        {
            // The installer replaces the program file next, so the second process must be gone.
            try
            {
                guard.Kill();
                guard.WaitForExit(2000);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            guard.Dispose();
            guard = null;
        }
        Away = false;
        Restore(Note);
    }

    private static void Restore(string note)
    {
        if (!File.Exists(note) || Bar is not (not 0 and var bar)) return;
        var hidden = false;
        try { hidden = Json.Read<Before>(File.ReadAllText(note))?.AutoHide == true; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        // DeskKitty ended in the moment in which it was transparent.
        if (Native.GetLayeredWindowAttributes(bar, out _, out var alpha, out var flags) && (flags & Alpha) != 0 && alpha == 0) Native.SetLayeredWindowAttributes(bar, 0, 255, Alpha);
        Native.ShowWindow(bar, 8); // Without activating it.
        State = hidden ? State | AutoHide : State & ~AutoHide;
        try { File.Delete(note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Guard()
    {
        try { guard = Process.Start(Environment.ProcessPath!, [Watch, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), Note]); }
        catch (System.ComponentModel.Win32Exception) { } // The next start still restores the taskbar.
    }

    /// <summary>The whole job of the second process.</summary>
    public static int Stand(string process, string note)
    {
        try
        {
            using var app = Process.GetProcessById(int.Parse(process, CultureInfo.InvariantCulture));
            app.WaitForExit();
        }
        catch (ArgumentException) { } // It has already ended.
        Restore(note);
        if (Path.GetDirectoryName(note) is { } folder) DesktopBin.Show(folder);
        return 0;
    }
}

/// <summary>Keeps a strip at the bottom or the top of the main monitor free, so that maximized windows end above the Dock and begin below the top bar.</summary>
internal sealed class Strip(nint window, bool above = false)
{
    private const uint Add = 0, Remove = 1, Ask = 2, Set = 3, Top = 1, Bottom = 3;
    private bool added;
    private Native.RECT held;

    /// <summary>Returns the outer line of the strip. A visible taskbar is between it and the edge of the screen.</summary>
    public double Hold(DisplayInfo screen, double height)
    {
        var data = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = window, uEdge = above ? Top : Bottom, uCallbackMessage = 0x8000 + 77 };
        if (!added)
        {
            added = Native.SHAppBarMessage(Add, ref data) != 0;
            held = default;
            if (!added) return above ? screen.Work.Y : screen.Work.Bottom;
        }
        if (Taskbar.Lent && !held.Equals(default(Native.RECT))) return screen.ToLayout(0, above ? held.Top : held.Bottom).Y;
        var (x, y, w, h) = screen.ToPixels(screen.Frame);
        var tall = (int)Box.Round(height * screen.Scale);
        data.rc = new() { Left = x, Right = x + w, Top = above ? y : y + h - tall, Bottom = above ? y + tall : y + h };
        Native.SHAppBarMessage(Ask, ref data);
        if (above) data.rc.Bottom = data.rc.Top + tall; else data.rc.Top = data.rc.Bottom - tall;
        if (!data.rc.Equals(held))
        {
            Native.SHAppBarMessage(Set, ref data);
            held = data.rc;
        }
        return screen.ToLayout(0, above ? held.Top : held.Bottom).Y;
    }

    /// <summary>Returns true when there was something to give back.</summary>
    public bool Release()
    {
        if (!added) return false;
        var data = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = window };
        Native.SHAppBarMessage(Remove, ref data);
        added = false;
        return true;
    }

    /// <summary>
    /// Explorer started again and no longer knows about the strip. Windows 10 says the same after another scale of
    /// the screen, but still knows it. Then it would not be taken a second time and never be given back.
    /// </summary>
    public void Forget() => Release();
}
