using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>The window of Windows with the icons behind the arrow of the taskbar, below the top bar instead of beside the taskbar.</summary>
internal static class HiddenIcons
{
    private static bool busy, none;
    private static nint before;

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
            if (none || Taskbar.Bar == 0) return false;
            const int style = -16;
            const nint visible = 0x10000000;
            return Arrow is not (not 0 and var arrow) || (Native.GetWindowLongPtr(arrow, style) & visible) != 0;
        }
    }

    /// <summary>Explorer started again.</summary>
    public static void Forget() => none = false;

    private static bool Seen(nint h) => Native.IsWindowVisible(h) && !Apps.Cloaked(h);

    public static async void Toggle(DisplayInfo screen, double right, double top)
    {
        if (busy) return;
        busy = true;
        try
        {
            if (Open)
            {
                Native.SetForegroundWindow(before != 0 && Native.IsWindowVisible(before) ? before : Native.FindWindowExW(0, 0, "Progman", null));
                await Leave();
                return;
            }
            before = Native.GetForegroundWindow();
            var (x, y, _, _) = screen.ToPixels(new(right, top, 1, 1));
            var least = screen.ToPixels(screen.Frame).X;
            none = !await Task.Run(() => Show(x, y, least));
        }
        finally { busy = false; }
    }

    /// <summary>Another application came to the front.</summary>
    public static async void Close()
    {
        if (busy || !Open) return;
        busy = true;
        try { await Leave(); }
        finally { busy = false; }
    }

    /// <summary>It mostly closes by itself when another window comes to the front, but not always in Windows 11.</summary>
    private static async Task Leave()
    {
        await Task.Delay(200);
        if (!Open) return;
        var front = Native.GetForegroundWindow();
        await Task.Run(() => Taskbar.Lend(Arrow == 0, Push));
        if (front != 0 && front != Window && Native.GetForegroundWindow() != front) Native.SetForegroundWindow(front);
    }

    private static bool Show(int right, int top, int least)
    {
        var found = Taskbar.Lend(Arrow == 0, bar =>
        {
            // The arrow also closes the window, and it can still believe that the window is open.
            for (var i = 0; i < 2; i++)
            {
                if (!Push(bar)) return false;
                if (Until(900, () => Open)) return true;
            }
            return true;
        });
        if (!found || !Open)
        {
            if (before != 0) Native.SetForegroundWindow(before);
            return found;
        }
        // Windows puts it beside the taskbar, and can do so once more while it appears.
        Until(300, () =>
        {
            var h = Window;
            if (Native.GetWindowRect(h, out var r) && (r.Top != top || r.Right != right))
                Native.SetWindowPos(h, Native.HWND_TOPMOST, Math.Max(least, right - (r.Right - r.Left)), top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            return false;
        });
        if (Window is not 0 and var shown && Native.GetForegroundWindow() != shown) Native.SetForegroundWindow(shown);
        return true;
    }

    private static bool Push(nint bar)
    {
        const uint click = 0xF5;
        if (Arrow is not 0 and var arrow) return Native.PostMessageW(arrow, click, 0, 0);
        try { return Automation(bar); }
        catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException) { return true; } // It may work the next time.
    }

    /// <summary>Apart from the rest, so that its library is not loaded before the first click.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Automation(nint bar)
    {
        AutomationElement? arrow = null;
        var which = new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"), new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton"));
        Until(3000, () => (arrow = AutomationElement.FromHandle(bar).FindFirst(TreeScope.Descendants, which)) is not null);
        if (arrow is null) return false;
        ((InvokePattern)arrow.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        return true;
    }

    private static bool Until(int milliseconds, Func<bool> done)
    {
        for (var time = Stopwatch.StartNew(); time.ElapsedMilliseconds < milliseconds; Thread.Sleep(5)) if (done()) return true;
        return false;
    }
}
