using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>
/// The wallpaper of every monitor, for the glass of the widgets. It is read on another thread and only stays in
/// memory until the widgets that need it are drawn, because a widget at rest keeps nothing but its own picture.
/// </summary>
internal static class Walls
{
    private static readonly Dictionary<DisplayInfo, Scenery> Ready = [];
    private static readonly HashSet<DisplayInfo> Reading = [];
    private static readonly List<WeakReference<Ground>> Grounds = [];
    private static readonly DispatcherTimer Settle = Once(120, Redraw), Forget = Once(4000, Empty);
    private static string? stamp;
    private static int tries;
    /// <summary>Another number for every wallpaper.</summary>
    public static int Version { get; private set; }
#if DESKKITTY_TESTS
    public static bool Busy => Reading.Count > 0 || Settle.IsEnabled;
    public static int Kept => Ready.Count;
    public static void Again() => Changed();
#endif

    private static DispatcherTimer Once(double milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        return timer;
    }

    /// <summary>A few megabytes would otherwise stay until the program needs memory, which a widget at rest never does.</summary>
    private static void Empty()
    {
        Ready.Clear();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
    }

    public static void Add(Ground ground) => Grounds.Add(new(ground));

    /// <summary>A widget moves in many small steps. Its glass follows when it stands still.</summary>
    public static void Moved()
    {
        Settle.Stop();
        Settle.Start();
    }

    private static void Redraw()
    {
        Grounds.RemoveAll(g => !g.TryGetTarget(out _));
        foreach (var weak in Grounds) if (weak.TryGetTarget(out var ground)) ground.Check();
    }

    /// <summary>Looks for another wallpaper. Reads only the registry and the times of a few files.</summary>
    public static void Look()
    {
        var next = Stamp();
        if (next == stamp) return;
        var first = stamp is null;
        stamp = next;
        tries = 0;
        if (!first) Changed();
    }

    private static void Changed()
    {
        Version++;
        Ready.Clear();
        Redraw();
    }

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes");

