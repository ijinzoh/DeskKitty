using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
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
        try { files = string.Join("|", Directory.GetFiles(Folder, "Transcoded*").Select(f => f + DockArt.Stamp(f))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { files = ""; }
        // Not the name of the wallpaper: it changes first, and reading the copy then would be in the way of Windows.
        return string.Join("|", DockArt.Wallpaper, desktop?.GetValue("WallpaperStyle"), desktop?.GetValue("TileWallpaper"), colors?.GetValue("Background"), files);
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
        if (fit is 4 or 5)
        {
            var at = DockArt.Fill(w, h, wide, tall);
            // Windows 10 cuts a picture across all monitors equally above and below.
            if (fit == 5 && Environment.OSVersion.Version.Build < 22000) at.Y = (tall - at.Height) / 2;
            return at;
        }
        var k = fit == 0 ? 1 : Math.Min(wide / w, tall / h);
        return new((wide - w * k) / 2, (tall - h * k) / 2, w * k, h * k);
    }

    private static (Scenery Made, bool Failed) Make(DisplayInfo display, string? path, int fit, Color color, List<(int X, int Y, int W, int H)> all)
    {
        var (x, y, w, h) = display.ToPixels(display.Frame);
        // The edges of the cards are as sharp as the wallpaper. A very large screen has pixels too small to see.
        var k = (long)w * h > 5_000_000 ? 0.5 : 1;
        int wide = Math.Max(1, (int)(w * k)), tall = Math.Max(1, (int)(h * k));
        var bits = new byte[wide * tall * 4];
        for (var i = 0; i < bits.Length; i += 4) (bits[i], bits[i + 1], bits[i + 2], bits[i + 3]) = (color.B, color.G, color.R, 255);
        var failed = false;
        if (path is not null)
            try { Paste(path, fit, display, all, bits, wide, tall, k); }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or COMException or OverflowException) { failed = true; }
        return (new(bits, bits, wide, tall, x, y, k), failed);
    }

    private static void Paste(string path, int fit, DisplayInfo display, List<(int X, int Y, int W, int H)> all, byte[] bits, int wide, int tall, double k)
    {
        using var file = DockArt.Open(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        double w = frame.PixelWidth, h = frame.PixelHeight;
        file.Position = 0;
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
        picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        picture.DecodePixelWidth = Math.Max(1, (int)Math.Round(at.Width * k));
        picture.DecodePixelHeight = Math.Max(1, (int)Math.Round(at.Height * k));
        picture.StreamSource = file;
        picture.EndInit();
        picture.Freeze();
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        int pw = plain.PixelWidth, ph = plain.PixelHeight, dx = (int)Math.Round(at.X * k), dy = (int)Math.Round(at.Y * k);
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
    /// <summary>The shadow of what is written on the glass.</summary>
    public static readonly Effect Lift = Shadow();

    private static Effect Shadow()
    {
        var shadow = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 0.5, Direction = 270, Opacity = 0.55, Color = Colors.Black };
        shadow.Freeze();
        return shadow;
    }

    private readonly FrameworkElement view;
    private object? made;
    private BitmapSource? image;
    private Rect last;
    private double opacity = 0.62;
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

    private object Key((DisplayInfo Screen, Point Origin) place, Rect card) => (Walls.Version, place.Screen, place.Origin, card, opacity, Behind, Firm);

    /// <summary>The side Dock has only icons, and no text that must be read.</summary>
    private bool Firm => Contrast.On && Behind is null;

    /// <param name="opacity">How much of the wallpaper is covered, as the user can choose for the clock.</param>
    public void Draw(DrawingContext g, Rect card, double round = Round, double opacity = 0.62)
    {
        if (card.Width <= 0 || card.Height <= 0) return;
        round = Math.Min(round, Math.Min(card.Width, card.Height) / 2);
        (last, this.opacity) = (card, opacity);
#if DESKKITTY_TESTS
        if (Stage is { } stage)
        {
            g.DrawImage(Make(stage.Behind, stage.Scale, stage.Origin, card, round, opacity, Firm), card);
            return;
        }
#endif
        var plain = Firm ? Math.Max(opacity, 0.8) : opacity;
        // An example in a list of widgets has no wallpaper behind it. A large terminal covers other windows.
        if (opacity > 0.9 || Place() is not { } place)
        {
            (made, image) = (null, null);
            g.Card(card, round, plain);
            return;
        }
        var key = Key(place, card);
        if (!key.Equals(made) && (Behind ?? Walls.Behind(place.Screen)) is { } behind)
        {
#if DESKKITTY_TESTS
            var from = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            image = Make(behind, place.Screen.Scale, place.Origin, card, round, opacity, Firm);
            made = key;
#if DESKKITTY_TESTS
            Times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds);
#endif
        }
        if (image is null) g.Card(card, round, plain);
        else g.DrawImage(image, card);
    }

    /// <summary>The same glass as that of the Mac widgets, and as dark as there.</summary>
    /// <param name="firm">Dark enough for white text at its brightest place too.</param>
    public static BitmapSource Make(Scenery behind, double scale, Point origin, Rect card, double round, double opacity, bool firm = false)
    {
        double x = Math.Round(origin.X + card.X * scale), y = Math.Round(origin.Y + card.Y * scale);
        int w = Math.Max(1, (int)Math.Round(card.Width * scale)), h = Math.Max(1, (int)Math.Round(card.Height * scale));
        var black = GlassLook.Cover(Light(behind, x, y, w, h), opacity / 0.62);
        if (firm) black = Math.Max(black, GlassLook.FirmCover(behind.Peak(x, y, w, h, 12 * scale)));
        var look = GlassLook.Card with { White = black };
        var bits = Core.Liquid.Draw(behind, w, h, x, y, scale, new(0, 0, w / scale, h / scale), round, null, 0, look);
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, w * 4);
        image.Freeze();
        return image;
    }

    /// <summary>The brighter part of an area, because the text can be anywhere on it.</summary>
    private static double Light(Scenery s, double x, double y, double w, double h)
    {
        int left = Math.Clamp((int)((x - s.X) * s.K), 0, s.W - 1), right = Math.Clamp((int)((x + w - s.X) * s.K), left + 1, s.W);
        int top = Math.Clamp((int)((y - s.Y) * s.K), 0, s.H - 1), bottom = Math.Clamp((int)((y + h - s.Y) * s.K), top + 1, s.H);
        var counts = new int[256];
        for (var row = top; row < bottom; row++)
            for (var i = (row * s.W + left) * 4; i < (row * s.W + right) * 4; i += 4)
                counts[(114 * s.Clear[i] + 587 * s.Clear[i + 1] + 299 * s.Clear[i + 2]) / 1000]++;
        int rest = (right - left) * (bottom - top) / 5, value = 255;
        while (value > 0 && (rest -= counts[value]) > 0) value--;
        return value / 255.0;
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
