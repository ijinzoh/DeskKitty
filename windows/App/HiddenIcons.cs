using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The window of Windows with the icons behind the arrow of the taskbar, below the top bar instead of beside the
/// taskbar, and with glass over it.
/// </summary>
internal static class HiddenIcons
{
    private static bool busy;
    /// <summary>When there were no icons. An application can add one later, so the arrow comes back after some time.</summary>
    private static DateTime empty;
    private static nint before;
    private static HiddenGlass? glass;
    /// <summary>
    /// The arrow of Windows 11, an AutomationElement. Once it was found it can be pushed while the taskbar is away.
    /// Without it the taskbar has to unfold, and every maximized window becomes smaller for a moment.
    /// </summary>
    private static object? known;

    /// <summary>It opened or closed.</summary>
    public static Action Changed { get; set; } = () => { };
    /// <summary>Whether the glass is there. The window of Windows is open a little earlier.</summary>
    public static bool Shown => glass is { On: true };
#if DESKKITTY_TESTS
    public static HiddenGlass? Glass => glass;
    public static bool Learned => known is not null;
#endif

    /// <summary>In Windows 11 it only exists after it was opened once. The second name is from Windows 10.</summary>
    public static nint Window => Native.FindWindowExW(0, 0, "TopLevelWindowForOverflowXamlIsland", null) is not 0 and var h ? h : Native.FindWindowExW(0, 0, "NotifyIconOverflowWindow", null);
    public static bool Open => Window is not 0 and var h && Seen(h);

    /// <summary>The arrow of Windows 10. In Windows 11 it is not a window.</summary>
    private static nint Arrow => Native.FindWindowExW(Taskbar.Bar, 0, "TrayNotifyWnd", null) is not 0 and var tray ? Native.FindWindowExW(tray, 0, "Button", null) : 0;

    /// <summary>Whether there is an arrow. Windows 11 only tells when it is asked for it.</summary>
    public static bool Known
    {
        get
        {
            if ((DateTime.UtcNow - empty).TotalMinutes < 10 || Taskbar.Bar == 0) return false;
            const int style = -16;
            const nint visible = 0x10000000;
            return Arrow is not (not 0 and var arrow) || (Native.GetWindowLongPtr(arrow, style) & visible) != 0;
        }
    }

    /// <summary>Explorer started again.</summary>
    public static void Forget() => (empty, known) = (default, null);

    /// <summary>Finds the arrow of Windows 11 while the taskbar is still shown.</summary>
    public static void Learn()
    {
        if (Arrow != 0 || known is not null || Taskbar.Bar is not (not 0 and var bar)) return;
        // Explorer may be busy, for example after signing in. Then the first click finds it.
        Task.Run(() => Safely(() => Find(bar, 0))).Wait(500);
    }

    private static bool Seen(nint h) => Native.IsWindowVisible(h) && !Apps.Cloaked(h);

    public static async void Toggle(DisplayInfo screen, double right, double top)
    {
        if (busy) return;
        busy = true;
        try
        {
            if (Open)
            {
                glass?.Leave();
                Native.SetForegroundWindow(before != 0 && Native.IsWindowVisible(before) ? before : Native.FindWindowExW(0, 0, "Progman", null));
                await Leave();
                return;
            }
            before = Native.GetForegroundWindow();
            var (x, y, _, _) = screen.ToPixels(new(right, top, 1, 1));
            var least = screen.ToPixels(screen.Frame).X;
            var (found, icons) = await Task.Run(() => Show(x, y, least, screen.Scale));
            empty = found ? default : DateTime.UtcNow;
            if (icons is null || !Open) return;
            glass ??= new();
            glass.Show(screen, icons, x, y, least);
        }
        finally
        {
            busy = false;
            Changed();
        }
    }

    /// <summary>Another application came to the front.</summary>
    public static async void Close()
    {
        if (busy || !Open) return;
        busy = true;
        glass?.Leave();
        try { await Leave(); }
        finally
        {
            busy = false;
            Changed();
        }
    }

