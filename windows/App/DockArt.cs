using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>
/// The look of the Dock. Icons of Windows applications have any shape and size, so each one gets the same
/// rounded tile. The bar is made of the blurred wallpaper, because Windows cannot blur what is behind a
/// window with large round corners.
/// </summary>
internal static class DockArt
{
    private const int Pixels = 256;
    /// <summary>The corner of a tile as a part of its width.</summary>
    public const double Corner = 0.25;
    private static readonly Dictionary<(string, bool), ImageSource?> Made = [];

    public static ImageSource? Tile(string icon) => Get(icon, true);

    /// <summary>Folders and the Recycle Bin stand by themselves, as they do on a Mac.</summary>
    public static ImageSource? Alone(string icon) => Get(icon, false);

    public static void Forget(string icon)
    {
        Made.Remove((icon, true));
        Made.Remove((icon, false));
        Shell.Forget(icon);
    }

    private static ImageSource? Get(string icon, bool tile)
    {
        if (Made.TryGetValue((icon, tile), out var known)) return known;
        var image = Shell.Icon(icon, Pixels) as BitmapSource;
        if (image is not null && Framed(image)) image = Shell.Icon(icon, 48) as BitmapSource ?? image;
        return Made[(icon, tile)] = image is null ? null : Make(image, tile);
    }

