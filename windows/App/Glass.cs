using System;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>A picture of a part of the screen in half of its size. It stays in memory only while glass is drawn with it.</summary>
/// <param name="X">The place on the screen, in pixels.</param>
internal sealed record Shot(byte[] Bits, int W, int H, int X, int Y)
{
    /// <summary>Returns null when Windows does not allow it, for example while the screen is locked.</summary>
    public static Shot? Take(DisplayInfo screen, Box area)
    {
        var (sx, sy, sw, sh) = screen.ToPixels(screen.Frame);
        var (ax, ay, aw, ah) = screen.ToPixels(area);
        // Always on the same grid of 2 pixels, so that one picture can be put into another.
        int left = sx + Math.Max(0, ax - sx) / 2 * 2, top = sy + Math.Max(0, ay - sy) / 2 * 2;
        int w = (Math.Min(sx + sw, ax + aw) - left) / 2, h = (Math.Min(sy + sh, ay + ah) - top) / 2;
        if (w < 4 || h < 4) return null;
        try
        {
            using var picture = new System.Drawing.Bitmap(w * 2, h * 2, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(left, top, 0, 0, picture.Size);
            var data = picture.LockBits(new(0, 0, w * 2, h * 2), ImageLockMode.ReadOnly, picture.PixelFormat);
            var full = new byte[data.Stride * h * 2];
            Marshal.Copy(data.Scan0, full, 0, full.Length);
            var stride = data.Stride;
            picture.UnlockBits(data);
            var bits = new byte[w * h * 4];
            Parallel.For(0, h, y =>
            {
                for (var x = 0; x < w; x++)
                {
                    int from = 2 * y * stride + 8 * x, to = (y * w + x) * 4;
                    for (var c = 0; c < 3; c++)
                        bits[to + c] = (byte)((full[from + c] + full[from + 4 + c] + full[from + stride + c] + full[from + stride + 4 + c]) / 4);
                    bits[to + 3] = 255;
                }
            });
            return new(bits, w, h, left, top);
        }
        catch (Exception e) when (e is ExternalException or ArgumentException) { return null; } // Win32Exception is an ExternalException.
    }

    /// <summary>Another picture covers a part of this one.</summary>
    public void Put(Shot other)
    {
        int dx = (other.X - X) / 2, dy = (other.Y - Y) / 2;
        int from = Math.Max(0, -dx), to = Math.Min(other.W, W - dx);
        if (to <= from) return;
        for (var y = Math.Max(0, -dy); y < Math.Min(other.H, H - dy); y++)
            Array.Copy(other.Bits, (y * other.W + from) * 4, Bits, ((y + dy) * W + from + dx) * 4, (to - from) * 4);
    }

    /// <summary>What is behind an area in pixels of the screen.</summary>
    public Scenery Behind(double x, double y, double w, double h, double blur)
    {
        var spare = 2 * blur + 8;
        int left = Math.Clamp((int)((x - spare - X) / 2), 0, W - 1), top = Math.Clamp((int)((y - spare - Y) / 2), 0, H - 1);
        int wide = Math.Clamp((int)((x + w + spare - X) / 2) - left, 1, W - left), tall = Math.Clamp((int)((y + h + spare - Y) / 2) - top, 1, H - top);
        var part = new byte[wide * tall * 4];
        for (var row = 0; row < tall; row++) Array.Copy(Bits, ((top + row) * W + left) * 4, part, row * wide * 4, wide * 4);
        return Scenery.From(part, wide, tall, X + left * 2, Y + top * 2, 0.5, blur);
    }
}

/// <summary>One picture of glass. It is made again only when something about it is different.</summary>
internal sealed class Pane
{
#if DESKKITTY_TESTS
    /// <summary>How long every picture took, in milliseconds.</summary>
    public static System.Collections.Generic.List<double> Times { get; } = [];
#endif
    private object? made;
    private BitmapSource? image;

    /// <param name="origin">The place of 0, 0 on the screen, in pixels.</param>
    /// <param name="scale">Pixels for each unit.</param>
    /// <param name="area">The part of the glass that is drawn. The body can be larger.</param>
    public void Draw(DrawingContext g, Scenery? behind, Point origin, double scale, Rect body, double round, double? tip, GlassLook look, Rect area)
    {
        double left = Math.Floor(area.X * scale + 0.001), top = Math.Floor(area.Y * scale + 0.001);
        int w = (int)Math.Ceiling(area.Right * scale - 0.001 - left), h = (int)Math.Ceiling(area.Bottom * scale - 0.001 - top);
        if (w <= 0 || h <= 0) return;
        var key = (behind, origin, scale, body, round, (tip, look, area));
        if (!key.Equals(made))
        {
            made = key;
#if DESKKITTY_TESTS
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            double x = left / scale, y = top / scale;
            var bits = Liquid.Draw(behind, w, h, origin.X + left, origin.Y + top, scale, new(body.X - x, body.Y - y, body.Width, body.Height), round, tip - x, Bubble.Tail, look);
            image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, w * 4);
            image.Freeze();
#if DESKKITTY_TESTS
            Times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
#endif
        }
        g.DrawImage(image, new(left / scale, top / scale, w / scale, h / scale));
    }
}

/// <summary>
/// A bar of glass whose width changes in every frame. Only its ends are computed again,
/// because the glass between them depends on the wallpaper alone.
/// </summary>
internal sealed class GlassBar
{
    private readonly Pane left = new(), middle = new(), right = new();

    /// <param name="wide">The room in which the bar moves, from 0.</param>
    public void Draw(DrawingContext g, Point origin, double scale, Rect bar, double round, double wide)
    {
        double top = bar.Y - Bubble.Shade, tall = bar.Height + 2 * Bubble.Shade, end = round + 12;
        // The parts meet between two pixels.
        double from = Math.Ceiling((bar.X + end) * scale) / scale, to = Math.Floor((bar.Right - end) * scale) / scale;
        void Part(Pane pane, Rect body, double x, double right) =>
            pane.Draw(g, DockArt.Behind, origin, scale, body, round, null, GlassLook.Bar, new(x, top, right - x, tall));
        Part(left, bar, bar.X - Bubble.Shade, from);
        Part(right, bar, to, bar.Right + Bubble.Shade);
        g.PushClip(new RectangleGeometry(new(from, top, Math.Max(0, to - from), tall)));
        Part(middle, new(-100, bar.Y, wide + 200, bar.Height), 0, wide);
        g.Pop();
    }
}