    /// <summary>It mostly closes by itself when another window comes to the front, but not always in Windows 11.</summary>
    private static async Task Leave()
    {
        await Task.Delay(200);
        if (!Open) return;
        var front = Native.GetForegroundWindow();
        await Task.Run(() => Push(false));
        if (front != 0 && front != Window && Native.GetForegroundWindow() != front) Native.SetForegroundWindow(front);
    }

    /// <summary>Opens it out of sight and reads its icons. Without them it is shown as Windows draws it.</summary>
    private static (bool Found, TrayIcons? Icons) Show(int right, int top, int least, double scale)
    {
        var found = true;
        // The arrow also closes the window, and it can still believe that the window is open. At last it is searched again.
        for (var i = 0; i < 3 && found && !Open; i++)
        {
            found = Push(i == 2);
            if (found) Until(900, () => Open);
        }
        if (!found || !Open)
        {
            if (before != 0) Native.SetForegroundWindow(before);
            return (found, null);
        }
        byte[]? last = null;
        TrayIcons? icons = null;
        // Its content comes with a motion, so it is ready when two pictures are the same.
        Until(1200, () =>
        {
            var h = Window;
            Aside(h);
            if (Read(h, out var w, out var tall) is not { } now) return true;
            var still = last is not null && now.SequenceEqual(last);
            last = now;
            if (!still) return false;
            icons = TrayIcons.Read(now, w, tall, scale);
            return icons is not null;
        });
        if (icons is not null)
        {
            Front();
            return (true, icons);
        }
        // Windows puts it beside the taskbar, and can do so once more while it appears.
        Until(300, () =>
        {
            var h = Window;
            if (Native.GetWindowRect(h, out var r) && (r.Top != top || r.Right != right))
                Native.SetWindowPos(h, Native.HWND_TOPMOST, Math.Max(least, right - (r.Right - r.Left)), top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            return false;
        });
        Front();
        return (true, null);
    }

    /// <summary>Only a window in front closes when the user clicks somewhere else.</summary>
    private static void Front()
    {
        if (Window is not 0 and var shown && Native.GetForegroundWindow() != shown) Native.SetForegroundWindow(shown);
    }

    /// <summary>Above the screen, where nobody sees it.</summary>
    public static void Aside(nint h)
    {
        if (Native.GetWindowRect(h, out var r) && r.Top != Far)
            Native.SetWindowPos(h, 0, r.Left, Far, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }
    private const int Far = -8000;

    public static byte[]? Read(nint h, out int wide, out int high)
    {
        (wide, high) = Native.GetWindowRect(h, out var r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);
        return wide is > 0 and < 4000 && high is > 0 and < 4000 ? Shot.Read(h, wide, high) : null;
    }

    /// <returns>False when there is no arrow.</returns>
    private static bool Push(bool search)
    {
        const uint click = 0xF5;
        if (Arrow is not 0 and var arrow) return Taskbar.Lend(false, _ => Native.PostMessageW(arrow, click, 0, 0));
        if (!search && known is not null && Safely(Invoke) == true) return true;
        known = null;
        if (Taskbar.Lend(true, bar => Safely(() => Find(bar, 1500))) == false) return false;
        Safely(Invoke);
        return true;
    }

    /// <summary>Null when Explorer did not answer or the arrow has just gone. It may work the next time.</summary>
    private static bool? Safely(Func<bool> act)
    {
        try { return act(); }
        catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException) { return null; }
    }

    // Apart from the rest, so that the library is not loaded in Windows 10 or without the top bar.

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Find(nint bar, int milliseconds)
    {
        AutomationElement? arrow = null;
        var which = new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"), new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton"));
        bool Look() => (arrow = AutomationElement.FromHandle(bar).FindFirst(TreeScope.Descendants, which)) is not null;
        if (!Look()) Until(milliseconds, Look);
        known = arrow;
        return arrow is not null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Invoke()
    {
        if (known is not AutomationElement arrow) return false;
        ((InvokePattern)arrow.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        return true;
    }

    private static bool Until(int milliseconds, Func<bool> done)
    {
        for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < milliseconds; Thread.Sleep(5)) if (done()) return true;
        return false;
    }
}
