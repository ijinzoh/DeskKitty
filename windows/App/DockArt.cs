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
        if (tile && image is not null && Plated(image) is { } drawing) image = Logo(icon) ?? Closer(image, drawing);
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

    /// <summary>
    /// Windows puts the logo of a Store app on a square in the color of Windows, often as a very small picture.
    /// Returns the part with the picture when the rest is a single color.
    /// </summary>
    public static Int32Rect? Plated(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = image.PixelWidth, h = image.PixelHeight;
        if (w < 32 || w != h) return null;
        var bits = new byte[w * h * 4];
        image.CopyPixels(bits, w * 4, 0);
        var first = (h / 2 * w + w / 50) * 4; // Not at the very edge, which can be softer.
        bool Plain(int x, int y)
        {
            var i = (y * w + x) * 4;
            return bits[i + 3] > 250 && Math.Abs(bits[i] - bits[first]) + Math.Abs(bits[i + 1] - bits[first + 1]) + Math.Abs(bits[i + 2] - bits[first + 2]) < 18;
        }
        int left = w, top = h, right = -1, bottom = -1, edge = w / 50;
        for (var y = edge; y < h - edge; y++)
            for (var x = edge; x < w - edge; x++)
                if (!Plain(x, y)) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        var free = w / 12;
        return right < 0 || left < free || top < free || right >= w - free || bottom >= h - free ? null : new(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>The logo without the square, as the taskbar shows it.</summary>
    private static BitmapSource? Logo(string icon)
    {
        if (Apps.Logo(icon) is not { } path) return null;
        try
        {
            var image = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            return image.PixelWidth >= 40 ? image : null;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>The same square with a larger picture.</summary>
    private static BitmapSource Closer(BitmapSource image, Int32Rect drawing)
    {
        var side = (int)Math.Ceiling(Math.Max(drawing.Width, drawing.Height) / 0.62);
        if (side >= image.PixelWidth * 0.95) return image;
        int Start(int from, int length) => Math.Clamp(from + length / 2 - side / 2, 0, image.PixelWidth - side);
        return new CroppedBitmap(image, new(Start(drawing.X, drawing.Width), Start(drawing.Y, drawing.Height), side, side));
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

    /// <summary>
    /// The Windows button: only the four panes. Without a tile it does not look like one more application.
    /// </summary>
    public static void Start(DrawingContext g, Point middle, double pixels, int ink, double alpha)
    {
        var all = Panes(middle, pixels);
        var side = Side(pixels) / pixels;
        foreach (var x in new[] { all.X, all.Right - side })
            foreach (var y in new[] { all.Y, all.Bottom - side })
                g.Pill(new(x, y, side, side), 1.6, Paint.Brush(ink, alpha));
    }

    private static double Side(double pixels) => Math.Max(4, Math.Round(12.2 * pixels));

    /// <summary>
    /// The place of the four panes around a point. They are whole pixels, because at a small size
    /// a part of a pixel would already make one side look larger than the other.
    /// </summary>
    /// <param name="pixels">Pixels for each unit.</param>
    public static Rect Panes(Point middle, double pixels)
    {
        var all = 2 * Side(pixels) + Math.Max(1, Math.Round(1.6 * pixels));
        return new(Math.Round(middle.X * pixels - all / 2) / pixels, Math.Round(middle.Y * pixels - all / 2) / pixels, all / pixels, all / pixels);
    }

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

    private static (string Path, (DateTime, long) Stamp, DisplayInfo? Screen) shown;
    private static int tries;
    private static bool again;
    /// <summary>The wallpaper behind the Dock.</summary>
    public static Scenery? Behind { get; private set; }
    /// <summary>The wallpaper behind the top bar.</summary>
    public static Scenery? Above { get; private set; }
    /// <summary>The whole wallpaper, small and blurred, or null when it is a plain color.</summary>
    public static ImageSource? Glass { get; private set; }

    /// <summary>The picture Windows shows now, which is a copy when the wallpaper changes by itself. Null for a plain color.</summary>
    public static string? Wallpaper
    {
        get
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes");
            var copy = Path.Combine(folder, "TranscodedWallpaper");
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key?.GetValue("WallPaper") is not string { Length: > 0 } original) return null;
            var now = Stamp(copy);
            if (now == default) return File.Exists(original) ? original : null;
            if (now != copied) (since, failed) = (null, false);
            else if (original != named)
            {
                failed = false;
                if (named is not null) since = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - since > TimeSpan.FromSeconds(3))
            {
                since = null;
                // Not when it is the same picture with another name, or when every monitor has its own.
                failed = Stamp(original) != now && Directory.GetFiles(folder, "Transcoded_*").Length == 0;
            }
            (named, copied) = (original, now);
            return failed ? null : copy;
        }
    }
    /// <summary>The wallpaper in the settings of Windows and its copy, both from the last look, and since when a new one has no copy.</summary>
    private static string? named;
    private static (DateTime, long) copied;
    private static DateTime? since;
    /// <summary>
    /// Windows could not write the copy because another application was reading the last one. Then it shows
    /// only the color of the desktop, until another wallpaper is chosen.
    /// </summary>
    private static bool failed;

    /// <summary>Tells two pictures apart. Windows can keep the time of the original, which several pictures can have in common.</summary>
    public static (DateTime Written, long Length) Stamp(string path) => new FileInfo(path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : default;

    /// <summary>
    /// The file in memory, so that it is open as short as possible. While it is open, Windows can not put another
    /// wallpaper in its place and makes the desktop black instead.
    /// </summary>
    public static MemoryStream Open(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var all = new MemoryStream((int)file.Length);
        file.CopyTo(all);
        all.Position = 0;
        return all;
    }

    /// <summary>
    /// How Windows fills a monitor with a picture by default: no empty edges, cut on two sides. Of a tall picture
    /// it cuts a third above and the rest below, because the upper part is usually the more important one.
    /// </summary>
    public static Rect Fill(double w, double h, double wide, double tall)
    {
        var k = Math.Max(wide / w, tall / h);
        return new((wide - w * k) / 2, (tall - h * k) / 3, w * k, h * k);
    }

    /// <summary>Returns true when the wallpaper or the monitor is different from the last time.</summary>
    public static bool Refresh(DisplayInfo display)
    {
        var screen = display.Frame;
        var path = Wallpaper ?? "";
        var next = (path, path.Length > 0 ? Stamp(path) : default, (DisplayInfo?)display);
        if (next == shown && !again) return false;
        again = false;
        if (next.Item1 != shown.Path || next.Item2 != shown.Stamp) tries = 0;
        shown = next;
        Glass = null;
        (Behind, Above) = (Part(display, null, false), Part(display, null, true));
        if (path.Length == 0) return true;
        try
        {
            using var file = Open(path);
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            picture.DecodePixelWidth = (int)Math.Max(480, screen.W * display.Scale / 2);
            picture.StreamSource = file;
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
            (Behind, Above) = (Part(display, picture, false), Part(display, picture, true));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            again = ++tries < 5; // Windows may still be writing it.
        }
        return true;
    }

    /// <summary>The highest or lowest part of the wallpaper in half of its size, or the color of the desktop.</summary>
    private static Scenery Part(DisplayInfo display, BitmapSource? picture, bool above)
    {
        var (x, y, w, h) = display.ToPixels(display.Frame);
        int wide = Math.Max(1, w / 2), tall = Math.Max(1, Math.Min(h, (int)((above ? 56 : 240) * display.Scale)) / 2);
        var all = Fill(picture?.PixelWidth ?? 1, picture?.PixelHeight ?? 1, w / 2.0, h / 2.0);
        if (!above) all.Offset(0, tall - h / 2.0);
        var image = Draw(wide, tall, g =>
        {
            g.DrawRectangle(SystemColors.DesktopBrush, null, new(0, 0, wide, tall));
            if (picture is not null) g.DrawImage(picture, all);
        });
        var bits = new byte[wide * tall * 4];
        image.CopyPixels(bits, wide * 4, 0);
        return Scenery.From(bits, wide, tall, x, above ? y : y + h - tall * 2, 0.5, (above ? 4 : 13) * display.Scale);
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
            var seen = GlassLook.Bar.Seen(Light(new(bar.X + bar.Width * i / parts, bar.Y, bar.Width / parts, bar.Height), screen));
            (low, high) = (Math.Min(low, seen), Math.Max(high, seen));
        }
        return low + high > 1.1;
    }

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }
}
