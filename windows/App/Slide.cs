using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskKitty;

/// <summary>
/// Lets windows move softly when the top bar takes its place or gives it back. Windows changes their size at once and
/// every application then draws itself again, which looks like a jolt. So that happens below a picture of them, which
/// glides to the new place afterwards and is taken away there. Everything is on a thread of its own, because this one waits
/// for Explorer meanwhile. Nothing of it exists at other times.
/// </summary>
internal sealed class Slide
{
    private const double Time = 240, Frame = 22, Fade = 110, Calm = 60, Most = 500;
    private readonly ManualResetEventSlim ready = new(), go = new(), done = new();
    private readonly Native.RECT area;
    private readonly int by;
    private readonly bool down;
    private readonly List<(nint Window, int Top)> windows;
    private readonly Action<Action> arrived;
    private nint cover;
#if DESKKITTY_TESTS
    /// <summary>What the last one did, in milliseconds since the picture was asked for.</summary>
    public static List<(double At, string What)> Log { get; private set; } = [];
    private readonly Stopwatch whole = Stopwatch.StartNew();
#endif
    [Conditional("DESKKITTY_TESTS")]
    private void Note(string what)
    {
#if DESKKITTY_TESTS
        Log.Add((whole.Elapsed.TotalMilliseconds, what));
#endif
    }

    /// <summary>The picture is over the windows now and looks like them. Returns null when Windows does not allow one.</summary>
    /// <param name="area">The windows together, with the place of the bar, in pixels.</param>
    /// <param name="by">The height of the bar.</param>
    /// <param name="down">Whether the windows make room for the bar or get the place back.</param>
    /// <param name="arrived">Called on the other thread before the picture goes away. It has to call what it gets.</param>
    public static Slide? Start(Native.RECT area, int by, bool down, IEnumerable<nint> windows, Action<Action> arrived)
    {
        if (area.Right - area.Left < 16 || area.Bottom - area.Top < 4 * by || by <= 0) return null;
        var slide = new Slide(area, by, down, windows, arrived);
        new Thread(slide.Run) { IsBackground = true, Name = "slide" }.Start();
        slide.ready.Wait();
        return slide.cover != 0 ? slide : null;
    }

    private Slide(Native.RECT area, int by, bool down, IEnumerable<nint> windows, Action<Action> arrived)
    {
        (this.area, this.by, this.down, this.arrived) = (area, by, down, arrived);
        this.windows = [.. windows.Select(h => (h, Top(h)))];
    }

    /// <summary>Puts a window right below the picture. Windows shows every window above the others at first.</summary>
    public void Under(nint other) =>
        Native.SetWindowPos(other, cover, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);

    /// <summary>The bar is drawn below the picture, and the windows begin to move.</summary>
    public void Go() => go.Set();

    private static int Top(nint h) => Native.GetWindowRect(h, out var r) ? r.Top : int.MinValue;

    private void Run()
    {
        // The lowest lines are never in the picture, because there the windows end at the same place before and after.
        int w = area.Right - area.Left, h = area.Bottom - area.Top - by;
        int from = down ? area.Top : area.Top + by, to = down ? area.Top + by : area.Top;
#if DESKKITTY_TESTS
        Log = [];
#endif
        nint screen = 0, memory = 0, picture = 0, old = 0, window = 0;
        try
        {
            var info = new Native.BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            screen = Native.GetDC(0);
            memory = Native.CreateCompatibleDC(screen);
            picture = Native.CreateDIBSection(screen, ref info, 0, out _, 0, 0);
            if (memory == 0 || picture == 0) return;
            old = Native.SelectObject(memory, picture);
            Native.DwmFlush(); // What was just closed is gone.
            if (!Native.BitBlt(memory, 0, 0, w, h, screen, area.Left, from, 0x00CC0020)) return;
            // Clicks go through it to the windows.
            const long style = Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | 0x80000;
            window = Native.CreateWindowExW((uint)style, "Static", "DeskKitty", 0x80000000, area.Left, from, w, h, 0, 0, 0, 0);
            if (window == 0 || !Paint(255, from)) return;
            Native.ShowWindow(window, 8);
            Native.DwmFlush();
            cover = window;
            Note("shown");
            ready.Set();
            for (var i = 0; i < 400 && !go.Wait(5); i++) Answer();

            Note("go");
            // First the windows move below the picture, which stays where it is. Meanwhile the computer is busy with them.
            var clock = Stopwatch.StartNew();
            double last = 0;
            var tops = windows.ConvertAll(a => a.Top);
            while (clock.Elapsed.TotalMilliseconds is var now && (last > 0 ? now - last < Calm : now < Most))
            {
                Next();
                var seen = windows.ConvertAll(a => Top(a.Window));
                if (seen.SequenceEqual(tops)) continue;
                (tops, last) = (seen, clock.Elapsed.TotalMilliseconds);
                Note("windows moved");
            }
            // A frame that comes late makes it longer, but never lets it jump.
            clock.Restart();
            for (double part = 0, before = 0; part < 1;)
            {
                Next();
                var now = clock.Elapsed.TotalMilliseconds;
                part = Math.Min(1, part + Math.Min(now - before, Frame) / Time);
                before = now;
                var at = from + (int)Math.Round((to - from) * part * part * (3 - 2 * part));
                Native.SetWindowPos(window, 0, area.Left, at, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                Note($"{at - area.Top}");
            }
            Note("there");
            Finish();
            Note("fades");
            clock.Restart();
            while (clock.Elapsed.TotalMilliseconds is var now && now < Fade)
            {
                Paint((byte)(255 * (1 - now / Fade)), to);
                Next();
            }
        }
        finally
        {
            Note("end");
            if (window != 0) Native.DestroyWindow(window);
            if (old != 0) Native.SelectObject(memory, old);
            if (picture != 0) Native.DeleteObject(picture);
            if (memory != 0) Native.DeleteDC(memory);
            if (screen != 0) Native.ReleaseDC(0, screen);
            ready.Set();
        }

        bool Paint(byte alpha, int y)
        {
            var place = new Native.POINT { X = area.Left, Y = y };
            var size = new Native.SIZE { Width = w, Height = h };
            var start = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { Alpha = alpha };
            return Native.UpdateLayeredWindow(window, 0, ref place, ref size, memory, ref start, 0, ref blend, 2);
        }

        void Finish()
        {
            arrived(done.Set);
            for (var i = 0; i < 80 && !done.Wait(5); i++) Answer();
            Native.DwmFlush();
        }
    }

    /// <summary>Waits for the next picture of the screen.</summary>
    public static void Next()
    {
        Answer();
        var from = Stopwatch.GetTimestamp();
        if (Native.DwmFlush() != 0 || Stopwatch.GetTimestamp() - from < Stopwatch.Frequency / 1000) Thread.Sleep(4);
    }

    /// <summary>Windows tells every window about the new place and waits for the answer.</summary>
    private static void Answer()
    {
        while (Native.PeekMessageW(out var message, 0, 0, 0, 1)) Native.DispatchMessageW(ref message);
    }
}
