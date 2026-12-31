using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// Glass with the hidden icons, exactly over the window of Windows. That one is still there and gets every click,
/// so that tips, menus and moving an icon work as always. Nothing about it is changed except its place.
/// </summary>
internal sealed class HiddenGlass : Tile
{
    private const double Room = 8, Round = 20, Shade = Bubble.Shade;
    private readonly WidgetWindow window;
    private readonly DispatcherTimer watch = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Pane pane = new();
    private DisplayInfo screen = Displays.Primary;
    private TrayIcons? icons;
    private BitmapSource? image;
    private Scenery? behind;
    private GlassLook look = GlassLook.Panel(1);
    private int right, top, least, x, y, wide, high, ticks;
    private (int Column, int Row)? hover;
    private bool on, ready, reading;

    public bool On => on;
    public WidgetWindow Window => window;
    public GlassLook Look => look;
    public TrayIcons? Icons => icons;

    public HiddenGlass() : base("숨은 아이콘")
    {
        window = new("숨은 아이콘 유리", this, Level.Top);
        window.PassThrough(true);
        watch.Tick += (_, _) => Watch();
    }

    /// <summary>The window of Windows is still out of sight.</summary>
    /// <param name="right">Where the glass ends, in pixels.</param>
    public void Show(DisplayInfo on, TrayIcons icons, int right, int top, int least)
    {
        (screen, this.right, this.top, this.least, this.on, ready, hover, ticks) = (on, right, top, least, true, false, null, 0);
        Take(icons);
        window.SetVisible(true);
        window.Raise();
        if (SystemParameters.ClientAreaAnimation)
        {
            var come = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            come.Completed += (_, _) => ready = true;
            BeginAnimation(OpacityProperty, come);
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            ready = true;
        }
        watch.Start();
    }

    public void Leave()
    {
        if (!on) return;
        on = false;
        watch.Stop();
        if (HiddenIcons.Window is not 0 and var h && HiddenIcons.Open) HiddenIcons.Aside(h);
        void Gone()
        {
            if (on) return;
            window.SetVisible(false);
            (behind, image, icons) = (null, null, null);
        }
        if (SystemParameters.ClientAreaAnimation)
        {
            var go = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
            go.Completed += (_, _) => Gone();
            BeginAnimation(OpacityProperty, go);
        }
        else Gone();
        HiddenIcons.Changed();
    }

    /// <summary>Other icons, and another place when there are more or fewer of them.</summary>
    private void Take(TrayIcons next)
    {
        icons = next;
        image = BitmapSource.Create(next.W, next.H, 96, 96, PixelFormats.Pbgra32, null, next.Bits, next.W * 4);
        image.Freeze();
        if (Native.GetWindowRect(HiddenIcons.Window, out var r)) (wide, high) = (r.Right - r.Left, r.Bottom - r.Top);
        var scale = screen.Scale;
        // The same room around the icons in Windows 10 and 11.
        int spareX = (int)Math.Round(Room * scale - next.Place(0, 0).X), spareY = (int)Math.Round(Room * scale - next.Place(0, 0).Y);
        int left = Math.Max(least, right - next.W - 2 * spareX);
        (x, y) = (left + spareX - next.X, top + spareY - next.Y);
        var (sx, sy, _, _) = screen.ToPixels(screen.Frame);
        var frame = new Box(screen.Frame.X + (left - sx) / scale - Shade, screen.Frame.Y + (top - sy) / scale - Shade,
            (next.W + 2 * spareX) / scale + 2 * Shade, (next.H + 2 * spareY) / scale + 2 * Shade);
        if (behind is null || frame != window.Frame)
        {
            if (window.IsVisible)
            {
                // It and what is below it would be seen through its own glass.
                HiddenIcons.Aside(HiddenIcons.Window);
                window.SetVisible(false);
                Native.DwmFlush();
            }
            var shot = Shot.Take(screen, frame);
            window.Place(frame);
            behind = shot?.Behind(shot.X, shot.Y, shot.W * 2, shot.H * 2, 3 * scale);
            look = GlassLook.Panel(behind is null ? 1 : behind.Brightest());
            if (Contrast.On) look = look.Firmer(behind?.Peak(behind.X, behind.Y, behind.W / behind.K, behind.H / behind.K, 12 * scale) ?? 1);
            if (on && ready) window.SetVisible(true);
        }
        InvalidateVisual();
    }

    private async void Watch()
    {
        if (HiddenIcons.Window is not (not 0 and var h) || !HiddenIcons.Open) { Leave(); return; }
        if (!ready) { HiddenIcons.Aside(h); return; }
        // Windows can put it back beside the taskbar, and a click brings it in front of the glass.
        const uint previous = 3;
        if (!Native.GetWindowRect(h, out var r)) return;
        if (r.Left != x || r.Top != y) Native.SetWindowPos(h, 0, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        var above = Native.GetWindow(h, previous);
        if (above != window.Handle)
            Native.SetWindowPos(window.Handle, above == 0 ? Native.HWND_TOPMOST : above, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        Point();

        var other = r.Right - r.Left != wide || r.Bottom - r.Top != high;
        // An icon can change at any time. Where the pointer is, Windows draws something behind it.
        if (reading || (!other && (++ticks % 60 != 0 || hover is not null))) return;
        reading = true;
        var scale = screen.Scale;
        var next = await Task.Run(() => HiddenIcons.Read(h, out var w, out var tall) is { } all ? TrayIcons.Read(all, w, tall, scale) : null);
        reading = false;
        if (!on || next is null || icons is null || (!other && next.Bits.SequenceEqual(icons.Bits))) return;
        Take(next);
    }

    private void Point()
    {
        (int, int)? now = null;
        if (icons is { } i && Native.GetCursorPos(out var p))
        {
            var (first, second) = i.Place(0, 0);
            double column = Math.Floor((p.X - x - i.X - first) / i.Cell), row = Math.Floor((p.Y - y - i.Y - second) / i.Cell);
            if (column >= 0 && row >= 0 && column < i.Columns && row < i.Rows && i.Has((int)column, (int)row)) now = ((int)column, (int)row);
        }
        if (now == hover) return;
        hover = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext g)
    {
        if (icons is null || image is null) return;
        var (left, above, _, _) = screen.ToPixels(window.Frame);
        var scale = screen.Scale;
        var body = Rect.Inflate(new Rect(0, 0, window.Frame.W, window.Frame.H), -Shade, -Shade);
        // A contrast theme draws a dark frame around the box of Windows, whose corners would look out from behind rounder ones.
        var round = Contrast.On ? Math.Min(Round, 9) : Round;
        pane.Draw(g, behind, new(left, above), scale, body, round, null, look, new(0, 0, window.Frame.W, window.Frame.H));
        double bx = (x + icons.X - left) / scale, by = (y + icons.Y - above) / scale;
        if (hover is var (column, row))
        {
            var (cx, cy) = icons.Place(column, row);
            g.Pill(new(bx + cx / scale + 2, by + cy / scale + 2, icons.Cell / scale - 4, icons.Cell / scale - 4), 12, Paint.Brush(Paint.White, 0.2));
        }
        g.DrawImage(image, new(bx, by, icons.W / scale, icons.H / scale));
        OnGlass(Write);
    }
}