    private static string Stamp()
    {
        using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        using var colors = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
        string files;
        try { files = string.Join("|", Directory.GetFiles(Folder, "Transcoded*").Select(f => f + File.GetLastWriteTimeUtc(f).Ticks)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { files = ""; }
        return string.Join("|", desktop?.GetValue("WallPaper"), desktop?.GetValue("WallpaperStyle"), desktop?.GetValue("TileWallpaper"), colors?.GetValue("Background"), files);
    }

    /// <summary>What is behind the widgets of a monitor, or null until it is read.</summary>
    public static Scenery? Behind(DisplayInfo display)
    {
        stamp ??= Stamp();
        if (Ready.TryGetValue(display, out var known))
        {
            Forget.Stop();
            Forget.Start();
            return known;
        }
        if (Reading.Add(display)) Read(display);
        return null;
    }

    private static async void Read(DisplayInfo display)
    {
        var version = Version;
        var color = SystemColors.DesktopColor;
        var all = Displays.All.Select(d => d.ToPixels(d.Frame)).ToList();
        var (path, fit) = Source(display);
        var (made, failed) = await Task.Run(() => Make(display, path, fit, color, all));
        Reading.Remove(display);
        if (version == Version)
        {
            Ready[display] = made;
            Forget.Stop();
            Forget.Start();
        }
        Redraw();
        // Windows may still be writing it.
        if (failed && version == Version && ++tries < 5)
        {
            await Task.Delay(1000);
            if (version == Version) Changed();
        }
    }

    /// <summary>The picture of a monitor and how it is placed, with the numbers of Windows.</summary>
    private static (string? Path, int Fit) Source(DisplayInfo display)
    {
        var copy = DockArt.Wallpaper;
        IDesktopWallpaper? windows = null;
        try
        {
            windows = (IDesktopWallpaper)new DesktopWallpaper();
            var fit = windows.GetPosition();
            var own = new List<(string Id, string Path, bool Here)>();
            var (x, y, _, _) = display.ToPixels(display.Frame);
            for (uint i = 0; i < windows.GetMonitorDevicePathCount(); i++)
            {
                var id = windows.GetMonitorDevicePathAt(i);
                // A monitor that is not connected now has an empty rectangle.
                if (windows.GetMonitorRECT(id, out var r) != 0 || r.Right <= r.Left) continue;
                if (windows.GetWallpaper(id, out var file) == 0) own.Add((id, file ?? "", r.Left == x && r.Top == y));
            }
            // With one picture for all, Windows keeps a copy that is there even when the original is gone.
            var here = own.Find(o => o.Here).Path;
            if (own.Select(o => o.Path).Distinct().Count() > 1 && here is not null) return (File.Exists(here) ? here : null, fit);
            return (here == "" ? null : copy, fit);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException or UnauthorizedAccessException or FileNotFoundException) { return (copy, 4); }
        finally { if (windows is not null) Marshal.ReleaseComObject(windows); }
    }

    /// <summary>Where Windows puts a picture on a monitor, in pixels from its corner.</summary>
    public static Rect Place(int fit, double w, double h, double wide, double tall)
    {
        if (fit == 2) return new(0, 0, wide, tall);
        if (fit == 1) return new(0, 0, w, h);
        var k = fit switch { 0 => 1, 3 => Math.Min(wide / w, tall / h), _ => Math.Max(wide / w, tall / h) };
        return new((wide - w * k) / 2, (tall - h * k) / 2, w * k, h * k);
    }

    private static (Scenery Made, bool Failed) Make(DisplayInfo display, string? path, int fit, Color color, List<(int X, int Y, int W, int H)> all)
    {
        var (x, y, w, h) = display.ToPixels(display.Frame);
        int wide = Math.Max(1, w / 2), tall = Math.Max(1, h / 2);
        var bits = new byte[wide * tall * 4];
        for (var i = 0; i < bits.Length; i += 4) (bits[i], bits[i + 1], bits[i + 2], bits[i + 3]) = (color.B, color.G, color.R, 255);
        var failed = false;
        if (path is not null)
            try { Paste(path, fit, display, all, bits, wide, tall); }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or COMException or OverflowException) { failed = true; }
        return (Scenery.From(bits, wide, tall, x, y, 0.5, Ground.Blur * display.Scale), failed);
    }

    private static void Paste(string path, int fit, DisplayInfo display, List<(int X, int Y, int W, int H)> all, byte[] bits, int wide, int tall)
    {
        double w, h;
        using (var file = File.OpenRead(path))
        {
            var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            (w, h) = (frame.PixelWidth, frame.PixelHeight);
        }
        var (x, y, sw, sh) = display.ToPixels(display.Frame);
        Rect at;
        if (fit == 5) // One picture across all monitors.
        {
            int left = all.Min(a => a.X), top = all.Min(a => a.Y);
            at = Place(4, w, h, all.Max(a => a.X + a.W) - left, all.Max(a => a.Y + a.H) - top);
            at.Offset(left - x, top - y);
        }
        else at = Place(fit, w, h, sw, sh);
        // Decoded in the size it is needed in, which is much faster than in full.
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
        picture.DecodePixelWidth = Math.Max(1, (int)Math.Round(at.Width / 2));
        picture.DecodePixelHeight = Math.Max(1, (int)Math.Round(at.Height / 2));
        picture.UriSource = new(path);
        picture.EndInit();
        picture.Freeze();
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        int pw = plain.PixelWidth, ph = plain.PixelHeight, dx = (int)Math.Round(at.X / 2), dy = (int)Math.Round(at.Y / 2);
        var tiles = fit == 1;
        for (var ty = dy; ty < (tiles ? tall : dy + 1); ty += ph)
            for (var tx = dx; tx < (tiles ? wide : dx + 1); tx += pw)
            {
                int left = Math.Max(0, tx), top = Math.Max(0, ty), right = Math.Min(wide, tx + pw), bottom = Math.Min(tall, ty + ph);
                if (right > left && bottom > top)
                    plain.CopyPixels(new(left - tx, top - ty, right - left, bottom - top), bits, wide * 4, (top * wide + left) * 4);
            }
        for (var i = 3; i < bits.Length; i += 4) bits[i] = 255;
    }

    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaper { }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] out string? wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT area);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
    }
}