    /// <summary>
    /// Windows puts an icon that only has small sizes in the middle of a large, empty picture with a frame.
    /// The area between the frame and the middle then has a single light color or none.
    /// </summary>
    public static bool Framed(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = image.PixelWidth, h = image.PixelHeight;
        var bits = new byte[w * h * 4];
        image.CopyPixels(bits, w * 4, 0);
        static bool Middle(double at) => at is > 0.3 and < 0.7;
        static bool Between(double at) => at is > 0.08 and < 0.36 or > 0.64 and < 0.92;
        int low = 255, high = 0, clear = 0, count = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double across = (double)x / w, down = (double)y / h;
                if (!(Middle(across) && Between(down) || Middle(down) && Between(across))) continue;
                var i = (y * w + x) * 4;
                count++;
                if (bits[i + 3] < 24) clear++;
                else for (var c = 0; c < 3; c++) (low, high) = (Math.Min(low, bits[i + c]), Math.Max(high, bits[i + c]));
            }
        return clear == count || clear == 0 && low > 200 && high - low < 34;
    }

    private static BitmapSource Make(BitmapSource image, bool tile)
    {
        var (seen, filled, light) = Measure(image);
        var all = new Rect(0, 0, Pixels, Pixels);
        return Draw(Pixels, Pixels, g =>
        {
            if (tile && filled) // A square picture only needs round corners.
            {
                g.PushClip(new RectangleGeometry(all, Pixels * Corner, Pixels * Corner));
                g.DrawImage(new CroppedBitmap(image, seen), all);
                g.Pop();
                Edge(g);
                return;
            }
            if (tile)
            {
                Plate(g, light > 0.86);
                Edge(g);
            }
            // Old icons are small pictures. They stay a little smaller instead of becoming blurred.
            var room = Math.Min(Pixels * (tile ? 0.7 : 0.98), Math.Max(Pixels * 0.42, Math.Max(seen.Width, seen.Height) * 4));
            var k = room / Math.Max(seen.Width, seen.Height);
            double w = seen.Width * k, h = seen.Height * k;
            g.DrawImage(new CroppedBitmap(image, seen), new((Pixels - w) / 2, tile ? (Pixels - h) / 2 : Pixels * 0.99 - h - (Pixels * 0.98 - h) / 2, w, h));
        });
    }

    private static void Plate(DrawingContext g, bool dark)
    {
        var fill = dark
            ? new LinearGradientBrush(Color.FromRgb(0x5a, 0x63, 0x7a), Color.FromRgb(0x38, 0x3f, 0x54), 90)
            : new LinearGradientBrush(Colors.White, Color.FromRgb(0xe4, 0xe9, 0xf1), 90);
        g.DrawRoundedRectangle(fill, null, new(0, 0, Pixels, Pixels), Pixels * Corner, Pixels * Corner);
    }

    private static void Edge(DrawingContext g)
    {
        const double line = 3;
        g.DrawRoundedRectangle(null, Paint.Line(Paint.White, 0.35, line), new(line / 2, line / 2, Pixels - line, Pixels - line), Pixels * Corner - line / 2, Pixels * Corner - line / 2);
    }

    /// <summary>The Windows button: four panes on a tile like the others.</summary>
    public static ImageSource Start { get; } = Draw(Pixels, Pixels, g =>
    {
        Plate(g, false);
        Edge(g);
        const double side = Pixels * 0.235, gap = Pixels * 0.026;
        var blue = new LinearGradientBrush(Color.FromRgb(0x35, 0xb4, 0xf5), Color.FromRgb(0x05, 0x6f, 0xd6), new Point(0, 0), new Point(Pixels, Pixels)) { MappingMode = BrushMappingMode.Absolute };
        foreach (var x in new[] { Pixels / 2 - gap / 2 - side, Pixels / 2 + gap / 2 })
            foreach (var y in new[] { Pixels / 2 - gap / 2 - side, Pixels / 2 + gap / 2 })
                g.DrawRoundedRectangle(blue, null, new(x, y, side, side), 5, 5);
    });

    /// <summary>The part that is not transparent, whether it is a full square, and how bright it is.</summary>
    private static (Int32Rect Seen, bool Filled, double Light) Measure(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = image.PixelWidth, h = image.PixelHeight;
        var bits = new byte[w * h * 4];
        image.CopyPixels(bits, w * 4, 0);
        int left = w, top = h, right = -1, bottom = -1, solid = 0;
        double light = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                if (bits[i + 3] < 24) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                if (bits[i + 3] < 200) continue;
                solid++;
                light += (0.114 * bits[i] + 0.587 * bits[i + 1] + 0.299 * bits[i + 2]) / 255;
            }
        if (right < 0) return (new(0, 0, w, h), false, 0);
        var seen = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        bool Solid(int x, int y) => bits[(y * w + x) * 4 + 3] > 200;
        // Every side of a square is straight up to its round corners. Two shapes that overlap have gaps there.
        bool Straight(double along)
        {
            int x = left + (int)(seen.Width * along), y = top + (int)(seen.Height * along);
            int dx = (int)(seen.Width * 0.03), dy = (int)(seen.Height * 0.03);
            return Solid(x, top + dy) && Solid(x, bottom - dy) && Solid(left + dx, y) && Solid(right - dx, y);
        }
        var square = Math.Abs(seen.Width - seen.Height) <= Math.Max(seen.Width, seen.Height) * 0.04
            && solid > 0.9 * seen.Width * seen.Height && Straight(0.18) && Straight(0.5) && Straight(0.82);
        return (seen, square, solid == 0 ? 0 : light / solid);
    }

    private static RenderTargetBitmap Draw(int w, int h, Action<DrawingContext> paint)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var g = visual.RenderOpen()) paint(g);
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    // Glass

    private static (string Path, DateTime Written, double Shape) shown;
    /// <summary>The whole wallpaper, small and blurred, or null when it is a plain color.</summary>
    public static ImageSource? Glass { get; private set; }

    /// <summary>The picture Windows shows now, which is a copy when the wallpaper changes by itself.</summary>
    public static string? Wallpaper
    {
        get
        {
            var copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key?.GetValue("WallPaper") is not string { Length: > 0 } original) return null;
            return File.Exists(copy) ? copy : File.Exists(original) ? original : null;
        }
    }

    /// <summary>How Windows fills a monitor with a picture by default: no empty edges, cut on two sides.</summary>
    public static Rect Fill(double w, double h, double wide, double tall)
    {
        var k = Math.Max(wide / w, tall / h);
        return new((wide - w * k) / 2, (tall - h * k) / 2, w * k, h * k);
    }

    /// <summary>Returns true when the wallpaper or the monitor is different from the last time.</summary>
    public static bool Refresh(Box screen)
    {
        var path = Wallpaper ?? "";
        var next = (path, path.Length > 0 ? File.GetLastWriteTimeUtc(path) : default, screen.W / screen.H);
        if (next == shown) return false;
        shown = next;
        Glass = null;
        if (path.Length == 0) return true;
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            picture.DecodePixelWidth = 480;
            picture.UriSource = new(path);
            picture.EndInit();
            const int wide = 320;
            var tall = (int)Math.Round(wide * screen.H / screen.W);
            const int spare = 24; // Keeps the edges of the blurred picture from fading.
            var visual = new DrawingVisual { Effect = new BlurEffect { Radius = 14, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
            using (var g = visual.RenderOpen())
                g.DrawImage(picture, Fill(picture.PixelWidth, picture.PixelHeight, wide + 2 * spare, tall + 2 * spare));
            var image = new RenderTargetBitmap(wide + 2 * spare, tall + 2 * spare, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var middle = new CroppedBitmap(image, new(spare, spare, wide, tall));
            middle.Freeze();
            Glass = middle;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        return true;
    }

    /// <summary>How bright the wallpaper is in an area, from 0 to 1.</summary>
    public static double Light(Rect area, Rect screen)
    {
        static double Of(double r, double g, double b) => (0.299 * r + 0.587 * g + 0.114 * b) / 255;
        if (Glass is not BitmapSource small) return Of(SystemColors.DesktopColor.R, SystemColors.DesktopColor.G, SystemColors.DesktopColor.B);
        var image = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int w = image.PixelWidth, h = image.PixelHeight;
        int Along(double at, double from, double length, int size) => (int)Math.Clamp((at - from) / length * size, 0, size - 1);
        int left = Along(area.Left, screen.X, screen.Width, w), right = Along(area.Right, screen.X, screen.Width, w);
        int top = Along(area.Top, screen.Y, screen.Height, h), bottom = Along(area.Bottom, screen.Y, screen.Height, h);
        int across = right - left + 1, down = bottom - top + 1;
        var bits = new byte[across * down * 4];
        image.CopyPixels(new(left, top, across, down), bits, across * 4, 0);
        double sum = 0;
        for (var i = 0; i < bits.Length; i += 4) sum += Of(bits[i + 2], bits[i + 1], bits[i]);
        return sum / (across * down);
    }

    /// <summary>Whether dark marks are easier to see than white ones everywhere on a bar.</summary>
    public static bool Bright(Rect bar, Rect screen)
    {
        double low = 1, high = 0;
        const int parts = 8;
        for (var i = 0; i < parts; i++)
        {
            var seen = Light(new(bar.X + bar.Width * i / parts, bar.Y, bar.Width / parts, bar.Height), screen) * 0.66 + 0.22; // Through the glass.
            (low, high) = (Math.Min(low, seen), Math.Max(high, seen));
        }
        return Glass is not null && low + high > 1.1;
    }

    /// <summary>The name of what is under the pointer. It stays between 0 and <paramref name="wide"/>.</summary>
    public static void Caption(DrawingContext g, double wide, string name, double x, double y)
    {
        var text = Paint.Text(name, 14, FontWeights.SemiBold, Paint.Brush(Paint.White));
        var w = text.Width + 24;
        x = Math.Max(w / 2 + 2, Math.Min(x, wide - w / 2 - 2));
        g.Pill(new(x - w / 2, y - 1, w, 28), 9, Paint.Brush(0x2a2f42, 0.97), Paint.Line(Paint.White, 0.27, 1));
        g.DrawText(text, new(x - text.Width / 2, y + 13 - text.Height / 2));
    }

    /// <summary>The bar. <paramref name="screen"/> is the monitor in the units that <paramref name="bar"/> has.</summary>
    public static void Bar(DrawingContext g, Rect bar, Rect screen, double radius)
    {
        for (var i = 7; i > 0; i--) // A soft shadow.
        {
            var r = bar;
            r.Inflate(i * 1.3, i * 1.3);
            r.Offset(0, 3);
            g.DrawRoundedRectangle(Paint.Brush(0x050a18, 0.022), null, r, radius + i * 1.3, radius + i * 1.3);
        }
        if (Glass is null)
        {
            g.Card(bar, radius, 0.72);
            return;
        }
        var shape = new RectangleGeometry(bar, radius, radius);
        g.PushClip(shape);
        g.DrawImage(Glass, screen);
        g.Pop();
        g.DrawGeometry(Paint.Brush(0x141a2c, 0.16), null, shape); // White text stays readable.
        g.DrawGeometry(Sheen, null, shape);
        var line = bar;
        line.Inflate(-0.5, -0.5);
        g.DrawRoundedRectangle(null, Rim, line, radius - 0.5, radius - 0.5);
    }

    private static readonly Brush Sheen = Frozen(new LinearGradientBrush(Color.FromArgb(0x52, 255, 255, 255), Color.FromArgb(0x1e, 255, 255, 255), 90));
    private static readonly Pen Rim = Frozen(new Pen(new LinearGradientBrush(Color.FromArgb(0x9c, 255, 255, 255), Color.FromArgb(0x30, 255, 255, 255), 90), 1));

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }
}