/// <summary>
/// The Liquid Glass of one card. It is drawn once from the wallpaper and again only when the card has another
/// place or size, or when the wallpaper is another one.
/// </summary>
internal sealed class Ground
{
    /// <summary>The corners of every card.</summary>
    public const double Round = 20;
    public const double Blur = 9;

    private static readonly DependencyProperty Glow = DependencyProperty.RegisterAttached(
        nameof(Glow), typeof(double), typeof(Ground), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly FrameworkElement view;
    private object? made;
    private BitmapSource? image;
    private Rect last;
    private double opacity = 0.62;
    private Point pointer;
#if DESKKITTY_TESTS
    /// <summary>How long every picture took, in milliseconds.</summary>
    public static List<double> Times { get; } = [];
    public bool Liquid => image is not null;
    public BitmapSource? Picture => image;
    /// <summary>What is behind a card in a picture for the documentation, and where the card is on it.</summary>
    public static (Scenery Behind, Point Origin, double Scale)? Stage { get; set; }
#endif

    /// <summary>For a card above other windows: a picture of what is behind it.</summary>
    public Scenery? Behind { get; set; }

    public Ground(FrameworkElement view)
    {
        this.view = view;
        Walls.Add(this);
        view.MouseEnter += (_, e) => Light(1, e);
        view.PreviewMouseMove += (_, e) => { pointer = e.GetPosition(view); if (Shines) view.InvalidateVisual(); };
        view.MouseLeave += (_, e) => Light(0, e);
    }

    private bool Shines => image is not null && (double)view.GetValue(Glow) > 0;

    private void Light(double to, MouseEventArgs e)
    {
        if (image is null || !SystemParameters.ClientAreaAnimation) return;
        if (to > 0) pointer = e.GetPosition(view);
        view.BeginAnimation(Glow, new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 160 : 240)));
    }

    /// <summary>Draws the card again when it is not where its glass was made for.</summary>
    public void Check()
    {
        if (made is null || last.Width <= 0 || Place() is not { } place || !Key(place, last).Equals(made)) view.InvalidateVisual();
    }

    private (DisplayInfo Screen, Point Origin)? Place()
    {
        if (Window.GetWindow(view) is not WidgetWindow { IsVisible: true } window) return null;
        var screen = Displays.For(window.Frame);
        var (x, y, _, _) = screen.ToPixels(window.Frame);
        // Not with TranslatePoint, which would also count that the card gives way under a click.
        var inside = new Vector();
        for (DependencyObject? v = view; v is Visual at && at != window; v = VisualTreeHelper.GetParent(v)) inside += VisualTreeHelper.GetOffset(at);
        return (screen, new(x + inside.X * screen.Scale, y + inside.Y * screen.Scale));
    }

    private object Key((DisplayInfo Screen, Point Origin) place, Rect card) => (Walls.Version, place.Screen, place.Origin, card, opacity, Behind);

    /// <param name="opacity">How much of the wallpaper is covered, as the user can choose for the clock.</param>
    public void Draw(DrawingContext g, Rect card, double round = Round, double opacity = 0.62)
    {
        if (card.Width <= 0 || card.Height <= 0) return;
        round = Math.Min(round, Math.Min(card.Width, card.Height) / 2);
        (last, this.opacity) = (card, opacity);
#if DESKKITTY_TESTS
        if (Stage is { } stage)
        {
            g.DrawImage(Make(stage.Behind, stage.Scale, stage.Origin, card, round, opacity), card);
            return;
        }
#endif
        // An example in a list of widgets has no wallpaper behind it. A large terminal covers other windows.
        if (opacity > 0.9 || Place() is not { } place)
        {
            (made, image) = (null, null);
            g.Card(card, round, opacity);
            return;
        }
        var key = Key(place, card);
        if (!key.Equals(made) && (Behind ?? Walls.Behind(place.Screen)) is { } behind)
        {
#if DESKKITTY_TESTS
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            image = Make(behind, place.Screen.Scale, place.Origin, card, round, opacity);
            made = key;
#if DESKKITTY_TESTS
            Times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
#endif
        }
        if (image is null) g.Card(card, round, opacity);
        else
        {
            g.DrawImage(image, card);
            if (Shines) Shine(g, card, round);
        }
    }

    /// <summary>Measured on the glass of the Mac widgets: a white rim, a bent edge, and a middle through which most of the wallpaper is seen as it is.</summary>
    public static BitmapSource Make(Scenery behind, double scale, Point origin, Rect card, double round, double opacity)
    {
        double x = Math.Round(origin.X + card.X * scale), y = Math.Round(origin.Y + card.Y * scale);
        int w = Math.Max(1, (int)Math.Round(card.Width * scale)), h = Math.Max(1, (int)Math.Round(card.Height * scale));
        var light = Brightest(behind, x, y, w, h);
        const double dark = 26 / 255.0, most = 0.56; // White text needs glass that is no brighter than this.
        var tint = Math.Max(0.15 + 0.4 * opacity, light > most ? (light - most) / (light - dark) : 0);
        var look = GlassLook.Night with { White = Math.Min(tint, 0.92), Edge = 18, Bend = 30, Color = 1.1, Shadow = 0, Rim = 0.9, Through = 0.75, Even = 0.5 };
        var bits = Core.Liquid.Draw(behind, w, h, x, y, scale, new(0, 0, w / scale, h / scale), round, null, 0, look);
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, w * 4);
        image.Freeze();
        return image;
    }

    /// <summary>The brightest part of an area, except for very small ones.</summary>
    private static double Brightest(Scenery s, double x, double y, double w, double h)
    {
        int left = Math.Clamp((int)((x - s.X) * s.K), 0, s.W - 1), right = Math.Clamp((int)((x + w - s.X) * s.K), left + 1, s.W);
        int top = Math.Clamp((int)((y - s.Y) * s.K), 0, s.H - 1), bottom = Math.Clamp((int)((y + h - s.Y) * s.K), top + 1, s.H);
        var counts = new int[256];
        for (var row = top; row < bottom; row++)
            for (var i = (row * s.W + left) * 4; i < (row * s.W + right) * 4; i += 4)
                counts[(114 * s.Soft[i] + 587 * s.Soft[i + 1] + 299 * s.Soft[i + 2]) / 1000]++;
        int rest = (right - left) * (bottom - top) / 20, value = 255;
        while (value > 0 && (rest -= counts[value]) > 0) value--;
        return value / 255.0;
    }

    /// <summary>Soft light around the pointer, brighter on the edge that is close to it.</summary>
    private void Shine(DrawingContext g, Rect card, double round)
    {
        var strength = (double)view.GetValue(Glow);
        RadialGradientBrush Around(double reach, double alpha) => new(
            Color.FromArgb((byte)(255 * alpha * strength), 255, 255, 255), Color.FromArgb(0, 255, 255, 255))
        {
            MappingMode = BrushMappingMode.Absolute, Center = pointer, GradientOrigin = pointer, RadiusX = reach, RadiusY = reach,
        };
        g.DrawRoundedRectangle(Around(150, 0.13), null, card, round, round);
        g.DrawRoundedRectangle(null, new Pen(Around(110, 0.8), 1.2), Rect.Inflate(card, -0.6, -0.6), round - 0.6, round - 0.6);
    }

    /// <summary>The card gives way under a click and springs back.</summary>
    public static void Press(FrameworkElement view, bool down)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        if (view.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            if (!down) return;
            view.RenderTransformOrigin = new(0.5, 0.5);
            view.RenderTransform = scale = new ScaleTransform(1, 1);
        }
        var turn = new DoubleAnimation(down ? 0.965 : 1, TimeSpan.FromMilliseconds(down ? 90 : 420))
        {
            EasingFunction = down ? new QuadraticEase() : new ElasticEase { Oscillations = 1, Springiness = 5 },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, turn);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, turn);
    }
}
