using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty.Checks;

/// <summary>
/// Runs in a separate test build with temporary settings and sample data. It needs a signed-in
/// Windows desktop and never contacts GitHub.
/// </summary>
internal static class Suite
{
    public static Action<Sheet>? OnSheet;
    public static Action<GroupSheet>? OnGroup;
    public static Action<DaySheet>? OnDay;
    public static ContextMenu? Menu;
    private static string output = "";
    private static int failures;

    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string text = "", [CallerLineNumber] int line = 0)
    {
        if (ok) return;
        failures++;
        Say($"FAIL line {line}: {text}");
    }

    private static readonly List<string> Lines = [];
    private static void Say(string text)
    {
        Lines.Add(text);
        File.WriteAllLines(Path.Combine(output, "checks.txt"), Lines);
    }

    private static void Wait(double seconds, Func<bool>? until = null)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end && until?.Invoke() != true)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(25), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            timer.Stop();
        }
    }

    public static int Run(string[] args)
    {
        output = Path.GetFullPath(args.Length > 0 ? args[0] : "checks");
        Directory.CreateDirectory(output);
        var data = Path.Combine(Path.GetTempPath(), "DeskKitty-" + Guid.NewGuid().ToString("N"));
        Store.UseFolder(data);
        var app = Program.CreateApp();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Check(false, e.Exception.ToString());
            e.Handled = true;
        };
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(() =>
        {
            Kitty? kitty = null;
            // The Dock takes as long as everything else, so GitHub runs the parts at the same time.
            var part = args.Length > 1 ? args[1] : "";
            void Dock(string name, Action action) { if (part is "" or "dock") Step(name, action); }
            void Bar(string name, Action action) { if (part is "" or "bar") Step(name, action); }
            void Screens(string name, Action action) { if (part is "" or "screens") Step(name, action); }
            void Scales(string name, Action action) { if (part is "" or "scales") Step(name, action); }
            void Preview(string name, Action action) { if (part is "" or "preview") Step(name, action); }
            void Widgets(string name, Action action) { if (part is "" or "widgets") Step(name, action); }
            void Step(string name, Action action)
            {
                var before = failures;
                try { action(); }
                catch (Exception e) { Check(false, e.ToString()); }
                Say((failures == before ? "PASS " : "FAILED ") + name);
            }
            Step("settings and displays", Start);
            Widgets("Show desktop without widgets", () => WithApplication(ShowDesktopAlone));
            Step("first launch arrangement", () => { kitty = new(); FirstRun(kitty); });
            if (kitty is not null)
            {
                Widgets("weather, calendar and to-dos separately", () => Separately(kitty));
                Widgets("glass", () => Glassy(kitty));
                Widgets("windows stay between the desktop and applications", () => WithApplication(w => Layers(kitty, w)));
                Widgets("mouse and keyboard", () => WithApplication(w => Hands(kitty, w)));
                Widgets("to-do categories", () => Categories(kitty));
                Widgets("categories with a real mouse", () => WithApplication(w => CategoryHands(kitty, w)));
                Widgets("any date from the calendar", () => WithApplication(_ => AnyDate(kitty)));
                Widgets("terminal", () => Terminal(kitty));
                Widgets("several terminals", () => Terminals(kitty));
                Widgets("folders", () => Folders(kitty));
                Widgets("choosing a folder", () => WithApplication(w => ChoosingFolders(kitty, w)));
                Widgets("layout editor", () => Editing(kitty));
                Widgets("pomodoro buttons", () => Pomodoro(kitty));
                Preview("reading files for the preview", PreviewReads);
                Preview("preview in File Explorer", () => PreviewExplorer(kitty));
                Bar("places of the wallpaper", WallpaperPlaces);
                Bar("top bar", () => WithApplication(w => TopBarWorks(kitty, w)));
                Screens("Dock with a full screen", () => WithApplication(w => DockElsewhere(kitty, w)));
                Screens("top bar with a full screen and other wallpapers", () => WithApplication(w => TopBarElsewhere(kitty, w)));
                Scales("black strip at every scale of the screen", () => StripOnScales(kitty));
                Dock("logos of Store apps", StoreLogos);
                Dock("side Dock", () => SideDockOpens(kitty));
                Dock("side Dock and full screen", () => SideDockOverGames(kitty));
                Dock("search", () => WithApplication(w => Searching(kitty, w)));
                Dock("Dock in place of the taskbar", () => WithApplication(w => MainDockWorks(kitty, w)));
                Widgets("menus and dialogs", () => MenusAndDialogs(kitty));
                Widgets("150% scaling", () => Scaling(kitty));
                Widgets("sample pictures", Pictures);
                kitty.Stop();
                Dock("the taskbar comes back after a crash", TaskbarReturns); // A running copy would restore it first.
            }
            Say(failures == 0 ? "ALL PASSED" : $"{failures} FAILURES");
            app.Shutdown(failures == 0 ? 0 : 1);
        }, DispatcherPriority.ApplicationIdle);
        var code = app.Run();
        try { Directory.Delete(data, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return code;
    }

    private static void Start()
    {
        Settings.Load();
        Check(Settings.Now is { BottomDock: true, Dock: false, DockDownloads: true, TopBar: true }, "a new installation starts with the Dock, the downloads in it and the top bar");
        Settings.Now.BottomDock = false;
        Settings.Now.Dock = true;
        Check(Displays.Refresh() && !Displays.Refresh());
        foreach (var d in Displays.All) Say($"  display {d.Frame} work {d.Work} scale {d.Scale} built-in {d.BuiltIn}");
        Say($"  Windows {Environment.OSVersion.Version}, shell {CommandJob.Name}, desktop host {Desk.Host}");
        Say($"  protocols: outlookcal {Shell.HasProtocol("outlookcal")}, bingweather {Shell.HasProtocol("bingweather")}, https {Shell.HasProtocol("https")}, none {Shell.HasProtocol("deskkitty-none")}");
        Check(!Shell.HasProtocol("deskkitty-none"));
        Settings.Now.TodoMode = 5;
        Settings.Now.CardSize[1] = 1;
        Settings.Save();
        Settings.Load();
        Check(Settings.Now.TodoMode == 5 && Settings.Now.CardSize.SequenceEqual([0, 1, 2]));
        // Files from the first preview had one switch for weather, calendar and to-dos.
        foreach (var old in new[] { true, false })
        {
            File.WriteAllText(Store.At("settings.json"), $"{{ \"Cards\": {(old ? "true" : "false")}, \"City\": \"부산\" }}");
            Settings.Load();
            Check(Settings.Now.Weather == old && Settings.Now.Calendar == old && Settings.Now.Todo == old && Settings.Now.City == "부산");
            Check(!Settings.Now.BottomDock, "an update leaves the taskbar where it is");
            Settings.Now.Calendar = !old;
            Settings.Save();
            Settings.Load();
            Check(Settings.Now.Weather == old && Settings.Now.Calendar == !old && !File.ReadAllText(Store.At("settings.json")).Contains("Cards"));
        }
        // Everyone gets the downloads in the Dock once. Whoever takes them out does not get them again.
        File.WriteAllText(Store.At("settings.json"), "{ \"BottomDock\": true, \"DockDownloads\": false }");
        Settings.Load();
        Check(Settings.Now is { BottomDock: true, DockDownloads: true }, "an update puts the downloads in the Dock");
        Settings.Now.DockDownloads = false;
        Settings.Save();
        Settings.Load();
        Check(!Settings.Now.DockDownloads, "the downloads stay out of the Dock when the user took them out");
        File.WriteAllText(Store.At("settings.json"), "{ broken");
        Settings.Load();
        Check(Settings.Now.TodoMode == TodoList.Automatic && File.ReadAllText(Store.At("settings.json.broken")) == "{ broken");
    }

    private static void Placed(Kitty kitty)
    {
        foreach (var key in Pieces.All.Where(Settings.Now.Shows))
        {
            var window = kitty.Window(key);
            Check(window.IsVisible, $"{key} visible");
            Native.GetWindowRect(window.Handle, out var r);
            var expected = Displays.For(window.Frame).ToPixels(window.Frame);
            Check((r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) == expected, $"{key} at {r.Left},{r.Top},{r.Right - r.Left},{r.Bottom - r.Top} expected {expected}");
            var content = (FrameworkElement)window.Content;
            Check(Math.Abs(content.ActualWidth - window.Frame.W) <= 1.01 && Math.Abs(content.ActualHeight - window.Frame.H) <= 1.01, $"{key} content {content.ActualWidth}x{content.ActualHeight} frame {window.Frame}");
        }
    }

    private static void FirstRun(Kitty kitty)
    {
        kitty.Start();
        Wait(1.5);
        Placed(kitty);
        foreach (var key in Pieces.Kinds) Check(Displays.Primary.Work.Contains(kitty.Window(key).Frame) || !Settings.Now.Shows(key));
        Check(!kitty.Window(Piece.Terminal).IsVisible && !kitty.Window(Piece.Garden).IsVisible);
        Check(kitty.Monitor.Load is { Cpu: not null, Disk: not null, Memory.Pressure: not Pressure.Unavailable });
        Screen("01-first-run");
        kitty.Todos.Add("도서관에 책 반납하기", DateTime.Today);
        foreach (var t in Samples.Titles.Skip(1)) kitty.Todos.Add(t);
        Settings.Now.Terminal = Settings.Now.Garden = true;
        Settings.Now.City = "서울";
        kitty.Online.Show(Samples.Weather, Samples.Garden());
        kitty.Apply();
        Wait(0.6);
        Placed(kitty);
        Screen("02-everything");
    }

    private static void Separately(Kitty kitty)
    {
        var menu = Group(kitty.MenuItems(), "위젯 관리").Items.OfType<MenuItem>().Select(i => (string)i.Header).ToList();
        Check(!Pieces.Kinds.Any(k => menu.Contains(k.Label())), $"widgets are not in the menu: {string.Join(", ", menu)}");
        void Flip(Piece key)
        {
            Settings.Now.Show(key, !Settings.Now.Shows(key));
            kitty.Apply();
            Wait(0.3);
        }
        (string Name, Piece Key)[] cards = [("날씨", Piece.Weather), ("달력", Piece.Calendar), ("일정", Piece.Reminders)];
        var before = kitty.Frames;
        foreach (var (name, key) in cards)
        {
            Flip(key);
            foreach (var k in Pieces.Kinds) Check(kitty.Window(k).IsVisible == (k != key && k != Piece.Today), $"{name} off: {k}");
            if (Displays.Primary.Work.W >= 1900)
                foreach (var k in Pieces.Kinds.Where(k => k != key)) Check(kitty.Frames[k] == before[k], $"{name} off: {k} moved from {before[k]} to {kitty.Frames[k]}");
            if (key == Piece.Weather) Screen("02-without-weather");
            Flip(key);
            Check(kitty.Window(key).IsVisible && Pieces.Kinds.All(k => kitty.Frames[k] == before[k]), $"{name} on again");
        }
        Placed(kitty);
    }

    // Glass

    private static Ground GlassOf(Kitty kitty, Piece key)
    {
        static Ground? Find(DependencyObject at) => at switch
        {
            Tile tile => tile.Glass,
            Backdrop back => back.Glass,
            _ => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(at)).Select(i => Find(VisualTreeHelper.GetChild(at, i))).FirstOrDefault(g => g is not null),
        };
        return Find((FrameworkElement)kitty.Window(key).Content)!;
    }

    /// <summary>How bright the middle of a glass is with white behind it.</summary>
    private static double Brightness(BitmapSource image)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var bits = new byte[w * h * 4];
        image.CopyPixels(bits, w * 4, 0);
        var middle = (h / 2 * w + w / 2) * 4;
        return (0.114 * bits[middle] + 0.587 * bits[middle + 1] + 0.299 * bits[middle + 2] + 255 - bits[middle + 3]) / 255;
    }

    /// <summary>The widgets are glass with the wallpaper behind them, and glass at rest costs nothing.</summary>
    private static void Glassy(Kitty kitty)
    {
        // Where Windows puts a picture of 200 x 100 on a monitor of 400 x 400.
        Check(Walls.Place(0, 200, 100, 400, 400) == new Rect(100, 150, 200, 100) && Walls.Place(2, 200, 100, 400, 400) == new Rect(0, 0, 400, 400)
            && Walls.Place(3, 200, 100, 400, 400) == new Rect(0, 100, 400, 200) && Walls.Place(4, 200, 100, 400, 400) == new Rect(-200, 0, 800, 400)
            && Walls.Place(4, 100, 250, 400, 400) == new Rect(0, -200, 400, 1000), "places of a wallpaper");
        Piece[] keys = [.. Pieces.All.Where(Settings.Now.Shows)];
        void Rest() { Wait(0.4); Wait(8, () => !Walls.Busy); Wait(0.3); }
        void Wallpaper(string name, Action<DrawingContext> paint)
        {
            var visual = new DrawingVisual();
            using (var g = visual.RenderOpen()) paint(g);
            var image = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            Save(image, name);
            var version = Walls.Version;
            SystemParametersInfoW(20, 0, Path.GetFullPath(Path.Combine(output, name + ".png")), 3);
            Wait(12, () => Walls.Version != version);
            Check(Walls.Version != version, $"{name} is noticed");
            Rest();
        }
        Rest();
        foreach (var key in keys) Check(GlassOf(kitty, key).Liquid, $"{key} is glass");
        using var registry = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var before = registry?.GetValue("WallPaper") as string ?? "";
        Ground.Times.Clear();
        Wallpaper("white-wallpaper", g => g.DrawRectangle(Brushes.White, null, new(0, 0, 1600, 900)));
        foreach (var key in keys) Check(Brightness(GlassOf(kitty, key).Picture!) < 0.67, $"white text on {key} over white: {Brightness(GlassOf(kitty, key).Picture!):0.00}");
        Screen("02-glass-white");
        CardsWithContrast(keys.Select(k => GlassOf(kitty, k)).ToList(), Rest);
        Wallpaper("colorful-wallpaper", g =>
        {
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x17, 0x3a, 0x5e), Color.FromRgb(0xd9, 0x8f, 0x6a), 35), null, new(0, 0, 1600, 900));
            foreach (var (y, color) in new[] { (260, 0x2f5f86), (430, 0x4f9d90), (600, 0xe2a878), (760, 0x1a2a4c) })
                g.DrawGeometry(Paint.Brush(color), null, Geometry.Parse($"M0,{y} C250,{y - 190} 420,{y + 150} 760,{y - 20} S1250,{y - 170} 1600,{y + 60} V900 H0 Z"));
        });
        Screen("02-glass-colorful");
        Say($"  GLASS {Ground.Times.Count} pictures, {Ground.Times.Average():0.0} ms on average, {Ground.Times.Max():0.0} ms at most");

        // Many small steps end in one new picture.
        var box = kitty.Window(Piece.Weather).Frame;
        var count = Ground.Times.Count;
        for (var i = 1; i <= 20; i++) { kitty.Put(Piece.Weather, box with { X = box.X + i }); Wait(0.01); }
        Rest();
        Check(Ground.Times.Count - count is >= 1 and <= 4, $"{Ground.Times.Count - count} pictures for a widget that moved");
        kitty.Put(Piece.Weather, box);
        Rest();
        count = Ground.Times.Count;
        Wait(5.5);
        Check(Ground.Times.Count == count && Walls.Kept == 0, $"at rest: {Ground.Times.Count - count} pictures, {Walls.Kept} wallpapers in memory");
        Ground.Press(kitty.Weather, true);
        Wait(0.2);
        if (SystemParameters.ClientAreaAnimation)
        {
            Check(((ScaleTransform)kitty.Weather.RenderTransform).ScaleX < 0.97, "a card gives way under a click");
            Ground.Press(kitty.Weather, false);
            Wait(0.7);
            Check(Math.Abs(((ScaleTransform)kitty.Weather.RenderTransform).ScaleX - 1) < 0.001, "and springs back");
        }
        else Check(kitty.Weather.RenderTransform is not ScaleTransform, "a card stands still when Windows has no animations");

        var last = Walls.Version;
        SystemParametersInfoW(20, 0, before, 3);
        Wait(12, () => Walls.Version != last);
        Rest();
        Check(keys.All(k => GlassOf(kitty, k).Liquid), "glass with the first wallpaper again");
    }

    /// <summary>The real switch of Windows, without the colors of a theme, which would also take the wallpaper away.</summary>
    private static void WithContrast(Action work)
    {
        const uint get = 0x42, set = 0x43, tell = 3; // Windows only tells about it when it is also saved.
        const int on = 1, onlySwitch = 0x1000;
        var info = new Native.HIGHCONTRAST { Size = Marshal.SizeOf<Native.HIGHCONTRAST>() };
        Check(Native.HighContrast(get, info.Size, ref info, 0) && (info.Flags & on) == 0 && !Contrast.On, "no contrast theme at first");
        var first = info.Flags;
        void Switch(bool to)
        {
            info.Flags = (to ? first | on : first & ~on) | onlySwitch;
            Check(Native.HighContrast(set, info.Size, ref info, tell), "the contrast setting can be changed");
            Wait(8, () => Contrast.On == to);
            Check(Contrast.On == to, $"the contrast setting is noticed: {to}");
        }
        try
        {
            Switch(true);
            work();
        }
        finally { Switch(false); }
    }

    private static void CardsWithContrast(List<Ground> cards, Action rest)
    {
        List<double> Seen() => cards.Select(c => Brightness(c.Picture!)).ToList();
        var usual = Seen();
        WithContrast(() =>
        {
            rest();
            var firm = Seen();
            Say($"  white behind the cards: {usual.Max():0.00} as usual, {firm.Max():0.00} with a contrast theme");
            Check(firm.All(v => v <= 0.465), "white text is easy to read with a contrast theme");
            Screen("02-glass-contrast");
        });
        rest();
        Check(Seen().SequenceEqual(usual), "the glass is as before without it");
    }

    /// <summary>How bright most of a part of the screen is, which is the glass and not what is written on it.</summary>
    private static double Mostly(Native.POINT from, Native.POINT to)
    {
        if (Shot.Read(from.X, from.Y, to.X - from.X, to.Y - from.Y) is not { } bits) return double.NaN;
        var all = Enumerable.Range(0, bits.Length / 4).Select(i => 114 * bits[i * 4] + 587 * bits[i * 4 + 1] + 299 * bits[i * 4 + 2]).ToList();
        all.Sort();
        return all[all.Count / 2] / 255000.0;
    }

    /// <summary>The windows of the top bar over a light wallpaper.</summary>
    private static void BarWithContrast(TopBar bar)
    {
        var panel = bar.Panel;
        List<(string Name, double Light)> Open(TopBar.Kind kind, string picture)
        {
            var area = bar.Parts.First(p => p.Kind == kind).Area;
            Click(Pixel(bar, area.X + area.Width / 2, area.Y + area.Height / 2));
            Wait(3, () => panel.Window.IsVisible);
            Wait(0.8);
            Check(panel.Open, $"{kind} opens");
            Screen(picture);
            var seen = panel.Cards.Select(c => ($"{c.Card}", Mostly(Pixel(panel, c.Area.X + 8, c.Area.Y + 8), Pixel(panel, c.Area.Right - 8, c.Area.Bottom - 8)))).ToList();
            panel.Close();
            Wait(2, () => !panel.Window.IsVisible);
            Wait(0.6);
            return seen;
        }
        string All(List<(string Name, double Light)> seen) => string.Join(", ", seen.Select(s => $"{s.Name} {s.Light:0.00}"));
        SystemStatus.Laptop = true;
        Music.Example = new("고양이의 낮잠", "창가의 밴드", true, true, true, Cover());
        Wait(8, () => bar.Parts.Any(p => p.Kind == TopBar.Kind.Battery));
        Say($"  as usual: {All(Open(TopBar.Kind.Controls, "79-bar-light-controls"))}");
        WithContrast(() =>
        {
            Wait(1);
            foreach (var (kind, picture) in new[] { (TopBar.Kind.Controls, "79-bar-contrast-controls"), (TopBar.Kind.Date, "79-bar-contrast-month"), (TopBar.Kind.Sound, "79-bar-contrast-sound"), (TopBar.Kind.Battery, "79-bar-contrast-battery") })
            {
                var seen = Open(kind, picture);
                Say($"  with contrast, white {panel.Look.White:0.00}: {All(seen)}");
                Check(seen.All(s => s.Light <= 0.47), $"white text is easy to read on {kind}");
            }
            if (bar.Parts.FirstOrDefault(p => p.Kind == TopBar.Kind.Hidden) is not { } hidden) return;
            Click(Pixel(bar, hidden.Area.X + hidden.Area.Width / 2, 16));
            Wait(6, () => HiddenIcons.Open && HiddenIcons.Glass is { On: true, Icons: not null });
            Wait(1.2);
            Screen("79-bar-contrast-hidden");
            if (HiddenIcons.Glass is { On: true } glass)
            {
                var (x, y, w, h) = Displays.Primary.ToPixels(glass.Window.Frame.Inset(Bubble.Shade + 4));
                var light = Mostly(new() { X = x, Y = y }, new() { X = x + w, Y = y + h });
                Say($"  hidden icons, white {glass.Look.White:0.00}: {light:0.00}");
                Check(light <= 0.47, "white icons are easy to see");
            }
            else Check(false, "the hidden icons open with a contrast theme");
            Click(Pixel(bar, hidden.Area.X + hidden.Area.Width / 2, 16));
            Wait(3, () => !HiddenIcons.Open);
            Wait(0.5);
        });
        SystemStatus.Laptop = false;
        Music.Example = null;
    }

    // Order

    private static int Depth(nint h) => Desk.Order().IndexOf(h);

    private static void Under(Kitty kitty, nint above, string when)
    {
        var order = Desk.Order();
        var floor = order.IndexOf(Desk.Host);
        foreach (var key in Pieces.All.Where(Settings.Now.Shows))
        {
            var i = order.IndexOf(kitty.Window(key).Handle);
            Check(i < floor || floor < 0, $"{when}: {key} at {i} is below the desktop at {floor}");
            if (above != 0) Check(i > order.IndexOf(above), $"{when}: {key} at {i} covers the application at {order.IndexOf(above)}");
        }
    }

    private static void WithApplication(Action<nint> work)
    {
        var app = Process.Start(new ProcessStartInfo("cmd.exe", "/k title DeskKitty-Check") { UseShellExecute = true })!;
        try
        {
            nint window = 0;
            Wait(8, () => (window = Desk.Order().FirstOrDefault(h => Native.IsWindowVisible(h) && TitleOf(h).Contains("DeskKitty-Check"))) != 0);
            Check(window != 0, "test application window");
            Native.SetForegroundWindow(window);
            Native.SetWindowPos(window, 0, 500, 120, 900, 500, 0x40);
            Wait(1.2);
            work(window);
        }
        finally { app.KillAll(); }
        Wait(0.5);
    }

    /// <summary>Where a window is and what is in front, for a check that fails.</summary>
    private static string Around(nint window)
    {
        Native.GetWindowRect(window, out var r);
        return $"{r.Left},{r.Top}-{r.Right},{r.Bottom}, maximized {Native.IsZoomed(window)}, minimized {Native.IsIconic(window)}, in front {ClassOf(Native.GetForegroundWindow())}";
    }

    /// <summary>Watches a window every millisecond, because it can jump for less than a tenth of a second. Ends with the call of the result.</summary>
    private static Func<string> Steady(nint window)
    {
        var seen = new List<string>();
        var clock = Stopwatch.StartNew();
        Native.GetWindowRect(window, out var last);
        var stop = false;
        var watch = System.Threading.Tasks.Task.Run(() =>
        {
            while (!System.Threading.Volatile.Read(ref stop))
            {
                if (Native.GetWindowRect(window, out var r) && !r.Equals(last))
                {
                    last = r;
                    seen.Add($"{clock.ElapsedMilliseconds} ms: {r.Top}-{r.Bottom}");
                }
                System.Threading.Thread.Sleep(1);
            }
        });
        return () =>
        {
            System.Threading.Volatile.Write(ref stop, true);
            watch.Wait();
            return string.Join(", ", seen);
        };
    }

    private static void WinD()
    {
        foreach (var (key, up) in new[] { (0x5B, 0), (0x44, 0), (0x44, 2), (0x5B, 2) }) keybd_event((byte)key, 0, (uint)up, 0);
        Wait(1.8);
    }

    private static string State(nint window) =>
        $"application {(Native.IsIconic(window) ? "minimized" : "open")}, foreground {ClassOf(Native.GetForegroundWindow())}";

    /// <summary>How this machine behaves by itself, to tell our mistakes from the system's.</summary>
    private static void ShowDesktopAlone(nint window)
    {
        WinD();
        Say($"  Win+D: {State(window)}");
        WinD();
        Say($"  Win+D again: {State(window)}");
        restores = !Native.IsIconic(window);
    }

    private static bool restores;

    private static bool Pinned(WidgetWindow w) => ((long)Native.GetWindowLongPtr(w.Handle, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;

    private static void EditingOnTop(Kitty kitty)
    {
        foreach (var key in Pieces.All.Where(Settings.Now.Shows)) Check(Pinned(kitty.Window(key)), $"{key} stays above other windows while editing");
    }

    private static void Layers(Kitty kitty, nint window)
    {
        {
            Under(kitty, window, "application open");
            Screen("03-application");
            kitty.Terminal.Focus(true);
            Wait(0.5);
            Under(kitty, window, "terminal focused");

            for (var round = 0; round < 2; round++)
            {
                WinD();
                Under(kitty, 0, "show desktop");
                foreach (var key in Pieces.All.Where(Settings.Now.Shows))
                {
                    Check(!Native.IsIconic(kitty.Window(key).Handle), $"{key} minimized");
                    Native.DwmGetWindowAttribute(kitty.Window(key).Handle, 14, out var cloaked, 4);
                    Check(cloaked == 0, $"{key} cloaked");
                }
                Say($"  Win+D: {State(window)}");
                if (round == 0) Screen("04-show-desktop");
                WinD();
                Say($"  Win+D again: {State(window)}");
                Check(!restores || !Native.IsIconic(window), "Win+D restores the application");
                ShowWindow(window, 9);
                Native.SetForegroundWindow(window);
                Wait(1);
                Under(kitty, window, "desktop restored");
            }
            Screen("05-restored");
        }
    }

    // Real input

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int command);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint flags);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    private static Native.POINT Pixel(FrameworkElement view, double x, double y)
    {
        var p = view.PointToScreen(new(x, y));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }

    private static nint At(Native.POINT p) => GetAncestor(WindowFromPoint(p), 2);

    private static void Click(Native.POINT p, bool right = false)
    {
        SetCursorPos(p.X, p.Y);
        Wait(0.15);
        mouse_event(right ? 8u : 2u, 0, 0, 0, 0);
        Wait(0.05);
        mouse_event(right ? 16u : 4u, 0, 0, 0, 0);
        Wait(0.6);
    }

    private static void Key(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
        Wait(0.4);
    }

    /// <summary>A key together with Ctrl.</summary>
    private static void Chord(byte key)
    {
        keybd_event(0x11, 0, 0, 0);
        Key(key);
        keybd_event(0x11, 0, 2, 0);
        Wait(0.5);
    }

    private static void Write(string text)
    {
        var inputs = text.SelectMany(c => new[] { 4u, 6u }.Select(f => new INPUT { Type = 1, Scan = c, Flags = f })).ToArray();
        SendInput((uint)inputs.Length, inputs, 40);
        Wait(0.5);
    }

    private static Native.POINT Middle(WidgetWindow w)
    {
        Native.GetWindowRect(w.Handle, out var r);
        return new() { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
    }

    /// <summary>Uses widgets the way a person does, first over an open application and then after Win+D.</summary>
    private static void Hands(Kitty kitty, nint window)
    {
        // The gap between the two halves of the clock is transparent, so aim at one of them.
        var top = At(Pixel(kitty.Clock, kitty.Clock.ActualWidth / 4, 40));
        if (top != kitty.Window(Piece.Clock).Handle)
        {
            // New Windows accounts on build machines may show a full-screen setup page.
            Say($"  not checked: {ClassOf(top)} covers the widgets");
            Check(ClassOf(top) == "Windows.UI.Core.CoreWindow", "widgets can be clicked");
            return;
        }
        Native.SetWindowPos(window, 0, 60, 640, 700, 360, 0x40); // Keep the widgets clickable.
        Wait(0.5);
        var t = kitty.Terminal;
        foreach (var raised in new[] { false, true })
        {
            var when = raised ? "after Win+D" : "over an application";
            if (raised) WinD();
            Click(Pixel(t, t.ActualWidth / 2, 55));
            Write("echo '안녕 고양이'");
            Check(t.Draft == "echo '안녕 고양이'", $"{when}: typed into the terminal: {t.Draft}, {State(window)}");
            Key(0x0D);
            Wait(15, () => !t.Busy);
            Check(t.LogText.Contains("\r\n안녕 고양이") || t.LogText.Contains("\n안녕 고양이"), $"{when}: {t.LogText}");
            t.Toggle();
            Wait(0.6);
            Check(At(Middle(t.Window)) == t.Window.Handle, $"{when}: the large terminal is in front");
            foreach (var key in Pieces.All.Where(k => k != Piece.Terminal && Settings.Now.Shows(k)))
                Check(Depth(kitty.Window(key).Handle) > Depth(t.Window.Handle), $"{when}: {key} covers the large terminal");
            Check(!Pinned(t.Window), $"{when}: other applications can cover the large terminal");
            Screen(raised ? "06-terminal-raised" : "06-terminal-large");
            Key(0x1B);
            Check(!t.Expanded, $"{when}: Esc closes the large terminal");
            t.Clear();
            if (!raised)
            {
                var frames = kitty.Frames;
                Chord(0x4E);
                Check(kitty.Terminals.Count == 2 && kitty.Terminals.ContainsKey(Piece.Terminal2), "Ctrl+N opens another terminal");
                if (kitty.Terminals.TryGetValue(Piece.Terminal2, out var other))
                {
                    Write("echo second");
                    Check(other.Draft == "echo second" && t.Draft.Length == 0, $"typing goes to the new terminal: {other.Draft}/{t.Draft}");
                    Chord(0x57);
                }
                Check(kitty.Terminals.Count == 1 && frames.Same(kitty.Frames), "Ctrl+W closes it and nothing moved");
            }

            Click(Pixel(kitty.Clock, kitty.Clock.ActualWidth / 4, 40), true);
            Check(Menu is { IsOpen: true }, $"{when}: menu opens");
            if (Menu is { IsOpen: true } menu)
            {
                var group = Group(menu.Items, "위젯 관리");
                // A hand moves a little all the time. Windows can miss one jump of the pointer.
                for (var i = 0; i < 10 && !group.IsSubmenuOpen; i++)
                {
                    SetCursorPos(Pixel(group, 60 + i % 2 * 3, 12).X, Pixel(group, 60, 12).Y);
                    Wait(0.9, () => group.IsSubmenuOpen);
                }
                Wait(0.3);
                Check(group.IsSubmenuOpen, $"{when}: submenu opens");
                Screen(raised ? "09-menu-raised" : "09-menu");
                Click(new() { X = 500, Y = 900 });
                Check(!menu.IsOpen, $"{when}: a click elsewhere closes the menu");
            }
            if (raised) Under(kitty, 0, when);

            Click(Pixel(kitty.Clock, kitty.Clock.ActualWidth / 4, 40), true);
            Click(Pixel(Menu!.Items.OfType<MenuItem>().First(i => ((string)i.Header).StartsWith("위젯 편집")), 60, 12));
            Check(kitty.Editor.Active, $"{when}: choosing a menu item starts editing");
            EditingOnTop(kitty);
            var home = kitty.Window(Piece.Focus).Frame;
            var from = Middle(kitty.Window(Piece.Focus));
            SetCursorPos(from.X, from.Y);
            Wait(0.2);
            mouse_event(2, 0, 0, 0, 0);
            for (var i = 1; i <= 10; i++)
            {
                SetCursorPos(from.X - 9 * i, from.Y + 11 * i);
                Wait(0.03);
            }
            mouse_event(4, 0, 0, 0, 0);
            Wait(0.4);
            var dragged = kitty.Editor.Frame(Piece.Focus);
            Check(dragged.X < home.X - 40 && dragged.Y > home.Y + 40, $"{when}: dragging moves the pomodoro from {home} to {dragged}");
            Screen(raised ? "07-dragging-raised" : "07-dragging");
            Key(0x1B);
            Check(!kitty.Editor.Active && kitty.Window(Piece.Focus).Frame == home, $"{when}: Esc cancels editing");

            Click(Pixel(kitty.Todo, 60, 60));
            var todo = kitty.TodoWindow;
            Check(todo is { IsVisible: true } && At(Middle(todo)) == todo.Handle, $"{when}: the to-do window is in front");
            Write("우유 사기" + (raised ? " 2" : ""));
            Key(0x0D);
            Check(kitty.Todos.Open.Any(i => i.Title == "우유 사기" + (raised ? " 2" : "")), $"{when}: added a to-do");
            Screen(raised ? "10-todo-raised" : "10-todo");
            Key(0x1B);
            Check(todo is { IsVisible: false }, $"{when}: Esc closes the to-do window");

            var play = kitty.Focus.Button(1);
            var spot = Pixel(kitty.Focus, play.X + play.Width / 2, play.Y + play.Height / 2);
            // The build machine's own console opens at a different place each time and may cover this button.
            if (raised || At(spot) == kitty.Window(Piece.Focus).Handle)
            {
                Click(spot);
                Check(kitty.Focus.Session.Running, $"{when}: pomodoro starts");
                Click(spot);
                Check(!kitty.Focus.Session.Running, $"{when}: pomodoro pauses");
            }
            else Say($"  {when}: {ClassOf(At(spot))} covers the pomodoro");
            kitty.Focus.Press(0, DateTime.UtcNow);
            Under(kitty, 0, when);
        }
        kitty.Todos.Items.RemoveAll(i => i.Title.StartsWith("우유 사기"));
        ShowWindow(window, 9);
        Native.SetForegroundWindow(window);
        Wait(1);
        Under(kitty, window, "after using widgets");
        foreach (var key in Pieces.Kinds) Check(!Pinned(kitty.Window(key)), $"{key} is no longer above other windows");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint h, System.Text.StringBuilder text, int max);
    private static string TitleOf(nint h) { var s = new System.Text.StringBuilder(256); GetWindowTextW(h, s, 256); return s.ToString(); }
    private static string ClassOf(nint h) { var s = new System.Text.StringBuilder(256); Native.GetClassNameW(h, s, 256); return s.ToString(); }

    // Terminal

    private static void Terminal(Kitty kitty)
    {
        var t = kitty.Terminal;
        var old = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "데스크 키티")).FullName;
        void Run(string code, string? shell)
        {
            t.Draft = code;
            t.Execute(shell);
            Wait(25, () => !t.Busy);
            Check(!t.Busy, $"finished: {code}");
        }
        foreach (var shell in new[] { old, CommandJob.Executable }.Distinct())
        {
            t.Clear();
            Run($"cd '{folder}'\nWrite-Output \"한글 출력 확인\"", shell);
            Check(t.LogText.Contains("한글 출력 확인") && t.CurrentFolder == folder, $"{shell}: {t.LogText} in {t.CurrentFolder}");
            Check(t.Draft.Length == 0 && t.StatusText.StartsWith("PowerShell"));
            Run("(Get-Location).Path", shell);
            Check(t.LogText.TrimEnd().EndsWith("데스크 키티"));
            Run("cmd /c echo 네이티브", shell);
            Check(t.LogText.Contains("네이티브\r\n") || t.LogText.TrimEnd().EndsWith("네이티브"), t.LogText);
            Run("Get-ChildItem $env:windir -Filter *.exe | Select-Object -First 2 Name, Length; 'after table'", shell);
            Check(t.LogText.TrimEnd().EndsWith("after table"), t.LogText);
            Run("cmd /c exit 7", shell);
            Check(t.StatusText == "exit 7", t.StatusText);
            Run("exit 9", shell);
            Check(t.StatusText == "exit 9" && t.CurrentFolder == folder, t.StatusText);
            Run("Get-Item 'Z:\\none-such'", shell);
            Check(t.StatusText == "exit 1" && t.LogText.Contains("none-such") && !t.LogText.Contains("CLIXML") && !t.LogText.Contains("<Objs"), t.LogText);
            Run("if (", shell);
            Check(t.StatusText == "exit 1");
            Run("cmd /c \"echo problem 1>&2\"", shell);
            Check(t.LogText.TrimEnd().EndsWith("problem"), t.LogText);
            Run("'x' * 90000; 'tail'", shell);
            Check(t.LogText.Contains("생략") && !t.LogText.Contains("tail\r\n\r"), "limit");
            t.Draft = "Start-Sleep 30";
            t.Execute(shell);
            Wait(1.5);
            Check(t.Busy);
            t.Stop();
            Wait(5, () => !t.Busy);
            Check(!t.Busy && t.StatusText == "중지됨");
        }
        t.Clear();
        t.Draft = "keep this draft";
        var compact = t.Compact;
        t.Toggle();
        Wait(0.5);
        Check(t.Expanded && t.Window.Frame.W >= 700);
        Screen("06-terminal-expanded");
        t.Collapse();
        Wait(0.3);
        Check(t.Window.Frame == compact && t.Draft == "keep this draft");
        t.Draft = string.Concat(Enumerable.Repeat("긴 명령어를 입력해도 ", 40));
        Wait(0.2);
        Picture(t, "terminal-wrapped");
        t.Draft = "";
        t.UseStartFolder();
        Check(t.CurrentFolder == Shell.Home);
        Run("echo 'Hello, DeskKitty!'", null);
        Directory.Delete(folder);
    }

    private static void Terminals(Kitty kitty)
    {
        var s = Settings.Now;
        Arrangement Shown() => new(kitty.Frames.Where(p => s.Shows(p.Key)));
        void Same(Arrangement expected, string when)
        {
            var now = Shown();
            Check(now.Same(expected), $"{when}: " + string.Join(" ", Pieces.All.Where(k => now.GetValueOrDefault(k) != expected.GetValueOrDefault(k))
                .Select(k => $"{k} {expected.GetValueOrDefault(k)} -> {now.GetValueOrDefault(k)}")));
        }
        void Run(Piece key, string code)
        {
            kitty.Terminals[key].Draft = code;
            kitty.Terminals[key].Execute();
        }
        void Done(Piece key)
        {
            Wait(25, () => !kitty.Terminals[key].Busy);
            Check(!kitty.Terminals[key].Busy, $"{key} finished");
        }
        var before = Shown();
        Check(!kitty.Editor.Custom && s.TerminalWindows is [Piece.Terminal]);
        kitty.CloseTerminal(Piece.Terminal);
        Check(kitty.Terminal.Window.IsVisible, "the only terminal stays");
        for (var i = 1; i < 4; i++) Press(kitty.Terminals[Pieces.Terminals[i - 1]], "새 터미널 창  Ctrl+N");
        Wait(0.5);
        var all = Shown();
        Check(s.TerminalWindows.Count == 4 && all.Count == before.Count + 3 && before.All(p => all[p.Key] == p.Value), "four terminals, others unmoved");
        foreach (var a in Pieces.Terminals)
        {
            Say($"  {a.Label()} {all[a]}");
            Check(Displays.Primary.Work.Contains(all[a]));
            if (Displays.Primary.Work.W >= 1900) Check(all.All(p => p.Key == a || !p.Value.Intersects(all[a])), $"{a} has its own space");
        }
        Placed(kitty);
        Under(kitty, 0, "four terminals");
        kitty.AddTerminal();
        Check(kitty.Terminals.Count == 4, "limit");

        // Folders, output and commands are separate.
        var two = kitty.Terminals[Piece.Terminal2];
        Run(Piece.Terminal, "cd $env:windir; '첫 번째'");
        Run(Piece.Terminal2, "cd $env:TEMP; '두 번째'");
        Check(kitty.Terminal.Busy && two.Busy, "two commands at once");
        Run(Piece.Terminal4, "'네 번째'");
        foreach (var key in new[] { Piece.Terminal, Piece.Terminal2, Piece.Terminal4 }) Done(key);
        Check(kitty.Terminal.CurrentFolder != two.CurrentFolder && two.LogText.Contains("두 번째") && !two.LogText.Contains("첫 번째"), "separate sessions");
        Screen("06-terminals");

        // On a small screen they overlap. Using one brings it in front of the others.
        foreach (var key in new[] { Piece.Terminal, Piece.Terminal3, Piece.Terminal2, Piece.Terminal4 })
        {
            kitty.Terminals[key].Focus(true);
            Wait(0.4);
            var depth = Depth(kitty.Window(key).Handle);
            if (!kitty.Window(key).IsActive) Say($"  not checked: {key} could not be activated, foreground {ClassOf(Native.GetForegroundWindow())}");
            else Check(Pieces.All.Where(k => k != key && s.Shows(k)).All(k => Depth(kitty.Window(k).Handle) > depth), $"{key} is in front of the other widgets");
        }
        Under(kitty, 0, "after using each terminal");
        Same(all, "after using each terminal");

        // Switching the widget off keeps every session.
        var folder = two.CurrentFolder;
        s.Terminal = false;
        kitty.Apply();
        Check(kitty.Terminals.Values.All(t => !t.Window.IsVisible), "all are hidden");
        kitty.AddTerminal();
        Wait(0.3);
        Check(kitty.Terminals.Count == 4 && kitty.Terminals[Piece.Terminal2] == two && two.CurrentFolder == folder && two.Window.IsVisible, "all are back");
        Same(all, "off and on");

        // Closing one asks when a command is running and leaves the others alone.
        var three = kitty.Terminals[Piece.Terminal3];
        Run(Piece.Terminal3, "Start-Sleep 60");
        Wait(1);
        void Answer(bool accept) => OnSheet = sheet => sheet.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Wait(0.3);
            if (!accept) Screen("06-terminal-close");
            (accept ? sheet.Accept : sheet.Cancel!).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        });
        Answer(false);
        Press(three, "이 터미널 닫기  Ctrl+W");
        Check(three.Busy && three.Window.IsVisible && s.TerminalWindows.Count == 4, "cancel keeps it running");
        Answer(true);
        Press(three, "이 터미널 닫기  Ctrl+W");
        OnSheet = null;
        Wait(8, () => !three.Busy);
        Check(!three.Busy && !kitty.Terminals.ContainsKey(Piece.Terminal3), "closed and stopped");
        Arrangement Without(params Piece[] keys) => new(all.Where(p => !keys.Contains(p.Key)));
        Same(Without(Piece.Terminal3), "third closed");
        kitty.CloseTerminal(Piece.Terminal);
        Check(s.TerminalWindows is [Piece.Terminal2, Piece.Terminal4] && !kitty.Terminal.Window.IsVisible, "the first can be closed too");
        Same(Without(Piece.Terminal3, Piece.Terminal), "first closed");
        Placed(kitty);

        // The open windows and their places survive a restart.
        Settings.Load();
        s = Settings.Now;
        Check(s.TerminalWindows is [Piece.Terminal2, Piece.Terminal4] && s.Profiles.Resolve(Displays.All)[Piece.Terminal4] == all[Piece.Terminal4], "saved");
        kitty.Editor.Begin();
        Check(kitty.Editor.CoverCount == Shown().Count);
        kitty.Editor.ResetPreview();
        kitty.Editor.End(false);
        Same(Without(Piece.Terminal3, Piece.Terminal), "editing cancelled");
        kitty.AddTerminal();
        Check(s.TerminalWindows.Contains(Piece.Terminal) && kitty.Terminal.Window.IsVisible, "the first number is used again");
        kitty.CloseTerminal(Piece.Terminal2);
        kitty.CloseTerminal(Piece.Terminal4);
        kitty.Editor.ResetAll();
        kitty.Apply();
        Same(before, "back to one");
        Check(kitty.Terminals.Count == 1 && !kitty.Editor.Custom);
        Run(Piece.Terminal, "echo 'Hello, DeskKitty!'");
        Done(Piece.Terminal);
    }

    // Folders

    private static void Folders(Kitty kitty)
    {
        var name = "DeskKitty 확인 " + Guid.NewGuid().ToString("N")[..6];
        var original = Path.Combine(Shell.Desktop, name);
        var renamed = original + " 새 이름";
        var access = FolderAccess.Shared;
        Directory.CreateDirectory(original);
        File.WriteAllText(Path.Combine(original, "marker.txt"), "check");
        try
        {
            Check(access.Identity(original) is not null && access.Identity(original + "x") is null);
            var asked = 0;
            OnSheet = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                asked++;
                Wait(0.3);
                Screen("32-hide-originals");
                s.Accept.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            });
            Check(kitty.Pin([original]) && !kitty.Pin([original + "\\"]) && kitty.Shelf.Entries.Count == 1);
            Wait(3, () => Settings.Now.HideOriginals);
            OnSheet = null;
            Check(asked == 1 && Settings.Now is { HideOriginals: true, AskedOriginals: true }, "a folder from the desktop offers once to hide the original");
            Check(access.IsHidden(original) && File.Exists(Store.At("icons.json")));

            // Something shows it again.
            File.SetAttributes(original, FileAttributes.Directory);
            Wait(12, () => access.IsHidden(original));
            Check(access.IsHidden(original), "a folder that appears again is hidden again");

            // A new journal represents a restart after a crash. The folder was renamed meanwhile.
            Directory.Move(original, renamed);
            Directory.CreateDirectory(original);
            File.SetAttributes(original, FileAttributes.Directory | FileAttributes.Hidden);
            Check(access.Locate(Settings.Now.Folders[0]) == renamed, "renamed folder is found");
            new IconJournal(Store.At("icons.json"), access).Sync([], Shell.Desktop);
            Check(!access.IsHidden(renamed) && access.IsHidden(original), "only the recorded folder is restored");
            Settings.Now.HideOriginals = false;
            kitty.Apply();
            Check(kitty.Shelf.Entries[0].Path == renamed);

            var entry = kitty.Shelf.Entries[0];
            Check(kitty.TrashIfConfirmed(entry, () => false, _ => throw new InvalidOperationException()) is null && Directory.Exists(renamed));
            Check(kitty.TrashIfConfirmed(entry with { Path = original }, () => true, _ => throw new InvalidOperationException()) is not null);
            Check(kitty.TrashIfConfirmed(entry, () => true, _ => false) is not null && kitty.Shelf.Entries.Count == 1);
            var home = new PinnedFolder { Path = Shell.Home, Identity = access.Identity(Shell.Home) };
            Check(kitty.TrashIfConfirmed(new(home, Shell.Home), () => true, _ => throw new InvalidOperationException()) is not null);
            Check(Shell.CanRecycle(renamed) && !Shell.CanRecycle(@"\\server\share\x"));
            Check(kitty.TrashIfConfirmed(entry, () => true, p => Shell.Recycle(p, 0)) is null, "recycle");
            Check(!Directory.Exists(renamed) && kitty.Shelf.Entries.Count == 0 && Settings.Now.Folders.Count == 0);
            Check(InBin(Path.GetFileName(renamed)), "folder is in the Recycle Bin");
        }
        finally
        {
            foreach (var path in new[] { original, renamed }) if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        Check(Shell.Icon(Path.Combine(Environment.SystemDirectory, "calc.exe"), 96) is not null, "icons");
    }

    [DllImport("user32.dll")] private static extern nint GetDlgItem(nint dialog, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageW(nint h, uint message, nint w, string text);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint h, uint message, nint w, nint l);

    /// <summary>The real dialog of Windows, opened from the shelf and from its menu behind another application.</summary>
    private static void ChoosingFolders(Kitty kitty, nint application)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DeskKitty 폴더 " + Guid.NewGuid().ToString("N")[..6])).FullName;
        void Choose(Action open, string name, string? picture = null)
        {
            var path = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            var seen = false;
            Native.SetForegroundWindow(application);
            Wait(0.3);
            // A timer runs on top of the dialog's own message loop.
            var driver = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            driver.Tick += (_, _) =>
            {
                if (Picker.Dialog == 0) return;
                driver.Stop();
                seen = true;
                Wait(1);
                var dialog = Picker.Dialog;
                try
                {
                    Native.GetWindowRect(dialog, out var d);
                    var (x, y, w, h) = Displays.Primary.ToPixels(Displays.Primary.Work);
                    Check(Math.Abs(d.Left + d.Right - 2 * x - w) <= 2 && Math.Abs(d.Top + d.Bottom - 2 * y - h) <= 2, $"{name}: in the middle, {d.Left},{d.Top},{d.Right},{d.Bottom} of {w}x{h}");
                    Check(Depth(dialog) < Depth(application), $"{name}: in front of the application");
                    if (Native.GetForegroundWindow() != dialog) Say($"  {name}: foreground {ClassOf(Native.GetForegroundWindow())}");
                    open();
                    Wait(0.4);
                    Check(Picker.Dialog == dialog && Desk.Order().Count(o => Native.IsWindowVisible(o) && TitleOf(o) == "보관함에 폴더 추가") == 1, $"{name}: a second click opens no second dialog");
                    if (picture is not null) Screen(picture);
                    SendMessageW(GetDlgItem(dialog, 1152), 0xC, 0, path); // The folder name box, WM_SETTEXT
                    PostMessageW(GetDlgItem(dialog, 1), 0xF5, 0, 0); // The accept button, BM_CLICK
                    Wait(4, () => !Native.IsWindow(dialog));
                }
                finally { if (Native.IsWindow(dialog)) PostMessageW(dialog, 0x10, 0, 0); }
            };
            driver.Start();
            OnSheet = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => s.Accept.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
            open();
            driver.Stop();
            OnSheet = null;
            Wait(0.4);
            Check(seen && Picker.Dialog == 0, $"{name}: the dialog opened and closed");
            Check(kitty.Shelf.Entries.Any(e => e.Path == path), $"{name}: added, now {string.Join(", ", kitty.Shelf.Entries.Select(e => e.Name))}");
        }
        try
        {
            Check(kitty.Shelf.Entries.Count == 0, "the shelf starts empty");
            Choose(() => Tap(kitty.Shelf, new(0, 0, kitty.Shelf.ActualWidth, kitty.Shelf.ActualHeight)), "첫 폴더", "19-choose-folder");
            var add = Group(Group(kitty.MenuItems(), "위젯 관리").Items, "보관함 관리").Items.OfType<MenuItem>().First(i => (string)i.Header == "폴더 추가…");
            Choose(() =>
            {
                add.RaiseEvent(new(MenuItem.ClickEvent));
                Wait(0.2, () => Picker.Dialog != 0);
            }, "둘째 폴더");
            Screen("19-folders-added");
        }
        finally
        {
            Settings.Now.Folders.Clear();
            kitty.Apply();
            Directory.Delete(root, true);
        }
    }

    private static bool InBin(string name)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic item in shell.NameSpace(10).Items()) if ((string)item.Name == name) return true;
        return false;
    }

    // Editor

    private static void Editing(Kitty kitty)
    {
        var editor = kitty.Editor;
        var display = Displays.Primary;
        var before = kitty.Frames;
        var shown = Pieces.All.Where(Settings.Now.Shows).ToList();
        editor.Begin();
        Wait(0.6);
        Check(editor.Active && editor.CoverCount == shown.Count && editor.Bar!.IsVisible && editor.Bar.IsActive);
        EditingOnTop(kitty);
        Screen("07-editing");
        editor.StartDrag(Piece.Clock);
        var clock = editor.Frame(Piece.Clock);
        editor.Drag(Piece.Clock, clock, 0, -60, 40, display, false, false);
        var grown = editor.Frame(Piece.Clock);
        Check(grown.W > clock.W && Math.Abs(grown.Right - clock.Right) <= 1 && Math.Abs(grown.Y - clock.Y) <= 1, $"{clock} {grown}");
        foreach (var key in shown.Where(k => k != Piece.Clock && !clock.Intersects(before[k]) && grown.Intersects(before[k])))
            Check(editor.Frame(key) != before[key], $"{key} makes room: {before[key]} for {grown}");
        Check(shown.All(a => shown.All(b => a >= b || !editor.Frame(a).Intersects(editor.Frame(b)) || before[a].Intersects(before[b]))), "no new overlap");
        editor.Drag(Piece.Clock, clock, 0, -60, 40, display, false, true);
        Check(editor.Frame(Piece.Calendar) == before[Piece.Calendar], "Alt leaves neighbours alone");
        editor.Drag(Piece.Clock, clock, 0, 0, 0, display, false, false);
        Check(shown.All(k => editor.Frame(k) == before[k]), "exact reversal");
        editor.StopDrag();
        editor.End(false);
        Check(!editor.Custom && shown.All(k => kitty.Window(k).Frame == before[k]));

        editor.Begin();
        editor.StartDrag(Piece.Focus);
        editor.Drag(Piece.Focus, editor.Frame(Piece.Focus), null, -90, -70, display, false, true);
        editor.StopDrag();
        var moved = editor.Frame(Piece.Focus);
        editor.End(true);
        Wait(0.2);
        Settings.Load();
        Check(editor.Custom && kitty.Window(Piece.Focus).Frame == moved && Settings.Now.Profiles.Resolve(Displays.All)[Piece.Focus] == moved);
        Placed(kitty);
        Under(kitty, 0, "after editing");
        editor.Begin();
        editor.ResetPreview();
        editor.End(true);
        Check(!editor.Custom && shown.All(k => kitty.Window(k).Frame == before[k]), "reset");
        AddingWidgets(kitty);
    }

    /// <summary>The remove buttons and the gallery, with the real mouse when nothing covers the desktop.</summary>
    private static void AddingWidgets(Kitty kitty)
    {
        var editor = kitty.Editor;
        var s = Settings.Now;
        var before = kitty.Frames;
        List<Piece> Shown() => [.. Pieces.All.Where(k => kitty.Windows.Contains(k) && kitty.Window(k).IsVisible)];
        var start = Shown();
        void Same(string when) => Check(Shown().SequenceEqual(start) && start.All(k => kitty.Window(k).Frame == before[k]) && !editor.Custom, $"{when}: {string.Join(", ", Shown())}");
        void Press(Button b)
        {
            var spot = Pixel(b, b.ActualWidth / 2, b.ActualHeight / 2);
            if (At(spot) == ((WidgetWindow)Window.GetWindow(b)!).Handle) Click(spot);
            else
            {
                Say($"  pressed without the mouse: {ClassOf(At(spot))} covers {b}");
                b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Wait(0.3);
            }
        }
        void Minus(Piece key)
        {
            var face = editor.Face(key);
            var spot = Pixel(face, 11, 11);
            if (At(spot) == ((WidgetWindow)Window.GetWindow(face)!).Handle) Click(spot);
            else
            {
                Say($"  removed without the mouse: {ClassOf(At(spot))} covers {key}");
                editor.Remove(key);
            }
        }

        editor.Begin();
        Wait(0.5);
        foreach (var key in start)
        {
            Minus(key);
            Check(!kitty.Window(key).IsVisible && !s.Shows(key) && editor.Active, $"the minus takes {key} away");
            Check(Shown().All(k => kitty.Window(k).Frame == before[k]), $"nothing moves without {key}");
        }
        Check(editor.CoverCount == 0 && Shown().Count == 0);
        Settings.Load();
        s = Settings.Now;
        Check(start.All(s.Shows), "nothing is saved before Done");
        editor.End(false);
        Same("cancel brings all widgets back");

        editor.Begin();
        foreach (var key in start) editor.Remove(key);
        editor.End(true);
        Settings.Load();
        s = Settings.Now;
        Check(Shown().Count == 0 && !Pieces.All.Any(s.Shows), "done keeps them away");
        editor.Begin();
        Wait(0.6);
        var gallery = editor.Gallery!;
        Check(gallery is { IsVisible: true } && gallery.Cards.Count == Pieces.Kinds.Length, "the gallery opens by itself on an empty desktop");
        Check(Displays.Primary.Work.Contains(gallery.Frame) && !gallery.Frame.Intersects(editor.Bar!.Frame), $"{gallery.Frame} {editor.Bar!.Frame}");
        Screen("07-gallery");
        foreach (var key in gallery.Cards.Select(c => c.Key).ToList())
        {
            if (editor.Gallery is null) Press(editor.More!); // Everything else is out by now.
            Press(gallery.Cards.First(c => c.Key == key).Card);
            Check(kitty.Window(key).IsVisible && s.Shows(key) && kitty.Window(key).Level == Level.Top, $"the gallery adds {key}");
        }
        Check(gallery.Cards.Select(c => c.Key).SequenceEqual([Piece.Terminal]), "only another terminal is left");
        Check(Pieces.Kinds.All(a => Pieces.Kinds.All(b => a >= b || !kitty.Window(a).Frame.Intersects(kitty.Window(b).Frame))), "each found a free place");
        Screen("07-gallery-added");
        Native.SetForegroundWindow(editor.Bar!.Handle);
        Key(0x1B);
        if (editor.Gallery is not null) Press(editor.More!);
        Check(editor.Active && editor.Gallery is null, "Esc closes the gallery first");
        editor.Add(Piece.Terminal);
        Check(s.TerminalWindows.Count == 2 && kitty.Window(Piece.Terminal2).IsVisible);
        editor.Remove(Piece.Terminal);
        Check(s.TerminalWindows is [Piece.Terminal2] && s.Terminal);
        editor.End(true);
        Check(kitty.Terminals.Count == 2 && kitty.Window(Piece.Terminal2).IsVisible && !kitty.Window(Piece.Terminal).IsVisible, "done closes one terminal");
        editor.Begin();
        editor.Add(Piece.Terminal);
        editor.Remove(Piece.Terminal2);
        editor.End(false);
        Check(s.TerminalWindows is [Piece.Terminal2] && kitty.Window(Piece.Terminal2).IsVisible, "cancel keeps the terminals");

        foreach (var key in Pieces.Kinds) s.Show(key, start.Contains(key));
        s.TerminalWindows = [Piece.Terminal];
        kitty.EndTerminal(Piece.Terminal2);
        editor.ResetAll();
        Settings.Save();
        kitty.Apply();
        Wait(0.3);
        Same("as before");
        Placed(kitty);

        // With the animation, also when it is interrupted.
        editor.Fades = true;
        bool Solid(Piece key) => kitty.Window(key).Opacity == 1 && !kitty.Window(key).HasAnimatedProperties;
        editor.Begin();
        editor.Remove(Piece.Weather);
        Wait(0.6);
        Check(!kitty.Window(Piece.Weather).IsVisible && Solid(Piece.Weather), "fades away");
        editor.Add(Piece.Weather);
        Wait(0.6);
        Check(kitty.Window(Piece.Weather).IsVisible && Solid(Piece.Weather), "fades in");
        editor.Remove(Piece.Weather);
        editor.Add(Piece.Weather);
        Wait(0.6);
        Check(kitty.Window(Piece.Weather).IsVisible && Solid(Piece.Weather), "added again at once");
        editor.Remove(Piece.Focus);
        editor.End(false);
        Wait(0.6);
        Check(start.All(Solid), "cancel while one fades");
        Same("after the animations");
        editor.Fades = false;
        Under(kitty, 0, "after adding widgets");
    }

    private static void Pomodoro(Kitty kitty)
    {
        var view = kitty.Focus;
        List<bool> heard = [];
        var original = view.Finished;
        view.Finished = heard.Add;
        for (var i = 0; i < 3; i++) Check(new Rect(0, 0, view.ActualWidth, view.ActualHeight).Contains(view.Button(i)));
        var t = DateTime.UtcNow;
        view.Press(1, t);
        view.Update(t.AddSeconds(1505));
        Check(heard.SequenceEqual([true]) && view.Session is { Label: "Break", Running: true });
        view.Update(t.AddSeconds(1810));
        Check(heard.SequenceEqual([true, false]) && !view.Session.Running);
        for (var i = 0; i < 6; i++) view.Press(2, t);
        view.Press(0, t);
        Check(heard.Count == 2 && view.Session.Step == 0);
        view.Finished = original;
        Check(Chime.Bell([440], 0.1).Length > 1000);
        Chime.Play(true);
    }

    private static void SideDockOpens(Kitty kitty)
    {
        var dock = kitty.Dock;
        dock.Enable(false);
        var d = Displays.Primary;
        var t = DateTime.UtcNow;
        dock.Track(d, new(d.Frame.X + 1, d.Frame.MidY), t);
        Check(!dock.Visible);
        dock.Track(d, new(d.Frame.X + 1, d.Frame.MidY), t.AddSeconds(0.2));
        Check(dock.Visible && d.Work.Contains(dock.Window.Frame));
        dock.Track(d, new(dock.Window.Frame.MidX, dock.Window.Frame.Y + 85), t.AddSeconds(0.3));
        Wait(0.4);
        Screen("08-side-dock");
        // Putting an application in and taking it out, with a real pointer.
        void Again()
        {
            dock.Hide();
            var now = DateTime.UtcNow;
            SetCursorPos((int)d.Frame.X + 500, 5);
            dock.Track(d, new(d.Frame.X + 1, d.Frame.MidY), now);
            dock.Track(d, new(d.Frame.X + 1, d.Frame.MidY), now.AddSeconds(0.2));
            Wait(0.4);
        }
        var names = dock.Names;
        Say($"  side Dock: {string.Join(", ", names)}");
        Check(names.Count > 2 && names[0] == "파일 탐색기" && names[^1] == "다운로드");
        var spot = dock.Middle(1);
        if (At(spot) == dock.Window.Handle)
        {
            Click(spot, true);
            Check(Menu is { IsOpen: true } && Group(Menu.Items, "보조 Dock에서 제거") is not null, "a right click opens the menu of the application");
            Screen("08-side-dock-menu");
            Click(Pixel(Group(Menu!.Items, "보조 Dock에서 제거"), 60, 12));
            Check(dock.Names.SequenceEqual(names.Where((_, i) => i != 1)), $"taken out: {string.Join(", ", dock.Names)}");
            Check(dock.Visible && dock.Window.Frame.H == 76 + 52 * (dock.Names.Count - 1), "it shows the result");
            Screen("08-side-dock-removed");
            Again();
            Click(dock.Middle(0), true);
            Check(Menu!.Items.OfType<MenuItem>().Select(i => (string)i.Header).SequenceEqual(["열기", "앱 추가…"]), "File Explorer stays");
            Click(Pixel(Group(Menu.Items, "앱 추가…"), 60, 12));
            Wait(1);
        }
        else
        {
            Say($"  not checked: {ClassOf(At(spot))} covers the side Dock");
            dock.Choose();
        }
        var picker = AppPicker.Shown!;
        Check(picker is { IsVisible: true, Title: "보조 Dock에 앱 추가" });
        var before = dock.Names.Count;
        foreach (var row in picker.Rows.Where(r => !System.Windows.Automation.AutomationProperties.GetName(r).EndsWith("있음")).Take(2)) row.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(dock.Names.Count == before + 2 && Settings.Now.DockApps!.Count == before, $"two more: {string.Join(", ", dock.Names)}");
        // A Store app could not be chosen before.
        var store = Apps.Installed().Select(a => a.Item).FirstOrDefault(i => i.Contains('!') && !dock.Holds(i));
        if (store is not null)
        {
            dock.Add(store);
            Check(dock.Holds(store) && dock.Names[^2] == Apps.Name(store), $"Store app {store}");
        }
        var warned = 0;
        OnSheet = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { warned++; s.Close(); });
        foreach (var (_, item) in Apps.Installed().Where(a => !dock.Holds(a.Item)).Take(8).ToList()) if (warned == 0) dock.Add(item);
        OnSheet = null;
        Check(warned == 1 && dock.Names.Count == 8, $"six applications at most: {dock.Names.Count - 2}, {warned}");
        Screen("08-side-dock-picker");
        picker.Close();
        Again();
        Screen("08-side-dock-full");
        dock.Keep(null);
        Check(dock.Names.SequenceEqual(names) && Settings.Now.DockApps is null, "back to the first ones");
        t = DateTime.UtcNow.AddSeconds(3);
        dock.Track(d, new(d.Frame.MidX, d.Frame.MidY), t.AddSeconds(1.5));
        Check(!dock.Visible);
        dock.Enable(true);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint with, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);

    private static void AltSpace(bool shift = false)
    {
        keybd_event(0x12, 0, 0, 0);
        if (shift) keybd_event(0x10, 0, 0, 0);
        Key(0x20);
        if (shift) keybd_event(0x10, 0, 2, 0);
        keybd_event(0x12, 0, 2, 0);
        Wait(0.4);
    }

    /// <summary>Opens the search window with its keys over a real application and finds real files.</summary>
    private static void Searching(Kitty kitty, nint window)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string[] files = ["운영체제_과제3.pdf", "과제2_최종.txt", "조별과제_자료.zip"];
        var folder = Path.Combine(documents, "2학기 과제");
        string Switch() => (string)Group(kitty.MenuItems(), "위젯 관리").Items.OfType<MenuItem>().First(i => ((string)i.Header).StartsWith("검색")).Header;
        Directory.CreateDirectory(folder);
        foreach (var file in files) File.WriteAllText(Path.Combine(documents, file), "DeskKitty");
        try
        {
            Check(Switch() == "검색 (Alt + Space)", Switch());
            Native.SetForegroundWindow(window);
            Wait(0.3);
            AltSpace();
            var search = SearchWindow.Shown;
            var front = Native.GetForegroundWindow();
            Check(search is { IsVisible: true }, "Alt + Space opens the search window");
            if (search is null) return;
            // The setup page of Windows on build machines keeps the keyboard.
            var reached = front == search.Handle;
            Check(reached || ClassOf(front) == "Windows.UI.Core.CoreWindow", $"the search window has the keyboard, not {ClassOf(front)}");
            if (!reached) Say("  not checked: the setup page keeps the keyboard");
            void Type(string text)
            {
                if (!reached)
                {
                    search.Text = "";
                    search.Text = text;
                    return;
                }
                Chord(0x41);
                Write(text);
            }
            Check(Displays.Primary.Work.Contains(search.Frame.Inset(Bubble.Shade)), $"search window {search.Frame} in {Displays.Primary.Work}");
            Screen("26-search");

            // A new file is in the index of Windows after some seconds.
            var waited = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                Type("rhkwp");
                Wait(3, () => search.Answered);
            } while (search.Rows.Count < 4 && waited.Elapsed.TotalSeconds < 40);
            Say($"  files after {waited.Elapsed.TotalSeconds:0.0} s, index {!search.Alone}: {string.Join(", ", search.Rows)}");
            foreach (var word in new[] { "과제", "a", "runner", "Documents", "Notepad" })
            {
                var asking = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var all = FileSearch.Indexed(word);
                    Say($"  the index has {all.Count} for {word} in {asking.ElapsedMilliseconds} ms: {string.Join(", ", all.Take(3).Select(f => f.Path))}");
                }
                catch (Exception e) when (e is System.Data.OleDb.OleDbException or InvalidOperationException) { Say($"  no index: {e.Message}"); break; }
            }
            Check(search.Text == "rhkwp" && search.Switched == "과제", $"the other keyboard: {search.Text}, {search.Switched}");
            Check(files.All(f => search.Rows.Exists(r => r.Name == f)) && search.Rows.Exists(r => r.Target == folder && r.Details == "문서"), "the files and the folder are found");
            Wait(3, () => search.Drawn);
            Check(search.Drawn, "every row has an icon");
            Wait(0.3);
            Screen("27-search-files");
            if (reached)
            {
                Key(0x28);
                Check(search.Chosen == 1, "the arrow keys choose");
                Key(0x26);
                Key(0x26);
                Check(search.Chosen == search.Rows.Count - 1);

                // After the arrow keys the space bar is not a letter.
                Key(0x28);
                Key(0x28);
                Key(0x20);
                Wait(5, () => PreviewWindow.Now is { Ready: true });
                Check(PreviewWindow.Shown == search.Rows[1].Target && search.Text == "rhkwp", $"the space bar shows the chosen file, {PreviewWindow.Shown}, {search.Text}");
                Check(Native.GetForegroundWindow() == search.Handle, "the search window keeps the keyboard");
                Wait(0.3);
                Screen("27-search-preview");
                Key(0x28);
                Check(PreviewWindow.Shown == search.Rows[2].Target, "the preview follows the arrow keys");
                Key(0x1B);
                Check(PreviewWindow.Shown is null && SearchWindow.Shown == search, "Esc closes only the preview");
                Key(0x20);
                Check(PreviewWindow.Shown is not null);
                Key(0x20);
                Check(PreviewWindow.Shown is null && SearchWindow.Shown == search, "the space bar closes it again");
                Type("rhkwp");
                Key(0x20);
                Check(search.Text == "rhkwp " && PreviewWindow.Shown is null, $"a space after typing is a letter, {search.Text}");
                Type("rhkwp");
                Wait(5, () => search.Answered && search.Rows.Count > 3);
            }
            var spot = search.Middle(1);
            SetCursorPos(spot.X - 20, spot.Y);
            Wait(0.1);
            SetCursorPos(spot.X, spot.Y);
            Wait(0.3);
            if (reached || At(spot) == search.Handle) Check(search.Chosen == 1, "the pointer chooses");

            var app = Apps.Installed().Select(a => a.Name).First(n => n.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or ' ') && n.Length > 5);
            Type(app[..^1]);
            Wait(5, () => search.Rows.Count > 0 && search.Drawn);
            Wait(0.3);
            Check(search.Rows.Count > 0 && search.Rows[0].Name == app && search.Switched is null, $"the application {app}: {string.Join(", ", search.Rows)}");
            Screen("28-search-application");
            Type("deskkitty none");
            Wait(5, () => search.Answered);
            Check(search.Rows.Count == 0);
            Screen("29-search-nothing");
            if (!reached)
            {
                AltSpace();
                Check(SearchWindow.Shown is null, "the same keys close it");
                return;
            }
            Key(0x1B);
            Check(SearchWindow.Shown is null && Native.GetForegroundWindow() == window, $"Esc closes it and goes back to the application, foreground {ClassOf(Native.GetForegroundWindow())}");

            AltSpace();
            Check(SearchWindow.Shown is not null);
            AltSpace();
            Check(SearchWindow.Shown is null, "the same keys close it");
            AltSpace();
            Native.SetForegroundWindow(window);
            Wait(0.4);
            Check(SearchWindow.Shown is null, "another window closes it");

            AltSpace();
            Write("2학기 과제");
            Wait(5, () => SearchWindow.Shown is { Answered: true, Rows.Count: > 0 });
            Check(SearchWindow.Shown?.Rows is [{ Name: "2학기 과제" }], "one folder");
            Key(0x0D);
            Check(SearchWindow.Shown is null, "Enter closes it");
            nint opened = 0;
            Wait(15, () => (opened = Desk.Order().FirstOrDefault(h => ClassOf(h) == "CabinetWClass" && TitleOf(h).Contains("2학기 과제"))) != 0);
            Check(opened != 0, "Enter opens the folder");
            if (opened != 0) Native.PostMessageW(opened, 0x10, 0, 0);
            Wait(0.5);

            WinD();
            SearchWindow.Plain = true;
            AltSpace();
            Write("과제");
            Wait(5, () => SearchWindow.Shown is { Answered: true, Rows.Count: > 3, Drawn: true });
            Wait(0.5);
            Screen("30-search-look");
            SearchWindow.Plain = false;
            Key(0x1B);
            WinD();

            // Another application has the keys.
            Settings.Now.Search = false;
            kitty.Apply();
            AltSpace();
            Check(SearchWindow.Shown is null, "it can be switched off");
            Key(0x1B); // The menu that Windows opens then.
            Check(RegisterHotKey(0, 77, 1, 0x20));
            Settings.Now.Search = true;
            kitty.Apply();
            Check(Switch() == "검색 (Alt + Shift + Space)", Switch());
            AltSpace(true);
            Check(SearchWindow.Shown is not null, "the other keys open it");
            Key(0x1B);
            UnregisterHotKey(0, 77);
            Check(Switch() == "검색 (Alt + Space)", Switch());
            AltSpace();
            Check(SearchWindow.Shown is not null, "Alt + Space again");
            Key(0x1B);
            Check(SearchWindow.Shown is null);
        }
        finally
        {
            SearchWindow.Shown?.Close();
            foreach (var file in files) File.Delete(Path.Combine(documents, file));
            Directory.Delete(folder);
        }
    }

    // Preview

    private static BitmapSource Scene(int w, int h)
    {
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.PushTransform(new ScaleTransform(w / 1200.0, h / 800.0));
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x4b, 0x9f, 0xe6), Color.FromRgb(0xff, 0xdc, 0xae), 90), null, new(0, 0, 1200, 540));
            g.DrawEllipse(Paint.Brush(0xfff3d2), null, new(840, 400), 54, 54);
            g.DrawGeometry(Paint.Brush(0x6d86ad), null, Geometry.Parse("M0,470 L185,300 L335,430 L490,240 L710,470 L880,370 L1200,490 V560 H0 Z"));
            g.DrawGeometry(Paint.Brush(0x48658f), null, Geometry.Parse("M0,520 L255,410 L470,515 L740,450 L1200,528 V560 H0 Z"));
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xf0, 0xb9, 0x8a), Color.FromRgb(0x2f, 0x6f, 0xa8), 90), null, new(0, 524, 1200, 276));
            g.DrawGeometry(Paint.Brush(0x27563f), null, Geometry.Parse("M0,800 V665 Q300,595 610,708 T1200,680 V800 Z"));
        }
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    private static byte[] Jpeg(BitmapSource image, ushort turn = 1)
    {
        var about = new BitmapMetadata("jpg");
        about.SetQuery("/app1/ifd/{ushort=274}", turn);
        using var stream = new MemoryStream();
        new JpegBitmapEncoder { QualityLevel = 92, Frames = { BitmapFrame.Create(image, null, about, null) } }.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A real PDF file whose pages are pictures.</summary>
    private static byte[] Paper(int pages)
    {
        using var stream = new MemoryStream();
        var places = new List<long>();
        void Put(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s); stream.Write(b, 0, b.Length); }
        void Begin() { places.Add(stream.Position); Put($"{places.Count} 0 obj\n"); }
        Put("%PDF-1.4\n");
        Begin();
        Put("<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
        Begin();
        Put($"<</Type/Pages/Count {pages}/Kids[{string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{3 + 3 * i} 0 R"))}]>>\nendobj\n");
        string[] lines = ["1. 프로세스와 스레드의 차이를 설명하시오.", "", "프로세스는 독립된 주소 공간을 가지며, 스레드는 같은 프로세스의", "메모리를 함께 쓴다. 그래서 스레드 사이의 전환이 더 가볍다.", "",
            "2. 다음 스케줄링 방법을 비교하시오.", "", "· 선입 선처리: 먼저 온 작업부터 끝까지 처리한다.", "· 라운드 로빈: 정해진 시간만큼 돌아가며 처리한다.", "· 우선순위: 중요한 작업부터 처리한다."];
        for (var i = 0; i < pages; i++)
        {
            var visual = new DrawingVisual();
            using (var g = visual.RenderOpen())
            {
                g.DrawRectangle(Brushes.White, null, new(0, 0, 1190, 1684));
                g.Label(i == 0 ? "운영체제 과제 3" : $"{i + 1}쪽", 110, 160, 50, FontWeights.Bold, 0x111111);
                for (var n = 0; n < lines.Length; n++) g.Label(lines[n], 110, 280 + n * 56, 30, FontWeights.Normal, 0x333333);
            }
            var image = new RenderTargetBitmap(1190, 1684, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var picture = Jpeg(image);
            const string draw = "q 595 0 0 842 0 0 cm /P Do Q";
            Begin();
            Put($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]/Resources<</XObject<</P {places.Count + 2} 0 R>>>>/Contents {places.Count + 1} 0 R>>\nendobj\n");
            Begin();
            Put($"<</Length {draw.Length}>>\nstream\n{draw}\nendstream\nendobj\n");
            Begin();
            Put($"<</Type/XObject/Subtype/Image/Width 1190/Height 1684/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode/Length {picture.Length}>>\nstream\n");
            stream.Write(picture, 0, picture.Length);
            Put("\nendstream\nendobj\n");
        }
        var end = stream.Position;
        Put($"xref\n0 {places.Count + 1}\n0000000000 65535 f \n" + string.Concat(places.Select(p => $"{p:0000000000} 00000 n \n")) + $"trailer\n<</Size {places.Count + 1}/Root 1 0 R>>\nstartxref\n{end}\n%%EOF");
        return stream.ToArray();
    }

    private static string PreviewSamples()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "미리보기 견본")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "1 여행사진.jpg"), Jpeg(Scene(3000, 2000)));
        File.WriteAllBytes(Path.Combine(folder, "2 운영체제_과제3.pdf"), Paper(6));
        File.WriteAllText(Path.Combine(folder, "3 회의_메모.txt"), "12월 28일 회의\r\n\r\n- 발표 자료는 수요일까지 모으기\r\n- 표지 사진 고르기\r\n- 발표 순서 정하기\r\n\r\n다음 회의: 금요일 오후 3시\r\n");
        File.WriteAllText(Path.Combine(folder, "4 정렬.py"), string.Concat(Enumerable.Range(1, 60).Select(i => $"def step_{i}(numbers):\n    # {i}번째 단계\n    return sorted(numbers)[{i}:]\n\n")));
        File.WriteAllBytes(Path.Combine(folder, "5 프로젝트_자료.zip"), new byte[2_500_000]);
        Directory.CreateDirectory(Path.Combine(folder, "6 사진 모음"));
        return folder;
    }

    private static void PreviewReads()
    {
        var folder = PreviewSamples();
        string At(string start) => Directory.EnumerateFileSystemEntries(folder).First(f => Path.GetFileName(f).StartsWith(start));
        PreviewFile? Read(string path)
        {
            var clock = Stopwatch.StartNew();
            var file = System.Threading.Tasks.Task.Run(() => PreviewFile.Read(path, 900, 600, 700)).Result;
            Say($"  {Path.GetFileName(path)}: {file?.Kind}, {file?.Details}, {string.Join(" | ", file?.Facts ?? [])}, {clock.ElapsedMilliseconds} ms");
            return file;
        }
        try
        {
            using (var photo = Read(At("1"))) Check(photo is { Kind: PreviewKind.Picture, Picture: { PixelWidth: 900, PixelHeight: 600 } } && photo.Details.StartsWith("3000 × 2000 · "), $"photo {photo?.Picture?.PixelWidth} × {photo?.Picture?.PixelHeight}");
            using (var paper = Read(At("2")))
            {
                Check(paper is { Kind: PreviewKind.Pdf, Pdf.Pages: 6, Picture: { PixelWidth: 700, PixelHeight: > 980 and < 1000 } }, $"PDF {paper?.Pdf?.Pages}, {paper?.Picture?.PixelWidth} × {paper?.Picture?.PixelHeight}");
                File.Move(At("2"), Path.Combine(folder, "2 이름.pdf")); // Others can use the file meanwhile.
                Check(System.Threading.Tasks.Task.Run(() => paper!.Pdf!.Page(5, 300)).Result.PixelWidth == 300, "the last page after a new name");
            }
            using (var note = Read(At("3"))) Check(note is { Kind: PreviewKind.Text } && note.Text.StartsWith("12월 28일 회의\n"));
            using (var code = Read(At("4"))) Check(code is { Kind: PreviewKind.Code });
            using (var zip = Read(At("5"))) Check(zip is { Kind: PreviewKind.Other, Picture: not null, Facts: [_, "2.4MB", "방금 수정"] });
            using (var inside = Read(At("6"))) Check(inside is { Kind: PreviewKind.Other, Picture: not null, Facts: [_, "항목 0개", "방금 수정"] });
            // The camera was held on its side.
            var turned = Path.Combine(folder, "세로.jpg");
            File.WriteAllBytes(turned, Jpeg(Scene(1200, 800), 6));
            using (var photo = Read(turned)) Check(photo is { Picture: { PixelWidth: 400, PixelHeight: 600 } } && photo.Details.StartsWith("800 × 1200"), $"turned photo {photo?.Picture?.PixelWidth} × {photo?.Picture?.PixelHeight}");
            File.WriteAllBytes(turned, [1, 2, 3]);
            using (var broken = Read(turned)) Check(broken is { Kind: PreviewKind.Other, Facts.Count: 3 }, "a damaged photo shows its facts");
            var bad = Path.Combine(folder, "bad.pdf");
            File.WriteAllText(bad, "%PDF-1.4 nothing");
            using (var broken = Read(bad)) Check(broken is { Kind: PreviewKind.Other }, "a damaged PDF file too");
            var large = Path.Combine(folder, "large.txt");
            File.WriteAllText(large, new string('가', 50_000));
            using (var part = Read(large)) Check(part is { Kind: PreviewKind.Text } && part.Details.EndsWith("앞부분만 표시") && part.Text.All(c => c == '가'));
            Check(Read(Path.Combine(folder, "none.txt")) is null, "a file that is gone");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void PreviewExplorer(Kitty kitty)
    {
        var folder = PreviewSamples();
        nint window = 0;
        try
        {
            var first = Path.Combine(folder, "1 여행사진.jpg");
            kitty.Apply();
            Check(kitty.PreviewKeys.Held == "", $"no key is held at first: {kitty.PreviewKeys.Held}");
            using (Process.Start("explorer.exe", $"/select,\"{first}\"")) { }
            Wait(30, () => (window = Desk.Order().FirstOrDefault(h => ClassOf(h) == "CabinetWClass" && Native.IsWindowVisible(h) && TitleOf(h).Contains("미리보기 견본"))) != 0);
            Check(window != 0, "File Explorer opens");
            if (window == 0) return;
            Wait(1);
            Native.SetWindowPos(window, 0, 120, 60, 1050, 640, 0x40);
            Native.SetForegroundWindow(window);
            Wait(10, () => ExplorerView.List(Native.GetForegroundWindow()) != 0);
            var list = ExplorerView.List(Native.GetForegroundWindow());
            if (Native.GetForegroundWindow() != window)
            {
                Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} is in front of File Explorer");
                Direct(first);
                return;
            }
            var info = new Native.GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.GUITHREADINFO>() };
            Native.GetGUIThreadInfo(Native.GetWindowThreadProcessId(window, out _), ref info);
            var way = new List<string>();
            for (var h = info.hwndFocus; h != 0; h = Native.GetParent(h)) way.Add(ClassOf(h));
            Say($"  the keyboard is in {string.Join(" < ", way)}");
            Check(list != 0, "the list of files has the keyboard");
            Wait(3, () => ExplorerView.Selected(list) == first);
            var asked = Stopwatch.StartNew();
            var selected = ExplorerView.Selected(list);
            Say($"  selected {selected}, asked for {asked.ElapsedMilliseconds} ms, keys {kitty.PreviewKeys.Held}");
            foreach (var (name, ask) in new[] { ("own thread", ExplorerView.Ask(list)), ("pool", System.Threading.Tasks.Task.Run(() => ExplorerView.Selected(list))) })
            {
                Wait(5, () => ask.IsCompleted);
                Say($"  asked from its {name}: {(ask.IsCompleted ? ask.Exception?.Message ?? ask.Result ?? "nothing" : "no answer")}");
            }
            Wait(3, () => kitty.PreviewKeys.Held == "32");
            foreach (var note in PreviewKeys.Notes) Say("    " + note);
            Say($"    now {DateTime.Now:ss.fff}, front {Native.GetForegroundWindow():x}, list {ExplorerView.List(Native.GetForegroundWindow()):x}");
            PreviewKeys.Notes.Clear();
            Check(selected == first && kitty.PreviewKeys.Held == "32", "Explorer tells the selected file, and the space bar is held");
            if (Native.GetForegroundWindow() == window)
            {
                kitty.PreviewKeys.Miss();
                Check(kitty.PreviewKeys.Held == "", "no key is held for another window");
                Wait(4, () => kitty.PreviewKeys.Held == "32");
                Check(kitty.PreviewKeys.Held == "32" || Native.GetForegroundWindow() != window, "the space bar is held again without a call from Windows");
            }

            var clock = Stopwatch.StartNew();
            keybd_event(0x20, 0, 0, 0);
            keybd_event(0x20, 0, 2, 0);
            Wait(8, () => PreviewWindow.Now is { Ready: true });
            Say($"  the preview opened after {clock.ElapsedMilliseconds} ms, {PreviewWindow.Now?.Frame}");
            Check(PreviewWindow.Shown == first && PreviewWindow.Now is { Ready: true, File.Kind: PreviewKind.Picture }, $"the space bar shows the selected file: {PreviewWindow.Shown}");
            Check(Native.GetForegroundWindow() == window && ExplorerView.List(window) == list, "Explorer keeps the keyboard");
            Check(PreviewWindow.Now is { } placed && Displays.Primary.Work.Contains(placed.Frame.Inset(Bubble.Shade)), "it is on the screen");
            Wait(0.4);
            Screen("60-preview-photo");
            // Windows on ARM shows its first setup at any time. The preview closes then, as it should.
            bool Stolen()
            {
                var other = Native.GetForegroundWindow();
                if (other == window) return false;
                Native.GetWindowThreadProcessId(other, out var id);
                var process = "?";
                try { process = Process.GetProcessById((int)id).ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
                Say($"  {ClassOf(other)} of {process} came in front of File Explorer, preview {PreviewWindow.Shown ?? "closed"}");
                for (var i = 0; i < 10 && Native.GetForegroundWindow() != window; i++) { Native.SetForegroundWindow(window); Wait(1); }
                Wait(4, () => kitty.PreviewKeys.Held == "32");
                Key(0x20);
                Wait(4, () => PreviewWindow.Now is { Ready: true });
                return true;
            }
            void Next(string name, PreviewKind kind, string picture)
            {
                bool There() => PreviewWindow.Now is { Ready: true } p && Path.GetFileName(p.File!.Path).StartsWith(name);
                Stolen();
                for (var i = 0; i < 3 && !There(); i++)
                {
                    Key(0x28);
                    Wait(6, There);
                    if (There() || !Stolen()) break;
                }
                Check(PreviewWindow.Now is { Ready: true } now && Path.GetFileName(now.File!.Path).StartsWith(name) && now.File.Kind == kind, $"the arrow key goes on to {name}: {PreviewWindow.Shown}, {PreviewWindow.Now?.File?.Kind}");
                Wait(0.4);
                Screen(picture);
            }
            Key(0x24); // Home. Explorer has folders first.
            Wait(3, () => PreviewWindow.Now is { Ready: true } p && p.File!.Path.EndsWith("사진 모음"));
            Check(PreviewWindow.Shown?.EndsWith("사진 모음") == true, $"a folder: {PreviewWindow.Shown}");
            Screen("61-preview-folder");
            Next("1", PreviewKind.Picture, "61-preview-photo-again");
            Next("2", PreviewKind.Pdf, "62-preview-pdf");
            if (PreviewWindow.Now is { } paper)
            {
                var at = Middle(paper);
                SetCursorPos(at.X, at.Y);
                Wait(0.2);
                for (var i = 0; i < 8; i++)
                {
                    mouse_event(0x800, 0, 0, unchecked((uint)-120), 0);
                    Wait(0.05);
                }
                Wait(1);
                if (At(at) != paper.Handle) Say($"  not checked: {ClassOf(At(at))} covers the preview");
                else Check(paper.Scrolled > 500, $"the wheel scrolls the pages, {paper.Scrolled}");
                Screen("63-preview-pdf-scrolled");
            }
            Next("3", PreviewKind.Text, "64-preview-text");
            Next("4", PreviewKind.Code, "65-preview-code");
            if (PreviewWindow.Now is { } code)
            {
                mouse_event(0x800, 0, 0, unchecked((uint)-240), 0);
                Wait(0.4);
                if (At(Middle(code)) != code.Handle) Say($"  not checked: {ClassOf(At(Middle(code)))} covers the preview");
                else Check(code.Scrolled > 20, $"the wheel scrolls the text, {code.Scrolled}");
            }
            Next("5", PreviewKind.Other, "66-preview-zip");
            // Quickly through all files. Only the last one counts.
            Stolen();
            for (var i = 0; i < 4; i++) { keybd_event(0x26, 0, 0, 0); keybd_event(0x26, 0, 2, 0); Wait(0.05); }
            Wait(6, () => PreviewWindow.Now is { Ready: true } p && p.File!.Path == first);
            Check(PreviewWindow.Now is { Ready: true } quick && quick.File!.Path == first, $"quickly back to the first file: {PreviewWindow.Shown}");
            Key(0x20);
            Check(PreviewWindow.Shown is null && kitty.PreviewKeys.Held == "32", $"the space bar closes it, {kitty.PreviewKeys.Held}");
            Key(0x20);
            Wait(3, () => PreviewWindow.Shown == first);
            Check(PreviewWindow.Shown == first, $"the space bar opens it again, {PreviewWindow.Shown}");
            Key(0x1B);
            Check(PreviewWindow.Shown is null, "Esc closes it");

            // Writing a name.
            Key(0x71);
            Wait(4, () => kitty.PreviewKeys.Held == "");
            Wait(0.3);
            Check(kitty.PreviewKeys.Held == "", $"no key is held while a name is written, {kitty.PreviewKeys.Held}");
            Key(0x23);
            Key(0x20);
            Native.GetGUIThreadInfo(Native.GetWindowThreadProcessId(window, out _), ref info);
            var written = new System.Text.StringBuilder(200);
            ReadText(info.hwndFocus, 0xD, 200, written);
            Say($"  writing in {ClassOf(info.hwndFocus)}: “{written}”");
            Check(PreviewWindow.Shown is null && written.ToString().EndsWith(" "), "the space bar writes a space in a name");
            Key(0x1B);
            Wait(0.5);
            Check(File.Exists(first) && kitty.PreviewKeys.Held == "32", $"back in the list, {kitty.PreviewKeys.Held}");

            // Another window, and the switch in the menu.
            Key(0x20);
            Wait(3, () => PreviewWindow.Shown == first);
            if (PreviewWindow.Shown != first) Stolen();
            Check(PreviewWindow.Shown == first, $"open again after a name was written: {PreviewWindow.Shown}");
            WithApplication(_ => Check(PreviewWindow.Shown is null && kitty.PreviewKeys.Held == "", $"another application closes it, {kitty.PreviewKeys.Held}"));
            Native.SetForegroundWindow(window);
            Wait(5, () => kitty.PreviewKeys.Held == "32");
            Settings.Now.Preview = false;
            kitty.Apply();
            Key(0x20);
            Check(PreviewWindow.Shown is null && kitty.PreviewKeys.Held == "", "it can be switched off");
            Settings.Now.Preview = true;
            kitty.Apply();
            Key(0x20);
            Wait(4, () => PreviewWindow.Shown is not null);
            Check(PreviewWindow.Shown == first, "and on again");
            Key(0x20);

            // The desktop.
            WinD();
            Wait(1);
            Key(0x23);
            var icon = ExplorerView.List(Native.GetForegroundWindow()) is not 0 and var icons ? ExplorerView.Selected(icons) : null;
            Say($"  on the desktop: {icon}, keys {kitty.PreviewKeys.Held}, foreground {ClassOf(Native.GetForegroundWindow())}");
            if (icon is not null)
            {
                Key(0x20);
                Wait(4, () => PreviewWindow.Now is { Ready: true });
                Check(PreviewWindow.Shown == icon, $"an icon of the desktop: {PreviewWindow.Shown}");
                Screen("67-preview-desktop");
                Key(0x20);
            }
            WinD();
            Direct(first);
        }
        finally
        {
            PreviewWindow.Leave();
            foreach (var note in PreviewKeys.Notes) Say("    " + note);
            PreviewKeys.Notes.Clear();
            if (window != 0) Native.PostMessageW(window, 0x10, 0, 0);
            Wait(1);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>The window by itself, with its button.</summary>
    private static void Direct(string path)
    {
        string? opened = null;
        PreviewWindow.Show(path, Displays.Primary, double.MaxValue, p => opened = p);
        Wait(6, () => PreviewWindow.Now is { Ready: true });
        Check(PreviewWindow.Now is { Ready: true }, "the preview by itself");
        Wait(0.4);
        Screen("68-preview-alone");
        if (PreviewWindow.Now is { } now && At(now.Button) == now.Handle)
        {
            Click(now.Button);
            Check(opened == path && PreviewWindow.Shown is null, $"its button opens the file, {opened}");
        }
        PreviewWindow.Leave();
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] private static extern nint ReadText(nint h, uint message, nint most, System.Text.StringBuilder text);

    private static bool TaskbarShown => Native.IsWindowVisible(Taskbar.Bar);

    /// <summary>Uses the Dock with a real pointer beside a real application.</summary>
    private static void MainDockWorks(Kitty kitty, nint window)
    {
        var dock = kitty.MainDock;
        var before = (Taskbar.State, Displays.Primary.Work);
        var (icons, binShown) = (Icons, !DesktopBin.Hidden);
        var names = IconNames();
        Say($"  {icons} icons on the desktop, Recycle Bin shown {binShown}: {string.Join(", ", names)}");
        Check(!dock.Window.IsVisible && TaskbarShown, "the Dock starts switched off");
        SetCursorPos(900, 300);
        Settings.Now.TopBar = false; // It has its own checks.
        Settings.Now.BottomDock = true;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return dock.Visible && Displays.Primary.Work.Bottom < Displays.Primary.Frame.Bottom - 80; });
        Wait(1);
        var d = Displays.Primary;
        Say($"  taskbar {before.State} -> {Taskbar.State}, work {before.Work} -> {d.Work}, dock {dock.Window.Frame}");
        Check(!TaskbarShown && Taskbar.Away && File.Exists(Store.At("taskbar.json")), "the taskbar is away and its state is noted");
        Check(dock.Visible && Math.Abs(d.Work.Bottom - (d.Frame.Bottom - MainDock.Drop * dock.Scale)) <= 1 && Math.Abs(dock.Window.Frame.Bottom - d.Frame.Bottom) <= 1, "the widgets end above the Dock");
        Wait(5, () => !binShown || Icons == icons - 1);
        Check(DesktopBin.Hidden && Icons == (binShown ? icons - 1 : icons), $"the Recycle Bin is only in the Dock, {Icons} icons");
        var bin = names.Except(IconNames()).ToList();
        Say($"  put away: {string.Join(", ", bin)}");
        Check(bin.Count == (binShown ? 1 : 0), "only the Recycle Bin is put away");
        Placed(kitty);
        Say("  items: " + string.Join(", ", dock.Items.Where(i => i.Name.Length > 0).Select(i => i.Name + (i.Windows.Count > 0 ? $" ({i.Windows.Count})" : ""))));
        Check(dock.Items.Count(i => i.App?.Path == Apps.Explorer) == 1, "File Explorer is there once");
        Check(dock.Items[^1].Kind == MainDock.Kind.Bin && dock.Items[^2].Kind == MainDock.Kind.Downloads, "the downloads are beside the Recycle Bin from the start");
        foreach (var item in dock.Items.Where(i => i.Icon.Length > 0)) Check(DockArt.Tile(item.Icon) is not null, $"icon of {item.Name}");
        Screen("16-dock");
        var pins = Apps.Pinned();
        Say($"  on the taskbar: {string.Join(", ", pins.Select(Apps.Name))}");
        Check(pins.Count == 0 || dock.Items.Where(i => i.Kept).Select(i => i.Start).SequenceEqual(pins), "the Dock starts with the applications of the taskbar in the same order");
        Say($"  wallpaper {DockArt.Wallpaper}, glass {DockArt.Glass is not null}");
        OnWallpaper(dock, "25-dock-look");

        // A program with one window that the Dock does not keep.
        using var program = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "charmap.exe")) { UseShellExecute = true })!;
        var opening = System.Diagnostics.Stopwatch.StartNew();
        Wait(20, () => { program.Refresh(); return program.HasExited || program.MainWindowHandle != IntPtr.Zero; });
        Say($"  charmap: {opening.Elapsed.TotalSeconds:0.0} s, ended {program.HasExited}");
        Check(!program.HasExited && program.MainWindowHandle != IntPtr.Zero, "the test application opens");
        window = program.MainWindowHandle;
        Native.SetWindowPos(window, 0, 200, 200, 0, 0, 1 | 0x40);
        try
        {
            RedDot(dock, window);
            UseDock(kitty, dock, window);
            SeveralWindows(dock, window);
        }
        finally { program.Kill(); }
        DesktopShortcuts(kitty, dock);

        var picker = AppPicker.Open(new("Dock", dock.Holds, i => dock.Add(i), dock.Remove), d);
        Wait(1);
        Say($"  {picker.Count} installed applications");
        Check(picker.Count > 3 && picker.Rows.Count > 3);
        Screen("21-dock-applications");
        picker.Search.Text = "deskkitty-none";
        Check(picker.Rows.Count == 0);
        picker.Close();
        var sure = 0;
        OnSheet = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { sure++; Wait(0.3); Screen("22-dock-turn-off"); s.Close(); });
        Group(MainDock.Power(), "전원 끄기…").RaiseEvent(new(MenuItem.ClickEvent));
        Wait(1.5, () => sure > 0);
        OnSheet = null;
        Check(sure == 1, "turning the PC off asks first");
        Check(!dock.Corner.Window.IsVisible && Math.Abs(dock.Window.Frame.MidX - d.Frame.MidX) <= 1, "only the Dock, in the middle");
        Settings.Now.DockClock = true;
        Settings.Now.DockDownloads = false;
        kitty.Apply();
        Wait(0.6);
        DockCorner(dock);
        LightWallpaper(dock);
        SmallDock(kitty, dock);
        DownloadList(kitty, dock);
        FullDock(kitty, dock);
        HidesByItself(kitty, dock, before);
        Check(DesktopBin.Hidden != binShown && !File.Exists(Store.At(DesktopBin.File)), "the switch for the Recycle Bin is as before");
        var back = System.Diagnostics.Stopwatch.StartNew();
        // The number is not enough. Windows 11 has an icon about its picture, which left with the wallpaper of this check.
        Wait(5, () => !bin.Except(IconNames()).Any());
        Say($"  icons after {back.Elapsed.TotalSeconds:0.0} s: {string.Join(", ", IconNames())}");
        Check(!bin.Except(IconNames()).Any(), "the Recycle Bin is on the desktop again");
    }

    [DllImport("user32.dll")] private static extern nint SendMessageW(nint h, uint message, nint w, nint l);

    /// <summary>How many icons the desktop shows, from the list that Windows draws them with.</summary>
    private static int Icons => (int)SendMessageW(Native.FindWindowExW(Native.FindWindowExW(Desk.Host, 0, "SHELLDLL_DefView", null), 0, "SysListView32", null), 0x1004, 0, 0);

    [DllImport("kernel32.dll")] private static extern nint VirtualAllocEx(nint process, nint at, nint size, uint kind, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFreeEx(nint process, nint at, nint size, uint kind);
    [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(nint process, nint at, byte[] data, nint size, out nint done);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint at, byte[] data, nint size, out nint done);

    /// <summary>The names of the icons on the desktop. The list belongs to Explorer, so the text is read from there.</summary>
    private static List<string> IconNames()
    {
        var names = new List<string>();
        var icons = Native.FindWindowExW(Native.FindWindowExW(Desk.Host, 0, "SHELLDLL_DefView", null), 0, "SysListView32", null);
        Native.GetWindowThreadProcessId(icons, out var id);
        var process = Native.OpenProcess(0x38, false, id);
        if (process == 0) return names;
        var there = VirtualAllocEx(process, 0, 1024, 0x3000, 4);
        try
        {
            for (var i = 0; i < Icons; i++)
            {
                var item = new byte[88]; // LVITEMW: the text is right after the item.
                BitConverter.GetBytes((long)there + 128).CopyTo(item, 24);
                BitConverter.GetBytes(400).CopyTo(item, 32);
                WriteProcessMemory(process, there, item, item.Length, out _);
                var length = (int)SendMessageW(icons, 0x1073, i, there);
                var text = new byte[800];
                ReadProcessMemory(process, there + 128, text, text.Length, out _);
                names.Add(System.Text.Encoding.Unicode.GetString(text, 0, Math.Min(length, 400) * 2));
            }
        }
        finally
        {
            VirtualFreeEx(process, there, 0, 0x8000);
            Native.CloseHandle(process);
        }
        return names;
    }

    /// <summary>An application stays in the Dock after its shortcut on the desktop was deleted.</summary>
    private static void DesktopShortcuts(Kitty kitty, MainDock dock)
    {
        var name = "DeskKitty 확인 " + Guid.NewGuid().ToString("N")[..6];
        var link = Path.Combine(Shell.Desktop, name + ".url");
        bool There() => dock.Items.Count(i => i.Kept && i.Name == name) == 1;
        try
        {
            File.WriteAllText(link, "[InternetShortcut]\r\nURL=https://example.com/\r\n");
            dock.Add(link);
            dock.Add(link);
            Check(There() && Settings.Now.DockItems!.All(i => i != link), "the Dock has its own copy, once");

            // Preview 16 kept the shortcut on the desktop itself.
            Settings.Now.DockItems = [.. Settings.Now.DockItems!.Where(i => Apps.Name(i) != name), link];
            dock.Stop();
            kitty.Apply();
            File.Delete(link);
            kitty.Apply();
            Wait(0.5);
            Check(There() && Settings.Now.DockItems!.All(i => i != link), "it stays after the shortcut on the desktop is gone");
        }
        finally
        {
            File.Delete(link);
            Settings.Now.DockItems = null;
            kitty.Apply();
        }
        Wait(1);
    }

    /// <summary>The top bar with a real pointer, beside a real application.</summary>
    /// <summary>Every state of the icons in the top bar, large and in the real size, because the machine of the checks only has one of them.</summary>
    private static void Icons24()
    {
        var v = new DrawingVisual();
        using (var g = v.RenderOpen())
        {
            for (var row = 0; row < 4; row++)
            {
                var (dark, k) = (row % 2 == 1, row < 2 ? 4.0 : 1.0);
                var ink = dark ? Paint.White : Bubble.Ink;
                g.DrawRectangle(Paint.Brush(dark ? 0x1c2b45 : 0x8db5d2), null, new(0, row < 2 ? row * 130 : 260 + (row - 2) * 40, 1500, row < 2 ? 130 : 40));
                g.PushTransform(new MatrixTransform(k, 0, 0, k, 0, row < 2 ? row * 130 : 260 + (row - 2) * 40));
                double x = 22, y = row < 2 ? 16 : 20;
                foreach (var link in new[] { Link.Wireless, Link.None, Link.Wired }) { g.Network(link, x, y, 18, ink); x += 34; }
                foreach (var muted in new[] { false, true }) { g.Volume(muted, x, y, 18, ink); x += 34; }
                foreach (var (level, power) in new[] { (1.0, false), (0.6, false), (0.15, false), (0.15, true), (0.9, true) }) { g.Battery(x + 4, y, 26, level, power, ink); x += 38; }
                g.Switches(x, y, 18, ink);
                g.Pop();
            }
        }
        var picture = new RenderTargetBitmap(1500, 340, 96, 96, PixelFormats.Pbgra32);
        picture.Render(v);
        Save(picture, "80-bar-icons");
    }

    /// <summary>The Dock without the top bar while something fills the screen.</summary>
    private static void DockElsewhere(Kitty kitty, nint window)
    {
        var dock = kitty.MainDock;
        var before = Displays.Primary.Work;
        SetCursorPos(900, 300);
        (Settings.Now.TopBar, Settings.Now.BottomDock) = (false, true);
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return dock.Visible; });
        Check(dock.Visible && !dock.TopBar.Window.IsVisible, "only the Dock");
        Native.SetForegroundWindow(window);
        Wait(1);
        OverFullScreen(dock);
        (Settings.Now.TopBar, Settings.Now.BottomDock) = (true, false);
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work == before; });
        Check(!dock.Window.IsVisible && Displays.Primary.Work == before, $"everything is as before without the Dock, {Displays.Primary.Work}");
    }

    /// <summary>The top bar while something fills the screen, and on another wallpaper.</summary>
    private static void TopBarElsewhere(Kitty kitty, nint window)
    {
        var (dock, bar) = (kitty.MainDock, kitty.MainDock.TopBar);
        var before = Displays.Primary.Work;
        SetCursorPos(900, 300);
        Settings.Now.BottomDock = true;
        kitty.Apply();
        Wait(6, () => { kitty.CheckDisplays(); return bar.Window.IsVisible && Displays.Primary.Work.Y > Displays.Primary.Frame.Y + 20; });
        Wait(1);
        Check(bar.Window.IsVisible, "the bar is there");
        using var guest = new Tray(kitty.OpenTray); // An application with an icon.
        guest.Show(true);
        Native.SetForegroundWindow(window);
        Wait(1);
        var clock = bar.Parts.First(p => p.Kind == TopBar.Kind.Date).Area;
        var place = Pixel(bar, clock.X + clock.Width / 2, clock.Y + clock.Height / 2);
        if (At(place) != bar.Window.Handle || Native.GetForegroundWindow() != window)
            Say($"  not checked: {ClassOf(At(place))} covers the bar, {ClassOf(Native.GetForegroundWindow())} is in front");
        else
        {
            OverFullScreen(dock);
            Wait(2, () => bar.Window.IsVisible);
            Check(bar.Window.IsVisible, "the bar comes back after the video");
            BrightWallpaper(bar);

            // The same with the taskbar.
            Settings.Now.BottomDock = false;
            Settings.Now.TopBarAlone = true;
            kitty.Apply();
            Wait(5, () => { kitty.CheckDisplays(); return bar.Window.IsVisible && TaskbarShown && Displays.Primary.Work.Y == before.Y + TopBar.High; });
            Check(bar.Window.IsVisible && TaskbarShown, "the bar alone");
            SetCursorPos(900, 500);
            Native.SetForegroundWindow(window);
            Native.ShowWindow(window, 3);
            Wait(3, () => bar.Black && !bar.Lit);
            Native.GetWindowRect(window, out var r);
            Check(bar.Black && !bar.Lit && TaskbarShown && r.Top >= 16, $"the bar alone is a black strip above a maximized window too, {r.Top}-{r.Bottom}");
            SetCursorPos(900, 0);
            Wait(1, () => bar.Lit);
            Check(bar.Lit, "with its items for the pointer");
            // The strip comes below a pointer that is already there and does not move.
            Native.ShowWindow(window, 9);
            Wait(3, () => !bar.Black);
            Native.ShowWindow(window, 3);
            Wait(3, () => bar.Black);
            Wait(0.8);
            Check(bar.Black && bar.Lit, "also for one that was there before");
            SetCursorPos(900, 500);
            Wait(2, () => !bar.Lit);
            Check(!bar.Lit, "and without them when it leaves");
            Native.ShowWindow(window, 9);
            Wait(3, () => !bar.Black);
            Check(!bar.Black && bar.Lit, "it is clear again");
            Settings.Now.TopBarAlone = false;
        }
        Settings.Now.BottomDock = false;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work == before; });
        Check(!bar.Window.IsVisible && Displays.Primary.Work == before, $"everything is as before without the Dock, {Displays.Primary.Work}");
    }

    private static void TopBarWorks(Kitty kitty, nint window)
    {
        var (dock, bar) = (kitty.MainDock, kitty.MainDock.TopBar);
        var before = Displays.Primary.Work;
        Check(!bar.Window.IsVisible, "no top bar without the Dock");
        SetCursorPos(900, 300);
        Settings.Now.TopBarYield = false; // Here it has to stay. The other way has its own checks.
        Settings.Now.BottomDock = true;
        kitty.Apply();
        Wait(6, () => { kitty.CheckDisplays(); return bar.Window.IsVisible && Displays.Primary.Work.Y > Displays.Primary.Frame.Y + 20; });
        Wait(1);
        var d = Displays.Primary;
        var f = bar.Window.Frame;
        Say($"  work {before} -> {d.Work}, bar {f}");
        Check(bar.Window.IsVisible && f.X == d.Frame.X && f.Y == d.Frame.Y && f.W == d.Frame.W && f.H == TopBar.High, $"the bar is at the top, {f}");
        Check(Math.Abs(d.Work.Y - d.Frame.Y - TopBar.High) <= 1 && d.Work.Bottom < d.Frame.Bottom - 80, $"windows start below it, {d.Work}");
        Placed(kitty);
        foreach (var key in Pieces.All.Where(Settings.Now.Shows)) Check(kitty.Window(key).Frame.Y >= f.Bottom - 0.5, $"{key} is not under the bar");
        Native.SetForegroundWindow(window);
        Wait(1);
        void List() => Say("  bar: " + string.Join(", ", bar.Parts.Select(p => $"{p.Kind} {p.Area.X:0}-{p.Area.Right:0} “{p.Text}” {p.Name}")));
        List();
        TopBar.Part? Part(TopBar.Kind kind) => bar.Parts.FirstOrDefault(p => p.Kind == kind);
        Native.POINT Place(TopBar.Kind kind)
        {
            var area = Part(kind)!.Area;
            return Pixel(bar, area.X + area.Width / 2, area.Y + area.Height / 2);
        }
        void Press(TopBar.Kind kind) => Click(Place(kind));
        SetCursorPos(Place(TopBar.Kind.Date).X, Place(TopBar.Kind.Date).Y);
        Wait(0.5);
        if (At(Place(TopBar.Kind.Date)) != bar.Window.Handle || Native.GetForegroundWindow() != window)
        {
            Say($"  not checked: {ClassOf(At(Place(TopBar.Kind.Date)))} covers the bar, {ClassOf(Native.GetForegroundWindow())} is in front");
            Settings.Now.BottomDock = false;
            kitty.Apply();
            Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work == before; });
            Check(!bar.Window.IsVisible && Displays.Primary.Work == before, "everything is as before without the Dock");
            return;
        }
        SetCursorPos(900, 300);
        var row = bar.Parts.OrderBy(p => p.Area.X).ToList();
        Check(row.Select(p => p.Kind).SequenceEqual(row.Select(p => p.Kind).OrderBy(k => k)), "the order of the Mac");
        Check(row.Zip(row.Skip(1), (a, b) => Math.Abs(b.Area.X - a.Area.Right)).All(d => d < 0.1), "the same room between all items");
        Check(Part(TopBar.Kind.Date) is { } date && Math.Abs(date.Area.Right - f.W + 8) < 0.1 && Part(TopBar.Kind.Controls) is not null && Part(TopBar.Kind.Sound) is not null, "the clock is at the right end");
        for (var i = 0; i < bar.Parts.Count; i++)
            for (var j = 0; j < i; j++) Check(!Rect.Inflate(bar.Parts[i].Area, -0.1, 0).IntersectsWith(Rect.Inflate(bar.Parts[j].Area, -0.1, 0)), $"{bar.Parts[i].Kind} and {bar.Parts[j].Kind} apart");
        Screen("70-bar");
        Zoom(bar, "70-bar-close");
        WinD();
        Screen("70-desktop"); // Everything together, without the windows of the machine that runs this.
        WinD();

        // A maximized window ends at the bar, and glass keeps the text readable when one is moved below it.
        const int maximized = 3, restored = 9;
        Native.ShowWindow(window, maximized);
        Wait(1);
        Native.GetWindowRect(window, out var r);
        var line = (int)(TopBar.High * d.Scale);
        Check(r.Top <= line + 1 && r.Top >= line - 12, $"a maximized window starts below the bar, {r.Top}");
        Screen("71-bar-maximized");
        Native.ShowWindow(window, restored);
        Native.SetWindowPos(window, 0, 60, 4, 1000, 500, 0x40);
        Wait(1);
        Screen("72-bar-over-window");
        Zoom(bar, "72-bar-over-window-close");
        Native.SetWindowPos(window, 0, 500, 160, 900, 500, 0x40);
        Wait(0.6);

        // Every item has its own window.
        var panel = bar.Panel;
        Box Body() => panel.Body;
        void Opened(TopBar.Kind kind, ControlPanel.View view, params ControlPanel.Card[] cards)
        {
            Wait(2, () => panel.Window.IsVisible);
            Wait(0.5);
            Say($"  {view} {Body()}, glass {panel.Look.White:0.00}: {string.Join(", ", panel.Cards.Select(c => c.Card))}");
            Check(panel.Open && panel.Shown == view && panel.Window.IsVisible && panel.Cards.Select(c => c.Card).SequenceEqual(cards), $"the window of {kind}");
            Check(Math.Abs(Body().X - Math.Min(d.Frame.X + Part(kind)!.Area.X, d.Frame.Right - 16 - ControlPanel.Wide)) <= 1 && Math.Abs(Body().Y - d.Frame.Y - TopBar.High - 8) <= 1, $"it is below {kind}, {Body()}");
            Check(Native.GetForegroundWindow() == window, "the application keeps the keyboard");
        }
        Check(Part(TopBar.Kind.Network)?.Name.Contains("유선") != true, "no icon for a cable");
        Check(bar.Ink == Paint.White, "white text");
        Press(TopBar.Kind.Sound);
        Check(panel.Open);
        Wait(0.5);
        Key(0x1B);
        Check(!panel.Open, "Esc closes it");
        Wait(0.4);
        Check(!panel.Window.IsVisible, "it is gone after its motion");
        Press(TopBar.Kind.Controls);
        Check(panel.Open);
        Press(TopBar.Kind.Controls);
        Check(!panel.Open, "a second click closes it");
        Press(TopBar.Kind.Controls);
        Check(panel.Open);
        var (px, py, _, _) = d.ToPixels(new(d.Frame.MidX - 100, d.Frame.MidY, 1, 1));
        Click(new() { X = px, Y = py });
        Check(!panel.Open, "a click beside it closes it");
        for (var i = 1; i <= 4; i++)
        {
            Native.SetForegroundWindow(window);
            Wait(0.3);
            Press(TopBar.Kind.Controls);
            Check(panel.Open, $"it opens before tap {i}");
            SetCursorPos(px, py);
            Wait(0.15 + i * 0.01);
            // Down and up at once, as from a touchpad.
            mouse_event(2, 0, 0, 0, 0);
            mouse_event(4, 0, 0, 0, 0);
            Wait(0.6);
            Check(!panel.Open, $"tap {i} beside it closes it");
        }
        Native.SetForegroundWindow(window);
        Wait(0.5);

        // With everything a laptop has.
        Icons24();
        SystemStatus.Laptop = true;
        Music.Example = new("고양이의 낮잠", "창가의 밴드", true, true, true, Cover());
        Wait(8, () => Part(TopBar.Kind.Battery) is not null);
        Check(Part(TopBar.Kind.Battery)?.Name.Contains("82%") == true, "the battery is in the bar");
        List();
        Zoom(bar, "74-bar-laptop-close");
        Press(TopBar.Kind.Network);
        Opened(TopBar.Kind.Network, ControlPanel.View.Network, ControlPanel.Card.Network, ControlPanel.Card.Networks, ControlPanel.Card.NetworkSettings);
        Screen("74-bar-wifi");
        // The pointer alone goes on to the next one.
        foreach (var (kind, view, name, cards) in new[]
        {
            (TopBar.Kind.Sound, ControlPanel.View.Sound, "74-bar-sound", new[] { ControlPanel.Card.Sound, ControlPanel.Card.SoundSettings }),
            (TopBar.Kind.Battery, ControlPanel.View.Battery, "74-bar-battery", [ControlPanel.Card.Battery, ControlPanel.Card.BatterySettings]),
            (TopBar.Kind.Controls, ControlPanel.View.All, "75-bar-controls", [ControlPanel.Card.Network, ControlPanel.Card.Music, ControlPanel.Card.Bluetooth, ControlPanel.Card.Battery, ControlPanel.Card.Calculator, ControlPanel.Card.Microphone,
                ControlPanel.Card.Dark, ControlPanel.Card.Capture, ControlPanel.Card.Timer, ControlPanel.Card.Brightness, ControlPanel.Card.Sound, ControlPanel.Card.Quick]),
        })
        {
            SetCursorPos(Place(kind).X, Place(kind).Y);
            Wait(1);
            Opened(kind, view, cards);
            Screen(name);
        }
        Click(panel.At(ControlPanel.Card.Sound, 0.8));
        Check(panel.Open && Math.Abs((panel.Sound ?? 0) - 0.8) < 0.03, $"the slider follows the pointer, {panel.Sound}");
        Screen("75-bar-controls-knob");
        mouse_event(0x800, 0, 0, 120, 0);
        Wait(0.4);
        Check(Math.Abs((panel.Sound ?? 0) - 0.84) < 0.03, $"the wheel changes it too, {panel.Sound}");
        const ControlPanel.Card tooth = ControlPanel.Card.Bluetooth;
        Check(panel.About(tooth) == "내 이어폰", $"the connected device is named, {panel.About(tooth)}");
        void Toggle() { Click(Pixel(panel, panel.Toggle.X, panel.Toggle.Y)); Wait(0.4); }
        Toggle();
        Check(panel.About(tooth) == "다시 누르면 끔" && Bluetooth.On == true, "a connected device is not cut off by one click");
        Toggle();
        Check(panel.Open && panel.About(tooth) == "꺼짐" && Bluetooth.On == false, "the second click switches Bluetooth off");
        Screen("75-bar-controls-bluetooth-off");
        Toggle();
        Check(Bluetooth.On == true, "one click switches it on again");
        Wait(3, () => panel.About(tooth) == "내 이어폰");
        Check(panel.About(tooth) == "내 이어폰", "the device comes back");
        RoundButtons(kitty, panel);
        Key(0x1B);
        SystemStatus.Laptop = false;
        Wait(0.6);
        RealMusic(panel, () => Press(TopBar.Kind.Controls));
        CaptureAndCalculator(panel, window, () => Press(TopBar.Kind.Controls));
        var real = Stopwatch.StartNew();
        Say($"  Bluetooth of this machine {(Bluetooth.On is { } radio ? radio.ToString() : "none")}, {Bluetooth.Connected.Count} devices, {real.ElapsedMilliseconds} ms");

        real.Restart();
        Say($"  microphones of this machine {(Microphone.Off is { } hears ? hears ? "off" : "on" : "none")}, {real.ElapsedMilliseconds} ms");
        if (Microphone.Off == false)
        {
            Check(Microphone.Set(true) == true && Microphone.Off == true && Microphone.Set(false) == false, "the real microphones go off and on");
        }

        // The clock opens the month, and the same click closes it.
        Wait(0.5);
        Press(TopBar.Kind.Date);
        Opened(TopBar.Kind.Date, ControlPanel.View.Date, ControlPanel.Card.Month, ControlPanel.Card.Notices);
        Screen("76-bar-month");
        var month = panel.Month;
        Click(Pixel(panel, panel.Next.X, panel.Next.Y));
        Wait(0.3);
        Check(panel.Open && panel.Month == month.AddMonths(1), "the arrow shows the next month");
        Screen("76-bar-month-next");
        Press(TopBar.Kind.Date);
        Check(!panel.Open, "a second click on the clock closes the month");
        Wait(0.5);
        Check(!panel.Window.IsVisible, "and it is gone");
        Press(TopBar.Kind.Date);
        Check(panel.Open && panel.Month == month, "it opens again with this month");
        Key(0x1B);
        Wait(0.5);

        // Windows itself opens these. They look different on every version, so it is only told what came.
        void Opens(string what, Action act)
        {
            act();
            Wait(2.5);
            var now = Native.GetForegroundWindow();
            Say($"  {what}: {ClassOf(now)} “{TitleOf(now)}”");
            Key(0x1B);
            Wait(0.8);
            Native.SetForegroundWindow(window);
            Wait(0.6);
        }
        Opens("the notices", () =>
        {
            Press(TopBar.Kind.Date);
            Wait(0.5);
            var notices = panel.Cards[^1].Area;
            Click(Pixel(panel, notices.X + notices.Width / 2, notices.Y + notices.Height / 2));
        });
        Opens("quick settings", () =>
        {
            Press(TopBar.Kind.Controls);
            var quick = panel.Cards[^1].Area;
            Click(Pixel(panel, quick.X + quick.Width / 2, quick.Y + quick.Height / 2));
            Wait(1.5);
            Screen("76-bar-quick-settings");
        });
        // The cat opens the menu of DeskKitty right below it, and the same click closes it.
        Press(TopBar.Kind.Kitty);
        Wait(1);
        Check(Menu is { IsOpen: true } own && Group(own.Items, "위젯 편집…") is not null, "the cat opens the menu of DeskKitty");
        Screen("76-bar-kitty");
        Click(Place(TopBar.Kind.Kitty));
        Wait(0.8);
        Check(Menu is not { IsOpen: true }, "a second click on the cat closes it");
        Click(Place(TopBar.Kind.Kitty), true);
        Wait(1);
        Check(Menu is { IsOpen: true }, "a right click opens it too");
        if (Menu is { } kittys) kittys.IsOpen = false;
        Wait(0.4);
        Native.SetForegroundWindow(window);
        Wait(0.6);
        Check(kitty.Tray is { There: false }, "the other cat is not behind the arrow");
        kitty.Tray!.Tell("검사", "알림 검사", () => { });
        Check(kitty.Tray.There, "a message brings it for a moment");
        kitty.Tray.Settle();
        Check(!kitty.Tray.There, "and it goes again");
        using var guest = new Tray(kitty.OpenTray); // An application with an icon.
        guest.Show(true);
        Wait(1);
        Say($"  hidden icons known {HiddenIcons.Known}, {ClassOf(HiddenIcons.Window)}");
        if (Part(TopBar.Kind.Hidden) is not null)
        {
            Native.ShowWindow(window, 3);
            Wait(1);
            Native.GetWindowRect(window, out var large);
            var (free, place, moved) = (Displays.Primary.Work, dock.Window.Frame, "");
            var clock = Stopwatch.StartNew();
            var learned = HiddenIcons.Learned || ClassOf(HiddenIcons.Window) == "NotifyIconOverflowWindow";
            Say($"  the arrow was found before the first click {learned}");
            var steady = Steady(window);
            Press(TopBar.Kind.Hidden);
            bool Becomes(double seconds, bool shown)
            {
                Wait(seconds, () =>
                {
                    Native.GetWindowRect(window, out var r);
                    if (Displays.Primary.Work != free || dock.Window.Frame != place || !r.Equals(large)) moved = $"{Displays.Primary.Work} {dock.Window.Frame} {r.Top}-{r.Bottom}";
                    return HiddenIcons.Open == shown;
                });
                return HiddenIcons.Open == shown;
            }
            var opened = Becomes(6, true);
            var after = clock.ElapsedMilliseconds;
            Wait(1);
            var icons = HiddenIcons.Window;
            Native.GetWindowRect(icons, out var at);
            Say($"  hidden icons open {opened} after {after} ms, {at.Left},{at.Top}-{at.Right},{at.Bottom}, in front {ClassOf(Native.GetForegroundWindow())}, item {Part(TopBar.Kind.Hidden) is not null}");
            Screen("77-bar-hidden-icons");
            Check(opened && at.Top + (HiddenIcons.Glass?.Icons?.Y ?? 0) >= line && at.Bottom < d.Frame.Bottom * d.Scale / 2, "the hidden icons are below the bar");
            if (HiddenIcons.Glass is { On: true, Icons: { } shown } cover)
            {
                var (gx, gy, gw, gh) = d.ToPixels(cover.Window.Frame.Inset(Bubble.Shade));
                Say($"  glass over them {gx},{gy} {gw}x{gh}, white {cover.Look.White:0.00}, {shown.Columns}x{shown.Rows} icons, box {shown.X},{shown.Y} {shown.W}x{shown.H}");
                Check(Native.GetWindow(icons, 3) == cover.Window.Handle, $"the glass is right above their window, {ClassOf(Native.GetWindow(icons, 3))}");
                Check(gx <= at.Left + shown.X && gy <= at.Top + shown.Y && gx + gw >= at.Left + shown.X + shown.W && gy + gh >= at.Top + shown.Y + shown.H, "and covers all of it");
                var (ix, iy) = shown.Place(0, 0);
                var first = new Native.POINT { X = (int)(at.Left + shown.X + ix + shown.Cell / 2), Y = (int)(at.Top + shown.Y + iy + shown.Cell / 2) };
                Check(Native.GetAncestor(Native.WindowFromPoint(first), 2) == icons, $"clicks reach their window, {ClassOf(Native.WindowFromPoint(first))}");
                SetCursorPos(first.X, first.Y);
                Wait(1);
                Screen("78-bar-hidden-icon-below-pointer");
                Check(Native.GetWindow(icons, 3) == cover.Window.Handle && HiddenIcons.Open, "it stays so with the pointer on an icon");
            }
            else Check(false, "there is glass over the hidden icons");
            Check(!TaskbarShown && (Taskbar.State & 1) != 0, "the taskbar is still away");
            var jumps = steady();
            if (learned) Check(jumps == "", $"a maximized window stays as it is with the first click, {jumps}");
            else Say($"  the first click has to find the arrow: {jumps}");
            Check(moved == "", $"nothing moves meanwhile, {free} {place} {large.Top}-{large.Bottom}, then {moved}");
            if (opened && Part(TopBar.Kind.Hidden) is not null)
            {
                steady = Steady(window);
                Press(TopBar.Kind.Hidden);
                Check(Becomes(3, false), "another click closes them");
                Wait(1, () => !HiddenIcons.Glass!.Window.IsVisible);
                Check(!HiddenIcons.Glass!.Window.IsVisible, "the glass goes with them");
                Wait(0.5);
                Press(TopBar.Kind.Hidden);
                Check(Becomes(6, true), "they open again");
                Wait(0.6);
                jumps = steady();
                Check(jumps == "", $"a maximized window stays as it is when they close and open, {jumps}");
                Say($"  another window in front {Native.SetForegroundWindow(window)}, {ClassOf(Native.GetForegroundWindow())}");
                Check(Becomes(3, false), $"another window in front closes them, {ClassOf(Native.GetForegroundWindow())}");
                Wait(0.5);
                Check(!TaskbarShown && bar.Window.IsVisible, "the bar is still there");
                Native.ShowWindow(window, 6);
                Wait(0.8);
                Press(TopBar.Kind.Hidden);
                var again = Becomes(6, true);
                bool There() => HiddenIcons.Glass is { On: true, Icons: not null } && Native.GetWindowRect(HiddenIcons.Window, out var r) && r.Top > 0;
                Wait(2, There);
                if (again && There())
                {
                    Wait(0.5);
                    Screen("79-bar-hidden-icons-desktop");
                    // The newest icon is the first one in Windows 11 and the last one in Windows 10.
                    var all = HiddenIcons.Glass!.Icons!;
                    var last = ClassOf(HiddenIcons.Window) == "NotifyIconOverflowWindow";
                    var (cx, cy) = last ? all.Place(all.Columns - 1, all.Rows - 1) : all.Place(0, 0);
                    Native.GetWindowRect(HiddenIcons.Window, out var there);
                    Click(new() { X = (int)(there.Left + all.X + cx + all.Cell / 2), Y = (int)(there.Top + all.Y + cy + all.Cell / 2) }, true);
                    Wait(3, () => Menu is { IsOpen: true });
                    Wait(0.4);
                    Check(Menu is { IsOpen: true }, "a right click on an icon below the glass opens its menu");
                    Screen("79-bar-hidden-icons-menu");
                    if (Menu is { } its) its.IsOpen = false;
                    Native.ShowWindow(window, 9);
                    Native.SetForegroundWindow(window);
                    Check(Becomes(3, false), "and they close afterwards");
                }
                else Check(false, "they open once more");
            }
            Native.ShowWindow(window, 9);
            Wait(0.5);
        }
        Native.SetForegroundWindow(window);
        Wait(0.5);
        if (Part(TopBar.Kind.Letters) is { } letters)
        {
            // A Korean keyboard for the test application.
            Native.PostMessageW(window, 0x50, 0, LoadKeyboardLayoutW("00000412", 1));
            Wait(3);
            var first = bar.Letters;
            if (first is "한" or "A")
            {
                Press(TopBar.Kind.Letters);
                Wait(3, () => bar.Letters != first);
            }
            Say($"  letters “{letters.Text}”, with a Korean keyboard “{first}”, after a click “{bar.Letters}”");
            Zoom(bar, "78-bar-letters");
        }
        else Say("  this window does not tell its language");

        Fine(kitty, () => Press(TopBar.Kind.Controls), window);

        // Its switch.
        Settings.Now.TopBar = false;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work.Y == before.Y; });
        Check(!bar.Window.IsVisible && Displays.Primary.Work.Y == before.Y, $"without the bar the space is free again, {Displays.Primary.Work}");
        Settings.Now.TopBar = true;
        Settings.Now.BottomDock = false;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work == before; });
        Check(!bar.Window.IsVisible && Displays.Primary.Work == before, $"everything is as before without the Dock, {Displays.Primary.Work}");
        Check(kitty.Tray.There, "without the bar the cat is in the taskbar");
        Alone(kitty, bar, before, () => Press(TopBar.Kind.Controls), window);
        Settings.Now.TopBarYield = true;
    }

    /// <summary>The top bar with the taskbar of Windows.</summary>
    private static void Alone(Kitty kitty, TopBar bar, Box before, Action press, nint window)
    {
        bool Placed(bool on) => bar.Window.IsVisible == on && Displays.Primary.Work.Y == before.Y + (on ? TopBar.High : 0) && Displays.Primary.Work.Bottom == before.Bottom;
        void Apply(Action edit, Func<bool> done)
        {
            edit();
            kitty.Apply();
            Wait(5, () => { kitty.CheckDisplays(); return done(); });
        }
        Apply(() => MainDock.BarOn = true, () => Placed(true));
        Check(Settings.Now is { TopBarAlone: true, BottomDock: false } && Placed(true) && TaskbarShown && !kitty.MainDock.Window.IsVisible, $"the bar alone, with the taskbar, {Displays.Primary.Work}");
        Check(kitty.Tray is { There: false }, "one cat with the bar alone");
        Native.SetForegroundWindow(window);
        Wait(4);
        Check(bar.Parts.Any(p => p.Kind == TopBar.Kind.Kitty) && bar.Parts.All(p => p.Kind != TopBar.Kind.Hidden), $"the arrow is only in the taskbar: {string.Join(", ", bar.Parts.Select(p => p.Kind))}");
        press();
        Wait(1.2);
        Check(bar.Panel.Open && bar.Panel.Window.IsVisible, "its windows open");
        Screen("79-bar-alone");
        Key(0x1B);
        Wait(0.6);
        kitty.Apply();
        Wait(1);
        Check(Placed(true), "it stays where it is after another setting");
        // Over a window that fills the screen.
        using (var player = Film())
        {
            try
            {
                var film = FilmWindow();
                Native.SetForegroundWindow(film);
                Wait(1);
                if (Native.GetForegroundWindow() != film) Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} is in front of the video");
                else
                {
                    Wait(3, () => !bar.Window.IsVisible);
                    Check(!bar.Window.IsVisible, "no bar over a video");
                }
            }
            finally { player.KillAll(); }
        }
        Wait(3, () => bar.Window.IsVisible);
        Check(bar.Window.IsVisible, "it comes back");
        Apply(() => Settings.Now.BottomDock = true, () => bar.Window.IsVisible && kitty.MainDock.Visible && !TaskbarShown);
        Check(bar.Window.IsVisible && kitty.MainDock.Visible && !TaskbarShown, "the Dock comes under it");
        Apply(() => Settings.Now.BottomDock = false, () => Placed(true) && TaskbarShown);
        Check(Placed(true) && TaskbarShown && !kitty.MainDock.Window.IsVisible, $"without the Dock the bar stays, {Displays.Primary.Work}");
        Apply(() => MainDock.BarOn = false, () => Placed(false));
        Check(Placed(false) && TaskbarShown && Settings.Now.TopBar, $"everything is as before without the bar, {Displays.Primary.Work}");
        Check(kitty.Tray is { There: true }, "the cat is back in the taskbar");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public ushort Spec, Driver, Size, Extra;
        public uint Fields;
        public int X, Y;
        public uint Turn, Fixed;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels;
        public uint Bits, Wide, High, Flags, Hertz, A, B, C, D, E, F, G, H;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string? device, int number, ref DEVMODE mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsW(ref DEVMODE mode, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsW(nint none, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool Magnify(uint what, int steps, nint none, uint how);

    /// <summary>The control center on a screen with 200 percent, as fine as the one of a MacBook.</summary>
    private static void Fine(Kitty kitty, Action press, nint window)
    {
        const uint magnification = 0x9F;
        var best = new DEVMODE();
        for (var i = 0; ; i++)
        {
            var mode = new DEVMODE { Size = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (!EnumDisplaySettingsW(null, i, ref mode)) break;
            if (mode.Wide <= 3000 && mode.High <= 1900 && mode.Wide * mode.High > best.Wide * best.High) best = mode;
        }
        var changed = best.Wide > 1920 ? ChangeDisplaySettingsW(ref best, 0) : -9;
        Wait(2);
        var asked = Magnify(magnification, 4, 0, 1);
        Wait(10, () => { kitty.CheckDisplays(); return Displays.Primary.Scale > 1.9; });
        Wait(3);
        Say($"  finer screen {best.Wide}x{best.High} ({changed}), 200 percent {asked}: now {Displays.Primary.Frame}, {Displays.Primary.Scale:0%}");
        if (Displays.Primary.Scale > 1.4)
        {
            Native.SetForegroundWindow(window);
            Icons24();
            SystemStatus.Laptop = true;
            Music.Example = new("고양이의 낮잠", "창가의 밴드", true, true, true, Cover());
            Wait(4);
            WinD();
            press();
            Wait(1.5);
            SetCursorPos(300, 900);
            Wait(0.5);
            var panel = kitty.MainDock.TopBar.Panel;
            Check(panel.Open && Math.Abs(panel.Body.W - ControlPanel.Wide) < 1, $"the control center opens on a fine screen, {panel.Body}");
            Under(kitty, panel.Window.Handle, "control center on the desktop");
            Under(kitty, kitty.MainDock.Window.Handle, "Dock on the desktop");
            Screen("80-fine-controls");
            Key(0x1B);
            Wait(0.6);
            Screen("80-fine-desktop");
            WinD();
            SystemStatus.Laptop = false;
        }
        else Say("  not checked: the screen of this machine cannot be finer");
        Magnify(magnification, 0, 0, 1);
        ChangeDisplaySettingsW(0, 0);
        Wait(10, () => { kitty.CheckDisplays(); return Displays.Primary.Scale < 1.1; });
        Wait(3);
        Native.SetForegroundWindow(window);
    }

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int SeenArea(nint hwnd, int attribute, out Native.RECT area, int size);

    /// <summary>
    /// The black strip and a maximized window meet on the same line of pixels at each scale of the screen. The window stays
    /// maximized while the scale changes, as for somebody who changes it in the settings.
    /// </summary>
    private static void StripOnScales(Kitty kitty)
    {
        const uint magnification = 0x9F;
        var bar = kitty.MainDock.TopBar;
        var before = Displays.Primary.Work;
        SetCursorPos(900, 500);
        Settings.Now.BottomDock = true;
        kitty.Apply();
        Wait(6, () => { kitty.CheckDisplays(); return bar.Window.IsVisible && Displays.Primary.Work.Y > Displays.Primary.Frame.Y + 20; });
        var white = new Window { Title = "DeskKitty-White", Background = Brushes.White, Width = 700, Height = 400, Left = 200, Top = 150 };
        try
        {
            white.Show();
            white.Activate();
            var window = new System.Windows.Interop.WindowInteropHelper(white).Handle;
            Native.SetForegroundWindow(window);
            Wait(1);
            white.WindowState = WindowState.Maximized;
            Wait(1);
            foreach (var step in new[] { 0, 1, 2, 3, 0 })
            {
                var scale = 1 + step / 4.0;
                Magnify(magnification, step, 0, 1);
                Wait(10, () => { kitty.CheckDisplays(); return Math.Abs(Displays.Primary.Scale - scale) < 0.01; });
                Wait(2.5);
                var d = Displays.Primary;
                if (Math.Abs(d.Scale - scale) > 0.01) { Say($"  not checked: {scale:0%}, this machine has {d.Scale:0%}"); continue; }
                var (x, y, w, h) = d.ToPixels(d.Frame);
                SetCursorPos(x + w / 2, y + h / 2);
                if (Native.GetForegroundWindow() != window) Native.SetForegroundWindow(window);
                Wait(3, () => bar.Black && !bar.Lit);
                Wait(0.6);
                if (Native.GetForegroundWindow() != window || At(new() { X = x + w / 2, Y = y + h / 2 }) != window)
                {
                    Say($"  not checked: {scale:0%}, {ClassOf(Native.GetForegroundWindow())} is in front");
                    continue;
                }
                var tall = (int)Box.Round(TopBar.High * scale);
                Native.GetWindowRect(bar.Window.Handle, out var strip);
                SeenArea(window, 9, out var seen, Marshal.SizeOf<Native.RECT>());
                var lines = new[] { x + 2, x + w / 4, x + w / 2, x + w * 3 / 4, x + w - 3 }.Select(at =>
                {
                    if (Shot.Read(at, y, 1, tall + 12) is not { } bits) return -1;
                    var line = 0;
                    while (line < tall + 12 && Math.Max(bits[line * 4], Math.Max(bits[line * 4 + 1], bits[line * 4 + 2])) < 8) line++;
                    return line;
                }).ToList();
                Say($"  {scale:0%}: strip {strip.Left},{strip.Top}-{strip.Right},{strip.Bottom}, window from {seen.Top} to {seen.Bottom} of {h}, black lines {string.Join(" ", lines)}, free from {d.Work.Y * scale:0.##}");
                Check(bar.Black && !bar.Lit, $"{scale:0%}: the strip is empty");
                Check(strip.Top == y && strip.Bottom == y + tall && strip.Left == x && strip.Right == x + w, $"{scale:0%}: the strip has the height of {tall} pixels and the width of the screen");
                Check(seen.Top == strip.Bottom, $"{scale:0%}: the window begins where the strip ends, {seen.Top}");
                Check(lines.All(line => line == tall), $"{scale:0%}: nothing is seen between them, {string.Join(" ", lines)}");
                Screen($"58-strip-{100 * scale:0}-empty");
                SetCursorPos(x + w / 4, y);
                Wait(1, () => bar.Lit);
                Wait(0.5);
                Check(bar.Lit, $"{scale:0%}: the pointer brings the items");
                var right = bar.Parts.Max(p => p.Area.Right) * scale;
                Check(right <= w && right > w - 16 * scale, $"{scale:0%}: the clock is at the right end, {right:0}");
                Screen($"58-strip-{100 * scale:0}");
                SeenArea(window, 9, out var still, Marshal.SizeOf<Native.RECT>());
                Check(still.Equals(seen), $"{scale:0%}: the window does not move");
                SetCursorPos(x + w / 2, y + h / 2);
                Wait(1, () => !bar.Lit);
            }
        }
        finally
        {
            Magnify(magnification, 0, 0, 1);
            white.Close();
        }
        Wait(10, () => { kitty.CheckDisplays(); return Displays.Primary.Scale < 1.1; });
        Wait(1, () => !bar.Black);
        Check(!bar.Black, "the bar is clear without the window");
        Settings.Now.BottomDock = false;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return Displays.Primary.Work == before; });
    }

    /// <summary>A picture for the example of a song.</summary>
    private static BitmapSource Cover()
    {
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xff, 0xb8, 0x8c), Color.FromRgb(0x8a, 0x5c, 0xd8), 60), null, new(0, 0, 108, 108));
            g.Head(54, 62, 62, 0.95);
        }
        var image = new RenderTargetBitmap(108, 108, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    private static void RoundButtons(Kitty kitty, ControlPanel panel)
    {
        Native.POINT On(ControlPanel.Card card) => Pixel(panel, panel.Center(card).X, panel.Center(card).Y);
        const string place = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        object? Theme(string name) => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\" + place, name, null);
        var (apps, system, was) = (Theme("AppsUseLightTheme"), Theme("SystemUsesLightTheme"), Appearance.Dark);
        SetCursorPos(On(ControlPanel.Card.Dark).X, On(ControlPanel.Card.Dark).Y);
        Wait(2, () => panel.Told.IsOpen);
        Wait(0.3);
        Check(panel.Told.IsOpen && panel.Told.Content is string says && says == (was ? "다크 모드 끄기" : "다크 모드 켜기"), $"the pointer on a round button tells its name, {panel.Told.Content}");
        Screen("75-bar-controls-name");
        Click(On(ControlPanel.Card.Dark));
        Wait(2.5);
        Check(Appearance.Dark != was && Theme("SystemUsesLightTheme") is int all && all == (was ? 1 : 0), "one click changes between light and dark");
        Check(panel.Open && !TaskbarShown, "the control center stays open and the taskbar away");
        Screen("75-bar-controls-dark");
        Click(On(ControlPanel.Card.Dark));
        Wait(1.5);
        Check(Appearance.Dark == was, "another click changes it back");
        using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(place))
            foreach (var (name, value) in new[] { ("AppsUseLightTheme", apps), ("SystemUsesLightTheme", system) })
                if (value is null) key.DeleteValue(name, false); else key.SetValue(name, value);

        const ControlPanel.Card microphone = ControlPanel.Card.Microphone;
        Check(panel.About(microphone) == "켜짐", "the microphone is on");
        Click(On(microphone));
        Wait(0.4);
        Check(panel.Open && panel.About(microphone) == "꺼짐" && Microphone.Off == true, "one click switches the microphones off");
        SetCursorPos(900, 300);
        Wait(0.4);
        Screen("75-bar-controls-microphone");
        Click(On(microphone));
        Wait(0.4);
        Check(panel.About(microphone) == "켜짐" && Microphone.Off == false, "another click switches them on again");

        var focus = kitty.Focus;
        Check(!focus.Session.Running && panel.About(ControlPanel.Card.Timer) == "25분", "the timer waits");
        Click(On(ControlPanel.Card.Timer));
        Wait(2.4);
        Check(focus.Session.Running && focus.Called && panel.Open && panel.About(ControlPanel.Card.Timer).StartsWith("24:5"), $"one click starts the timer, {panel.About(ControlPanel.Card.Timer)}");
        SetCursorPos(900, 300);
        Wait(0.5);
        Screen("75-bar-controls-timer");
        Click(On(ControlPanel.Card.Timer));
        Check(!focus.Session.Running && panel.About(ControlPanel.Card.Timer).EndsWith("멈춤"), "another click pauses it");
        Click(On(ControlPanel.Card.Timer), true);
        Check(panel.About(ControlPanel.Card.Timer) == "25분" && panel.Open, "a right click starts from the beginning");

        Check(panel.Song is { Playing: true }, "the music is there");
        void Play(int way) => Click(Pixel(panel, panel.Key(way).X, panel.Key(way).Y));
        Play(0);
        Wait(1.6);
        Check(panel.Song is { Playing: false } && Music.Example is { Playing: false }, "a click pauses the music");
        Play(1);
        Wait(2.5, () => panel.Song?.Title == "다음 노래");
        Check(panel.Song?.Title == "다음 노래", $"the next song, {panel.Song?.Title}");
        Play(-1);
        Wait(2.5, () => panel.Song?.Title == "이전 노래");
        Check(panel.Song?.Title == "이전 노래", $"the song before, {panel.Song?.Title}");
        Music.Example = null;
        Wait(6, () => panel.Song is null);
        SetCursorPos(900, 300);
        Wait(0.4);
        Check(panel.Open && panel.Song is null && panel.About(ControlPanel.Card.Music) == "재생 중이 아님", "it tells that nothing plays");
        Screen("75-bar-controls-silent");
    }

    /// <summary>What an application tells Windows about its music, and what comes back from the control center.</summary>
    private static void RealMusic(ControlPanel panel, Action press)
    {
        global::Windows.Media.Playback.MediaPlayer? player = null;
        try
        {
            player = new();
            player.CommandManager.IsEnabled = false;
            var its = player.SystemMediaTransportControls;
            (its.IsEnabled, its.IsPlayEnabled, its.IsPauseEnabled, its.IsNextEnabled) = (true, true, true, false);
            its.DisplayUpdater.Type = global::Windows.Media.MediaPlaybackType.Music;
            its.DisplayUpdater.MusicProperties.Title = "검사용 노래";
            its.DisplayUpdater.MusicProperties.Artist = "검사";
            its.DisplayUpdater.Update();
            its.PlaybackStatus = global::Windows.Media.MediaPlaybackStatus.Playing;
            var pressed = "";
            its.ButtonPressed += (_, e) => pressed += e.Button;
            Wait(1);
            var time = Stopwatch.StartNew();
            var seen = System.Threading.Tasks.Task.Run(() => Music.Now).Result;
            Say($"  music of Windows: {seen?.Title}, {seen?.Artist}, playing {seen?.Playing}, next {seen?.Skips}, {time.ElapsedMilliseconds} ms");
            if (seen?.Title != "검사용 노래") { Say("  not checked: Windows does not tell about the music here"); return; }
            Check(seen is { Artist: "검사", Playing: true, Skips: false }, "the music is read as it was told");
            press();
            Wait(3, () => panel.Song is not null);
            Wait(0.6);
            Check(panel.Song?.Title == "검사용 노래", $"the control center has it, {panel.Song?.Title}");
            Screen("75-bar-controls-music");
            Click(Pixel(panel, panel.Key(0).X, panel.Key(0).Y));
            Wait(3, () => pressed != "");
            Check(pressed == "Pause", $"the application is asked to pause, {pressed}");
            Key(0x1B);
            Wait(0.5);
        }
        catch (Exception e) when (e is COMException or TypeLoadException or InvalidOperationException or UnauthorizedAccessException) { Say($"  not checked: no music on this machine, {e.Message}"); }
        finally { player?.Dispose(); }
    }

    private static void CaptureAndCalculator(ControlPanel panel, nint window, Action press)
    {
        void Use(ControlPanel.Card card)
        {
            press();
            Wait(0.6);
            Click(Pixel(panel, panel.Center(card).X, panel.Center(card).Y));
        }
        var (made, done) = ("", panel.Captured);
        try { Clipboard.Clear(); } catch (ExternalException) { }
        var clock = new Stopwatch();
        panel.Captured = file => { clock.Stop(); made = file; };
        press();
        Wait(0.6);
        var button = Pixel(panel, panel.Center(ControlPanel.Card.Capture).X, panel.Center(ControlPanel.Card.Capture).Y);
        clock.Start();
        Click(button);
        Wait(8, () => made != "");
        var (took, copied) = (clock.ElapsedMilliseconds, false);
        var since = Stopwatch.StartNew();
        Wait(3, () => { try { return copied = Clipboard.GetImage() is { } image && image.PixelWidth == Native.GetSystemMetrics(78); } catch (ExternalException) { return false; } });
        Say($"  in the clipboard {since.ElapsedMilliseconds} ms later: {copied}");
        panel.Captured = done;
        Say($"  captured “{made}” in {took} ms");
        Check(made != "", "a picture of the screen is saved");
        Check(took < 2000, $"without waiting for Windows, {took} ms");
        Check(copied, "and is in the clipboard");
        if (made != "") using (var file = DockArt.Open(made))
        {
            var size = BitmapFrame.Create(file);
            Check(size.PixelWidth == Native.GetSystemMetrics(78) && size.PixelHeight == Native.GetSystemMetrics(79), $"all of the screen, {size.PixelWidth} x {size.PixelHeight}");
        }
        // The way up to preview 43, which is still there for when the other one is not allowed.
        var asked = System.Threading.Tasks.Task.Run(Capture.Ask);
        clock.Restart();
        Wait(8, () => asked.IsCompleted);
        Say($"  Windows itself needs {clock.ElapsedMilliseconds} ms, {(asked.IsCompleted ? asked.Result : "no answer")}");
        if (asked.IsCompleted && asked.Result is { } other) { Wait(1); try { File.Delete(other); } catch (IOException) { } }
        else Key(0x1B);
        if (made != "")
        {
            Wait(1);
            File.Copy(made, Path.Combine(output, "77-captured.png"), true);
            File.Delete(made);
        }
        else Key(0x1B);
        Native.SetForegroundWindow(window);
        Wait(0.5);
        static HashSet<int> Running() => [.. Process.GetProcesses().Where(p => p.ProcessName.IndexOf("calc", StringComparison.OrdinalIgnoreCase) >= 0).Select(p => p.Id)];
        var before = Running();
        Use(ControlPanel.Card.Calculator);
        Wait(10, () => Running().Except(before).Any());
        Wait(1.5);
        var front = Native.GetForegroundWindow();
        Say($"  calculator: {ClassOf(front)} “{TitleOf(front)}”");
        Check(Running().Except(before).Any(), "the calculator opens");
        foreach (var id in Running().Except(before)) try { Process.GetProcessById(id).Kill(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        Wait(0.8);
        Native.SetForegroundWindow(window);
        Wait(0.6);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadKeyboardLayoutW(string name, uint flags);

    /// <summary>Both ends of the bar as they are on the screen, three times as large.</summary>
    private static void Zoom(TopBar bar, string name)
    {
        var d = Displays.Primary;
        var (x, y, w, h) = d.ToPixels(bar.Window.Frame);
        h += h / 2;
        if (Shot.Read(x, y, w, h) is not { } bits) return;
        var all = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, w * 4);
        var part = Math.Min(560, w / 2);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var g = visual.RenderOpen())
        {
            g.DrawImage(new CroppedBitmap(all, new(0, 0, part, h)), new(0, 0, part * 3, h * 3));
            g.DrawImage(new CroppedBitmap(all, new(w - part, 0, part, h)), new(0, h * 3 + 12, part * 3, h * 3));
        }
        var image = new RenderTargetBitmap(part * 3, h * 6 + 12, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        Save(image, name);
    }

    /// <summary>The glass shows the wallpaper where Windows really puts it.</summary>
    private static void WallpaperPlaces()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true);
        if (key is null) return;
        var (path, style) = (key.GetValue("WallPaper") as string ?? "", key.GetValue("WallpaperStyle") as string ?? "10");
        var (_, _, w, h) = Displays.Primary.ToPixels(Displays.Primary.Frame);
        var over = ClassOf(At(new() { X = (int)(w * 0.985), Y = h / 2 }));
        if (over == "Windows.UI.Core.CoreWindow")
        {
            Say($"  not checked: {over} covers the wallpaper");
            return;
        }
        // Dark up to the middle and light after it, read beside the widgets, windows and icons of the desktop.
        static int Border(List<byte> line)
        {
            int best = -1, at = 0, right = line.Count(v => v > 127);
            for (var i = 0; i <= line.Count; i++)
            {
                if (right > best) (best, at) = (right, i);
                if (i < line.Count) right += line[i] > 127 ? -1 : 1;
            }
            return at;
        }
        foreach (var (name, number, fit, wide, tall, down) in new[]
        {
            ("fill, tall", "10", 4, 1600, 1400, true), ("fill, wide", "10", 4, 2400, 900, false),
            ("fit, wide", "6", 3, 2400, 900, true), ("center, large", "0", 0, 2300, 1500, true), ("all monitors, tall", "22", 5, 1600, 1400, true),
        })
        {
            var visual = new DrawingVisual();
            using (var g = visual.RenderOpen())
            {
                g.DrawRectangle(Brushes.Black, null, new(0, 0, wide, tall));
                g.DrawRectangle(Brushes.White, null, down ? new(0, tall / 2, wide, tall) : new(wide / 2, 0, wide, tall));
            }
            var image = new RenderTargetBitmap(wide, tall, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var file = $"place-{number}-{wide}";
            Save(image, file);
            key.SetValue("WallpaperStyle", number);
            SystemParametersInfoW(20, 0, Path.GetFullPath(Path.Combine(output, file + ".png")), 3);
            var place = Walls.Place(fit, wide, tall, w, h);
            var expected = down ? place.Y + place.Height / 2 : place.X + place.Width / 2;
            var seen = 0;
            Wait(6, () =>
            {
                var found = new List<int>();
                // The last columns are right of the widgets, and the rows are above the taskbar.
                for (var i = 0; i < 9; i++)
                {
                    var line = down ? Shot.Read((int)(w * 0.985) + i * 2, 0, 1, (int)(h * 0.94)) : Shot.Read(0, (int)(h * 0.90) + i * 3, w, 1);
                    if (line is null) return true;
                    found.Add(Border([.. Enumerable.Range(0, line.Length / 4).Select(n => line[n * 4 + 1])]));
                }
                found.Sort();
                seen = found[4];
                return Math.Abs(seen - expected) <= 1.5;
            });
            Check(Math.Abs(seen - expected) <= 1.5, name);
            Say($"  wallpaper, {name}: the middle is at {seen}, expected {expected:0.0}");
        }
        key.SetValue("WallpaperStyle", style);
        SystemParametersInfoW(20, 0, path, 3);
        Wait(2);
    }

    /// <summary>On a light wallpaper the text is dark.</summary>
    private static void BrightWallpaper(TopBar bar)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var before = key?.GetValue("WallPaper") as string ?? "";
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xff, 0xf4, 0xe2), Color.FromRgb(0xdc, 0xec, 0xf8), 20), null, new(0, 0, 1600, 900));
        var image = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        Save(image, "light-wallpaper-bar");
        var was = bar.Ink;
        SystemParametersInfoW(20, 0, Path.GetFullPath(Path.Combine(output, "light-wallpaper-bar.png")), 3);
        Wait(8, () => bar.Ink == Bubble.Ink);
        Check(bar.Ink == Bubble.Ink, "dark text on a light wallpaper");
        Click(Pixel(bar, bar.Parts.First(p => p.Kind == TopBar.Kind.Controls).Area.X + 12, 16));
        Wait(1);
        Screen("79-bar-light");
        bar.Panel.Close();
        Wait(1);
        BarWithContrast(bar);
        SystemParametersInfoW(20, 0, before, 3);
        Wait(8, () => bar.Ink == was);
        Check(bar.Ink == was, "as before with the first wallpaper");
    }

    /// <summary>A window without a frame that fills the screen, as a video or a game.</summary>
    private static Process Film(string more = "")
    {
        var film = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'DeskKitty-Film'; $f.FormBorderStyle = 'None'; "
            + "$f.StartPosition = 'Manual'; $f.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $f.BackColor = 'MidnightBlue'; " + more + "[void]$f.ShowDialog()";
        return Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"{film}\"") { UseShellExecute = false, CreateNoWindow = true })!;
    }

    private static nint FilmWindow()
    {
        nint window = 0;
        Wait(30, () => (window = Desk.Order().FirstOrDefault(h => Native.IsWindowVisible(h) && TitleOf(h) == "DeskKitty-Film")) != 0);
        Check(window != 0, "a window fills the screen");
        return window;
    }

    [DllImport("user32.dll")] private static extern bool ClipCursor(in Native.RECT area);
    [DllImport("user32.dll")] private static extern bool ClipCursor(nint none);

    /// <summary>The side Dock with a real pointer: not over a full screen unless the user allows it, and never while a game has the pointer.</summary>
    private static void SideDockOverGames(Kitty kitty)
    {
        var dock = kitty.Dock;
        var (x, y, w, h) = Displays.Primary.ToPixels(Displays.Primary.Frame);
        var edge = new Native.POINT { X = x + 1, Y = y + h / 2 };
        var there = "";
        bool Opens()
        {
            SetCursorPos(edge.X, edge.Y);
            Wait(1.5, () => dock.Visible);
            var opened = dock.Visible;
            there = Native.Pointer;
            SetCursorPos(x + w / 2, y + h / 2);
            Wait(3, () => !dock.Visible);
            Check(!dock.Visible, "it closes when the pointer leaves");
            return opened;
        }
        void Switch() => Group(Group(Group(kitty.MenuItems(), "위젯 관리").Items, "위젯 설정").Items, "전체 화면에서도 보조 Dock 열기").RaiseEvent(new(MenuItem.ClickEvent));
        void Over(string more, Action look)
        {
            using var game = Film(more);
            try
            {
                var window = FilmWindow();
                Native.SetForegroundWindow(window);
                Wait(1);
                Say($"  in front {ClassOf(Native.GetForegroundWindow())}, at the edge {TitleOf(At(edge))}, pointer taken {Native.PointerTaken}");
                if (At(edge) != window) Say($"  not checked: {ClassOf(At(edge))} covers the full screen");
                else look();
            }
            finally { game.KillAll(); }
            Wait(1);
        }
        Check(!Settings.Now.SideDockFullScreen && Opens(), "the side Dock opens at the desktop");
        Over("", () =>
        {
            Check(!Opens(), "it stays away over a full screen");
            Switch();
            Wait(2, () => Settings.Now.SideDockFullScreen); // A menu does its work after it is closed.
            Check(Settings.Now.SideDockFullScreen && Opens(), "it opens there when the user allows it");
            ClipCursor(new Native.RECT { Left = x, Top = y, Right = x + w / 2 + 9, Bottom = y + h });
            Check(!Opens(), "not while the pointer is kept in a part of the screen");
            ClipCursor(0);
            Check(Opens(), "again when the pointer is free");
        });
        Settings.Now.SideDockFullScreen = true;
        Over("$f.Add_Shown({ [Windows.Forms.Cursor]::Hide() }); ", () =>
        {
            var opened = Opens();
            // A machine without a mouse has no pointer that could be hidden.
            if (there.StartsWith("state 2")) Say($"  not checked: Windows itself hides the pointer, {there}");
            else Check(!opened, $"not while a game hides the pointer, {there}");
        });
        Settings.Now.SideDockFullScreen = false;
        Settings.Save();
        Check(Opens(), "it opens again after the game");
    }

    /// <summary>A video that fills the screen puts the Dock away. It comes when the pointer is at the bottom, as on the Mac.</summary>
    private static void OverFullScreen(MainDock dock)
    {
        using var player = Film();
        try
        {
            var window = FilmWindow();
            var (x, y, w, h) = Displays.Primary.ToPixels(Displays.Primary.Frame);
            SetCursorPos(x + w / 2, y + h / 2);
            Native.SetForegroundWindow(window);
            Wait(1);
            if (Native.GetForegroundWindow() != window) { Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} is in front of the video"); return; }
            Wait(3, () => !dock.Window.IsVisible);
            Check(!dock.Window.IsVisible && !dock.TopBar.Window.IsVisible, "the Dock and the top bar are away while something fills the screen");
            Screen("50-dock-video-away");
            SetCursorPos(x + w / 2, y + h - 1);
            Wait(0.3);
            var early = dock.Window.IsVisible;
            SetCursorPos(x + w / 2, y + h / 2);
            Wait(0.6);
            Check(!early && !dock.Window.IsVisible, "a pointer that only touches the bottom does not bring the Dock");
            Settings.Now.DockFullScreen = false;
            SetCursorPos(x + w / 2, y + h - 1);
            Wait(1.4);
            Check(!dock.Window.IsVisible, "it does not come at all when the user does not want it");
            SetCursorPos(x + w / 2, y + h / 2);
            Settings.Now.DockFullScreen = true;
            Wait(0.5);
            SetCursorPos(x + w / 2, y + h - 1);
            Wait(1.4);
            Say($"  pointer taken {Native.PointerTaken}, {Native.Pointer}");
            if (Native.PointerTaken) Say("  not checked: Windows itself hides the pointer");
            else Check(dock.Window.IsVisible, "a pointer that stays at the bottom brings the Dock");
            Screen("51-dock-video");
            SetCursorPos(x + w / 2, y + h / 2);
            Wait(2);
            Check(!dock.Window.IsVisible, "the Dock goes away again");
        }
        finally
        {
            player.KillAll();
            Settings.Now.DockFullScreen = true;
        }
        Wait(1);
        Check(dock.Window.IsVisible, "the Dock is back after the video");

        // A game can keep its title bar in this state, and a maximized window has one too.
        var topped = dock.TopBar.Window.IsVisible; // Not every check has the top bar.
        void Shown(string what, string more, bool away)
        {
            bool Right() => dock.Window.IsVisible != away && dock.TopBar.Window.IsVisible == (topped && !away);
            using var other = Film("$f.FormBorderStyle = 'Sizable'; " + more);
            try
            {
                var window = FilmWindow();
                Native.SetForegroundWindow(window);
                Wait(1.5);
                Native.GetWindowRect(window, out var r);
                Native.SHQueryUserNotificationState(out var state);
                Say($"  {what}: {r.Left},{r.Top}-{r.Right},{r.Bottom}, style {(long)Native.GetWindowLongPtr(window, -16):x}, Windows says {state}");
                if (Native.GetForegroundWindow() != window) { Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} is in front"); return; }
                Wait(3, Right);
                Check(Right(), $"the Dock and the top bar {(away ? "are away" : "stay")} with {what}");
            }
            finally { other.KillAll(); }
            Wait(1);
        }
        OverMaximized(dock);
        Shown("a game with the style of a title bar", "$f.Add_Shown({ $f.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds }); ", true);
        Shown("a game that is a pixel smaller", "$f.FormBorderStyle = 'None'; $f.Height -= 1; ", true);

        // An application from the Store in full screen, as Minecraft can be one.
        Shell.Open("ms-settings:about");
        Wait(6);
        var store = Native.GetForegroundWindow();
        void Tell(string when)
        {
            var h = Native.GetForegroundWindow();
            Native.GetWindowRect(h, out var r);
            Native.SHQueryUserNotificationState(out var state);
            Say($"  Store application {when}: {ClassOf(h)} “{TitleOf(h)}” {r.Left},{r.Top}-{r.Right},{r.Bottom}, style {(long)Native.GetWindowLongPtr(h, -16):x}, zoomed {Native.IsZoomed(h)}, Windows says {state}, Dock {dock.Window.IsVisible}, bar {dock.TopBar.Window.IsVisible}");
        }
        Tell("before");
        Native.Press(0x5B, 0x10, 0x0D); // Windows + Shift + Enter
        Wait(3);
        Tell("in full screen");
        Screen("52-dock-store-full");
        if (ClassOf(store) == "ApplicationFrameWindow") Native.PostMessageW(store, 0x10, 0, 0);
        Wait(2);
    }

    /// <summary>A maximized window gets the whole height below the top bar, and the Dock comes when the pointer is at the bottom.</summary>
    private static void OverMaximized(MainDock dock)
    {
        var topped = dock.TopBar.Window.IsVisible;
        var (x, y, w, h) = Displays.Primary.ToPixels(Displays.Primary.Frame);
        void Rest() => SetCursorPos(x + w / 2, y + h / 2);
        Rest();
        using var other = Film("$f.FormBorderStyle = 'Sizable'; $f.BackColor = 'White'; $f.Bounds = New-Object Drawing.Rectangle 200, 150, 700, 400; ");
        try
        {
            var window = FilmWindow();
            Native.SetForegroundWindow(window);
            Wait(2);
            if (Native.GetForegroundWindow() != window) { Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} is in front"); return; }
            Check(dock.Visible, "the Dock stays with a small window");

            Native.ShowWindow(window, 3);
            Wait(3, () => !dock.Window.IsVisible);
            Wait(0.5);
            Native.GetWindowRect(window, out var r);
            Say($"  maximized: {r.Left},{r.Top}-{r.Right},{r.Bottom} on {w} x {h}, widgets in {Displays.Primary.Work}");
            Check(!dock.Window.IsVisible, "the Dock goes away for a maximized window");
            Check(r.Bottom >= y + h - 2, $"a maximized window reaches the lower edge, {r.Bottom}");
            var upper = y + (topped ? (int)(TopBar.High * Displays.Primary.Scale) : 0);
            Check(r.Top <= upper && r.Top >= upper - 16, $"it begins below the top bar, {r.Top}");
            Check(!topped || Displays.Primary.Work.Y >= Displays.Primary.Frame.Y + TopBar.High - 1, "the widgets still begin below the top bar");
            Check(Displays.Primary.Work.Bottom < Displays.Primary.Frame.Bottom - 40, "the widgets still leave the place of the Dock free");
            Screen("53-dock-maximized");

            SetCursorPos(x + w / 2, y + h - 1);
            Wait(1.2);
            Check(dock.Visible, "the pointer at the lower edge brings it");
            Screen("54-dock-over-maximized");
            Native.GetWindowRect(window, out var under);
            Check(under.Equals(r), "the window does not move for it");
            Rest();
            Wait(2, () => !dock.Window.IsVisible);
            Check(!dock.Window.IsVisible, "it goes away again");

            if (topped)
            {
                var bar = dock.TopBar;
                var steady = Steady(window);
                var line = y + (int)(TopBar.High * Displays.Primary.Scale);
                int Bright()
                {
                    var bits = Shot.Read(x, y, w, line - y);
                    var count = 0;
                    for (var i = 0; i < (bits?.Length ?? 0); i += 4) if (bits![i] > 60 || bits[i + 1] > 60 || bits[i + 2] > 60) count++;
                    return bits is null ? -1 : count;
                }
                Check(bar.Black && !bar.Lit && Bright() == 0, $"the strip is black and empty, {Bright()}");
                Check(At(new() { X = x + w - 20, Y = line + 10 }) == window, "the button that closes the window is below it");
                SetCursorPos(x + w / 4, y);
                var clock = Stopwatch.StartNew();
                Wait(1, () => bar.Lit);
                Say($"  the items come after {clock.ElapsedMilliseconds} ms");
                Check(bar.Lit && clock.ElapsedMilliseconds < 200, $"the pointer brings the items at once, {clock.ElapsedMilliseconds} ms");
                Wait(0.5);
                Check(Bright() > 300, $"they are seen, {Bright()}");
                Screen("55-bar-over-maximized");
                SetCursorPos(x + w - 20, line + 10);
                Wait(1.2);
                Check(!bar.Lit && Bright() == 0, $"they go away with the pointer, {Bright()}");
                Native.SetForegroundWindow(window);
                var controls = bar.Parts.First(p => p.Kind == TopBar.Kind.Controls).Area;
                Click(Pixel(bar, controls.X + controls.Width / 2, controls.Y + controls.Height / 2));
                SetCursorPos(x + w - 120, y + 200);
                Wait(1.5);
                Check(bar.Panel.Open && bar.Lit, "they stay while the control center is open");
                Screen("56-controls-over-maximized");
                Rest();
                Click(new() { X = x + w / 2, Y = y + h / 2 });
                Wait(1.5);
                Check(!bar.Panel.Open && !bar.Lit && bar.Black, "and go away after that");
                var jumps = steady();
                Check(jumps == "", $"the window never moves for the bar, {jumps}");
                if (bar.Parts.FirstOrDefault(p => p.Kind == TopBar.Kind.Hidden) is { } arrow)
                {
                    var learned = HiddenIcons.Learned || ClassOf(HiddenIcons.Window) == "NotifyIconOverflowWindow";
                    steady = Steady(window);
                    Click(Pixel(bar, arrow.Area.X + arrow.Area.Width / 2, arrow.Area.Y + arrow.Area.Height / 2));
                    Wait(5, () => HiddenIcons.Open);
                    Rest();
                    Wait(1.5);
                    Check(HiddenIcons.Open && bar.Lit, "they stay while the hidden icons are open");
                    Native.SetForegroundWindow(window);
                    Wait(4, () => !HiddenIcons.Open && !bar.Lit);
                    Check(!HiddenIcons.Open && !bar.Lit, "both go away after that");
                    jumps = steady();
                    // When Explorer was too busy to tell about the arrow, the taskbar has to unfold for the first click.
                    if (learned) Check(jumps == "", $"the maximized window stays as it is, {jumps}");
                    else Say($"  not checked: the arrow was not found before the first click, {jumps}");
                }
            }

            // The hidden icons need the taskbar for a moment.
            var least = r.Bottom;
            Taskbar.Lend(true, _ =>
            {
                Wait(0.6, () => { Native.GetWindowRect(window, out var now); least = Math.Min(least, now.Bottom); return false; });
                return 0;
            });
            Wait(1);
            Native.GetWindowRect(window, out var after);
            Say($"  with the taskbar unfolded the window ended at {least} instead of {r.Bottom}, afterwards at {after.Bottom}");
            Check(after.Equals(r), "the window is as large as before after the taskbar was used");

            Native.SetForegroundWindow(window);
            Native.Press(0x5B, 0x44); // Windows + D
            Wait(3, () => dock.Visible);
            Check(dock.Visible, "the Dock is there while the desktop is shown");
            Wait(1, () => dock.TopBar.Window.IsVisible == topped);
            Check(dock.TopBar.Window.IsVisible == topped && !dock.TopBar.Black, "and the top bar, which is clear");
            Native.Press(0x5B, 0x44);
            Wait(8, () => !dock.Window.IsVisible); // Explorer can take its time to bring the windows back.
            Check(!dock.Window.IsVisible, $"and away when the window is back, {Around(window)}");

            Native.ShowWindow(window, 9);
            Wait(3, () => dock.Visible);
            Check(dock.Visible, "the Dock is back beside a window of the usual size");

            Native.SetForegroundWindow(window);
            Native.Press(0x5B, 0x25); // Windows + Left
            Wait(6, () => Native.IsWindowArranged(window) && Native.GetWindowRect(window, out r) && r.Bottom >= y + h);
            Wait(0.5);
            Native.GetWindowRect(window, out r);
            Say($"  at the left side {Native.IsWindowArranged(window)}: {r.Left},{r.Top}-{r.Right},{r.Bottom}, Dock {dock.Window.IsVisible}");
            if (Native.IsWindowArranged(window))
            {
                Wait(2, () => !dock.Window.IsVisible);
                Check(!dock.Window.IsVisible, "the Dock goes away for a window in one half of the screen");
            }
            Key(0x1B); // The choice for the other half.
            if (topped && Native.IsWindowArranged(window))
            {
                var bar = dock.TopBar;
                Native.SetForegroundWindow(window);
                Wait(1);
                Check(bar.Window.IsVisible && !bar.Black && bar.Lit && r.Top >= y + 16, $"the top bar stays clear above a window in one half, {r.Top}");
                Screen("57-bar-over-half");
            }

            // As up to preview 37.
            Settings.Now.DockYield = Settings.Now.TopBarYield = false;
            dock.Apply();
            Native.ShowWindow(window, 3);
            Wait(3, () => dock.Visible);
            Wait(1);
            Native.GetWindowRect(window, out r);
            Check(dock.Visible && r.Bottom < y + h - 40, $"without the option the Dock stays and the window ends above it, {r.Bottom}");
            Check(dock.TopBar.Window.IsVisible == topped && (!topped || r.Top >= y + 16), $"the top bar stays too and the window begins below it, {r.Top}");
            Check(!topped || !dock.TopBar.Black && dock.TopBar.Lit, "with its items");
        }
        finally
        {
            other.KillAll();
            Settings.Now.DockYield = Settings.Now.TopBarYield = true;
            dock.Apply();
        }
        Wait(1);
        Check(dock.Visible, "the Dock is there without the window");
    }

    /// <summary>The Dock at twice its size, also where a setup page covers the desktop.</summary>
    private static void OnWallpaper(MainDock dock, string name)
    {
        var (s, f) = (Displays.Primary.Frame, dock.Window.Frame);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle(Paint.Brush(0x2a5f8f), null, new(0, 0, s.W, f.H));
            if (DockArt.Wallpaper is { } path)
            {
                var picture = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var r = DockArt.Fill(picture.PixelWidth, picture.PixelHeight, s.W, s.H);
                r.Offset(0, s.Y - f.Y);
                g.DrawImage(picture, r);
            }
            foreach (var window in new[] { dock.Corner.Window, dock.Window })
            {
                var at = window.Frame;
                g.DrawRectangle(new VisualBrush((Visual)window.Content) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, at.W, at.H) },
                    null, new(at.X - s.X, at.Y - f.Y, at.W, at.H));
            }
        }
        var image = new RenderTargetBitmap((int)(s.W * 2), (int)(f.H * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(visual);
        Save(image, name);
    }

    /// <summary>The clock and what is beside it show their names under the pointer.</summary>
    private static void DockCorner(MainDock dock)
    {
        var corner = dock.Corner;
        var f = corner.Window.Frame;
        Check(corner.Window.IsVisible && Math.Abs(f.Right - Displays.Primary.Frame.Right) <= 1 && Math.Abs(f.Bottom - dock.Window.Frame.Bottom) <= 1, $"the clock is in the corner, {f}");
        Check(dock.Items[^1].Kind == MainDock.Kind.Bin && dock.Items[^2].Kind == MainDock.Kind.Rule, "the Recycle Bin is alone at the end");
        Say("  corner: " + string.Join(", ", corner.Parts.Select(p => p.Name)));
        for (var i = 0; i < corner.Parts.Count; i++)
        {
            var area = corner.Parts[i].Area;
            var p = Pixel(corner, area.X + 3, area.Y + 3); // Also where nothing is drawn.
            SetCursorPos(p.X, p.Y);
            Wait(0.4);
            if (At(p) != corner.Window.Handle)
            {
                Say($"  not checked: {ClassOf(At(p))} covers the clock");
                corner.Hover = i;
                Wait(0.1);
            }
            Check(corner.Hover == i && corner.Parts[i].Name.Length > 0, $"the name of part {i}, {corner.Hover}");
            if (i == 0) Screen("29-dock-corner");
            OnWallpaper(dock, $"30-dock-corner-{i}");
        }
        SetCursorPos(300, 300);
        Wait(0.4);
        if (corner.Hover >= 0) corner.Hover = -1;
    }

    /// <summary>The tail of the open menu is at the icon.</summary>
    private static void Pointed(MainDock dock, int i)
    {
        Wait(0.7); // The icons become small again.
        var shape = (Bubble)dock.Menu!.Template.FindName("Shape", dock.Menu);
        var (tail, icon) = (shape.PointToScreen(new(shape.Tip, 0)).X, dock.Middle(i).X);
        Check(shape.Placed, "the glass of the menu shows what is behind it");
        Check(shape.Tip > 0 && shape.Tip < shape.ActualWidth && Math.Abs(tail - icon) <= 3, $"the menu points at the icon, {tail:0} and {icon}");
    }

    private static void UseDock(Kitty kitty, MainDock dock, nint window)
    {
        int App() => dock.Items.ToList().FindIndex(i => i.Windows.Contains(window));
        Wait(3, () => App() >= 0);
        if (App() < 0) Say($"  window {window}, exists {Native.IsWindow(window)}, visible {Native.IsWindowVisible(window)}, title '{TitleOf(window)}', in the list {Apps.Open().Any(o => o.Window == window)}");
        Check(App() >= 0, "an open application is in the Dock");
        if (App() < 0) return;
        var at = dock.Middle(App());
        SetCursorPos(at.X, at.Y);
        Wait(0.7);
        Check(dock.Slots[App()].W > DockLayout.Icon + DockLayout.Swell * 0.9, $"the icon under the pointer grows, {dock.Slots[App()].W}");
        Screen("17-dock-grown");
        OnWallpaper(dock, "31-dock-name");
        // The glass has to keep up with the pointer.
        Pane.Times.Clear();
        var frames = 0;
        void Frame(object? sender, EventArgs e) => frames++;
        CompositionTarget.Rendering += Frame;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; clock.ElapsedMilliseconds < 1500; i++) { SetCursorPos(at.X - (int)(150 * Math.Abs(Math.Sin(i / 20.0))), at.Y); Wait(0.015); }
        CompositionTarget.Rendering -= Frame;
        var shot = System.Diagnostics.Stopwatch.StartNew();
        Check(Shot.Take(Displays.Primary, new(0, 0, 1400, 700)) is not null, "the screen behind the glass can be read");
        Say($"  glass: {Pane.Times.Sum() / Math.Max(1, frames):0.0} ms in each of {frames} frames, longest {Pane.Times.DefaultIfEmpty().Max():0.0} ms, picture of the screen {shot.Elapsed.TotalMilliseconds:0} ms");
        SetCursorPos(at.X, at.Y);
        Wait(0.5);
        if (At(at) != dock.Window.Handle) Say($"  not checked: {ClassOf(At(at))} covers the Dock");
        else
        {
            Native.SetForegroundWindow(window);
            Wait(0.5);
            var active = Native.GetForegroundWindow() == window;
            Click(at);
            Wait(1);
            Check(!active || Native.IsIconic(window), "a click puts the active window away");
            if (!Native.IsIconic(window)) ShowWindow(window, 6);
            Wait(0.8);
            Click(dock.Middle(App()));
            Wait(1);
            Check(!Native.IsIconic(window), "another click brings it back");

            Click(dock.Middle(App()), true);
            Check(dock.Menu?.IsOpen == true, "a right click opens the menu of the application");
            var corner = dock.Menu!.PointToScreen(new(0, dock.Menu.ActualHeight));
            Check(corner.Y <= Displays.Primary.ToPixels(new(0, dock.Top, 1, 1)).Y, $"the menu does not cover the Dock, {corner.Y}");
            Pointed(dock, App());
            Screen("18-dock-menu");
            var options = dock.Menu!.Items.OfType<MenuItem>().First(i => (string)i.Header == "Dock 설정");
            options.IsSubmenuOpen = true;
            Wait(0.5);
            Check(options.IsSubmenuOpen, "the options open beside the menu");
            Check(((Bubble)options.Template.FindName("Beside", options)).Placed, "the glass of the options shows what is behind it");
            Screen("35-dock-options");
            dock.Menu.Items.OfType<MenuItem>().First(i => (string)i.Header == "Dock에 추가").RaiseEvent(new(MenuItem.ClickEvent));
            dock.Menu.IsOpen = false;
            Wait(0.6);
            Say($"  kept as {Settings.Now.DockItems?.LastOrDefault()}");
            Check(dock.Items[App()].Kept && Settings.Now.DockItems!.Any(i => Apps.Target(i).Runs(dock.Items[App()].App!)), "the application is kept");

            // Drag it to the place of the first application.
            var first = dock.Items.ToList().FindIndex(i => i.Kind == MainDock.Kind.App);
            // Icons near the pointer push the others aside, so it leaves the Dock before they are located.
            Native.POINT Resting(int i)
            {
                SetCursorPos(at.X, at.Y - (int)(400 * dock.Scale));
                Wait(0.7);
                return dock.Middle(i);
            }
            var (from, to) = (Resting(App()), Resting(first));
            SetCursorPos(from.X, from.Y);
            Wait(0.4);
            mouse_event(2, 0, 0, 0, 0);
            for (var i = 1; i <= 20; i++) { SetCursorPos(from.X + (to.X - from.X) * i / 20, from.Y); Wait(0.04); }
            mouse_event(4, 0, 0, 0, 0);
            Wait(0.5);
            Check(App() == first, $"dragging changes the order, {App()} instead of {first}");
            Check(!Native.IsIconic(window), "dragging does not click");

            // Drag it off the Dock. It comes back when it returns, and goes when it is let go far away.
            var count = dock.Items.Count(i => i.Kept);
            void Pull(bool back)
            {
                var icon = Resting(App());
                var up = (int)(300 * dock.Scale);
                SetCursorPos(icon.X, icon.Y);
                Wait(0.4);
                mouse_event(2, 0, 0, 0, 0);
                for (var i = 1; i <= 15; i++) { SetCursorPos(icon.X, icon.Y - up * i / 15); Wait(0.03); }
                Wait(0.3);
                Check(dock.Leaving && !dock.Items[App()].Kept, "an icon far above the Dock leaves it");
                if (!back) Screen("49-dock-remove");
                for (var i = 14; back && i >= 0; i--) { SetCursorPos(icon.X, icon.Y - up * i / 15); Wait(0.03); }
                mouse_event(4, 0, 0, 0, 0);
                Wait(0.5);
                Check(!dock.Leaving, "nothing stays under the pointer");
            }
            Pull(true);
            Check(dock.Items.Count(i => i.Kept) == count && dock.Items[App()].Kept, "an icon that returns is still kept");
            Pull(false);
            Check(dock.Items.Count(i => i.Kept) == count - 1 && !dock.Items[App()].Kept, "an icon that is dragged off is removed, and its open window stays");
            Check(!Native.IsIconic(window), "dragging off does not click");
            dock.Add(dock.Items[App()].Start, 0);
            Wait(0.5);

            Click(Resting(0), true);
            Check(dock.Menu.IsOpen && (string)((MenuItem)dock.Menu.Items[0]!).Header == "전원 끄기…", "the first line of the menu of the Start button turns the PC off");
            Pointed(dock, 0);
            Check(Group(Group(dock.Menu.Items, "DeskKitty").Items, "위젯 관리").HasItems, "the menu of DeskKitty can be reached without the taskbar");
            Screen("19-dock-power");
            foreach (var (name, picture) in new[] { ("DeskKitty", "44-dock-deskkitty"), ("잠금, 절전, 다시 시작", "48-dock-turn-off") })
            {
                var group = Group(dock.Menu.Items, name);
                group.IsSubmenuOpen = true;
                Wait(0.5);
                Check(group.IsSubmenuOpen && ((Bubble)group.Template.FindName("Beside", group)).Placed, $"{name} opens beside the menu");
                Screen(picture);
                group.IsSubmenuOpen = false;
                Wait(0.2);
            }
            dock.Menu.IsOpen = false;
            Wait(0.5);

            foreach (var (name, picture) in new[] { ("빠른 설정 (와이파이, 소리)", "33-quick-settings"), ("알림과 달력", "34-notifications") })
            {
                var front = Native.GetForegroundWindow();
                MainDock.Power().OfType<MenuItem>().First(i => (string)i.Header == name).RaiseEvent(new(MenuItem.ClickEvent));
                Wait(2.5);
                Say($"  {name}: foreground {ClassOf(front)} -> {ClassOf(Native.GetForegroundWindow())}, taskbar shown {TaskbarShown}");
                Screen(picture);
                Key(0x1B);
                Wait(0.8);
            }

            var focus = Native.GetForegroundWindow();
            Click(dock.Middle(0));
            Wait(1.5);
            Say($"  Start button: foreground {ClassOf(focus)} -> {ClassOf(Native.GetForegroundWindow())}, taskbar shown {TaskbarShown}");
            Screen("20-dock-start");
            Key(0x1B);
            Wait(0.8);
            Check(!TaskbarShown, "the taskbar stays away after the Start menu");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public int Size; public nint Window; public int Flags, Count, Pause; }

    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO info);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint module, nint name);

    /// <summary>What chat programs do for a new message.</summary>
    private static void Blink(nint window, int flags = 3, int count = 3)
    {
        var info = new FLASHWINFO { Size = Marshal.SizeOf<FLASHWINFO>(), Window = window, Flags = flags, Count = count };
        FlashWindowEx(ref info);
    }

    /// <summary>A window that asks for attention has a red dot below its icon until it is in front.</summary>
    private static void RedDot(MainDock dock, nint window)
    {
        int App() => dock.Items.ToList().FindIndex(i => i.Windows.Contains(window));
        bool Marked() => App() is >= 0 and var i && dock.Marked(i);
        var all = Stopwatch.StartNew();
        bool Red()
        {
            var p = dock.Dot(App());
            return Shot.Read(p.X, p.Y, 1, 1) is { } c && c[2] > 200 && c[1] < 110 && c[0] < 110;
        }
        var other = Desk.Order().FirstOrDefault(h => Native.IsWindowVisible(h) && TitleOf(h).Contains("DeskKitty-Check"));
        bool Behind()
        {
            Apps.Show(other);
            Wait(3, () => Native.GetForegroundWindow() == other);
            return Native.GetForegroundWindow() == other;
        }
        SetCursorPos(900, 300);
        Wait(5, () => App() >= 0);
        if (!Behind())
        {
            Say($"  not checked: {ClassOf(Native.GetForegroundWindow())} stays in front");
            return;
        }
        Wait(1);
        Check(!Marked() && !Red(), "no red dot without a reason");
        Screen("59-dock-dot-before");
        var took = Stopwatch.StartNew();
        Blink(window);
        Wait(3, Marked);
        Say($"  red dot after {took.Elapsed.TotalSeconds:0.00} s");
        Check(Marked(), "a window that asks for attention has a red dot");
        Wait(0.9);
        Check(Red(), "the red dot is below the icon");
        Screen("59-dock-dot");
        Wait(4);
        Check(Marked() && Red(), "the red dot stays after the blinking");
        var at = dock.Middle(App());
        SetCursorPos(at.X, at.Y);
        Wait(0.8);
        Check(Red(), "the red dot stays below the grown icon");
        Screen("59-dock-dot-large");
        Click(dock.Middle(App()));
        Wait(3, () => !Marked());
        Check(Native.GetForegroundWindow() == window && !Marked(), "the red dot is gone when the window is in front");
        SetCursorPos(900, 300);
        Wait(1);
        Check(!Red());
        Screen("59-dock-dot-seen");
        Blink(window);
        Wait(2);
        Check(!Marked(), "no red dot for the window in front");

        // Blinking until it is in front, and then another program brings it there.
        if (!Behind()) return;
        Blink(window, 14, 0);
        Wait(3, Marked);
        Check(Marked(), "a red dot again");
        Apps.Show(window);
        Wait(3, () => !Marked());
        Check(!Marked(), "the red dot is gone without a click on the icon");

        // A message that was read on a phone: the application stops it itself and its window stays behind.
        if (!Behind()) return;
        Blink(window, 14, 0);
        Wait(2.6);
        Check(Marked(), "the red dot stays while it blinks");
        Blink(window, 0, 0);
        took.Restart();
        Wait(5, () => !Marked());
        Say($"  the red dot is gone {took.Elapsed.TotalSeconds:0.0} s after the application stops it");
        Check(!Marked() && Native.GetForegroundWindow() == other, "the red dot is gone when the application stops it");
        // The number of messages in the title and another icon are no reason to forget them.
        Blink(window);
        Wait(3.5);
        SetWindowTextW(window, "DeskKitty (1)");
        Wait(0.3);
        SetWindowTextW(window, "DeskKitty (2)");
        Wait(2.8);
        Check(Marked(), "the red dot stays for a new title");
        SendMessageW(window, 0x80, 1, LoadIconW(0, 32515));
        Wait(2.8);
        Check(Marked(), "the red dot stays for a new icon");
        Blink(window, 0, 0);
        Wait(5, () => !Marked());
        Check(!Marked(), "the red dot is gone when the application stops it after the blinking");
        Apps.Show(window);
        Wait(0.7);

        using var second = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "charmap.exe")) { UseShellExecute = true })!;
        Wait(20, () => { second.Refresh(); return second.MainWindowHandle != IntPtr.Zero; });
        Wait(4, () => dock.Items[App()].Windows.Count == 2);
        var behind = Behind();
        Blink(second.MainWindowHandle);
        Wait(3, Marked);
        Check(!behind || Marked(), "a red dot for the second window");
        second.Kill();
        Wait(4, () => !Marked());
        Check(!Marked(), "the red dot is gone with its window");
        Apps.Show(window);
        Wait(1);
        Say($"  the checks of the red dot took {all.Elapsed.TotalSeconds:0} s");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint window, string text);

    /// <summary>An application with three windows shows them above its icon, and a click goes to one of them.</summary>
    private static void SeveralWindows(MainDock dock, nint first)
    {
        int App() => dock.Items.ToList().FindIndex(i => i.Windows.Contains(first));
        var list = dock.Windows;
        var more = new List<Process>();
        void Away() { SetCursorPos(900, 300); Wait(0.8); }
        try
        {
            Away();
            var at = dock.Middle(App());
            SetCursorPos(at.X, at.Y);
            Wait(0.8);
            Check(!list.Open, "one window only shows the name");
            Away();
            for (var i = 0; i < 2; i++)
            {
                var next = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "charmap.exe")) { UseShellExecute = true })!;
                more.Add(next);
                Wait(8, () => { next.Refresh(); return next.MainWindowHandle != IntPtr.Zero; });
                Native.SetWindowPos(next.MainWindowHandle, 0, 320 + 120 * i, 200, 0, 0, 1 | 0x40);
            }
            string[] titles = ["유튜브", "네이버 메일", "과제 자료 검색"];
            nint[] windows = [first, .. more.Select(m => m.MainWindowHandle)];
            for (var i = 0; i < 3; i++) SetWindowTextW(windows[i], titles[i]);
            Wait(4, () => dock.Items[App()].Windows.Count == 3);
            Check(dock.Items[App()].Windows.Count == 3, "three windows of one application");

            at = dock.Middle(App());
            SetCursorPos(at.X, at.Y);
            var passing = Stopwatch.StartNew();
            Wait(0.1);
            // The list opens after 0.2 s, and a busy machine can take longer than that for this wait.
            if (passing.Elapsed.TotalSeconds < 0.18) Check(!list.Open, "not while the pointer only passes");
            else Say($"  not checked: {passing.Elapsed.TotalSeconds:0.00} s are no passing pointer");
            Wait(0.9);
            Check(list.Open && list.Titles.Select(r => r.Title).Order().SequenceEqual(titles.Order()), $"the windows are above the icon: {string.Join(", ", list.Titles.Select(r => r.Title))}");
            if (!list.Open) return;
            Check(Math.Abs(list.Tip - dock.Middle(App()).X) <= 3, $"the list points at the icon, {list.Tip:0} and {dock.Middle(App()).X}");
            Screen("36-dock-windows");
            var to = list.Middle(1);
            if (At(to) != list.Window.Handle)
            {
                Say($"  not checked: {ClassOf(At(to))} covers the list");
                return;
            }
            // Slowly, so that it also crosses what is between the icon and the list.
            var from = dock.Middle(App());
            for (var i = 1; i <= 30; i++) { SetCursorPos(from.X + (to.X - from.X) * i / 30, from.Y + (to.Y - from.Y) * i / 30); Wait(0.03); }
            Wait(0.6);
            Check(list.Open && list.Hover == 1, $"the pointer reaches a window in the list, {list.Hover}");
            Check(dock.Slots[App()].W > DockLayout.Icon + DockLayout.Swell * 0.8, "the icon stays large meanwhile");
            Screen("37-dock-windows-chosen");
            var chosen = list.Titles[1].Window;
            Check(Native.GetForegroundWindow() != chosen, "another window is in front");
            Click(to);
            Wait(1);
            Check(Native.GetForegroundWindow() == chosen && !list.Open, "a click goes to the window and closes the list");

            // A minimized window comes back.
            Away();
            ShowWindow(chosen, 6);
            Wait(1);
            at = dock.Middle(App());
            SetCursorPos(at.X, at.Y);
            Wait(1);
            var row = list.Titles.ToList().FindIndex(r => r.Window == chosen);
            Check(list.Open && row >= 0, "a minimized window is in the list");
            Click(list.Middle(row));
            Wait(1);
            Check(!Native.IsIconic(chosen), "a click brings a minimized window back");

            Away();
            SetCursorPos(at.X, at.Y);
            Wait(1);
            Check(list.Open, "the list opens again");
            Click(dock.Middle(App()), true);
            Wait(0.5);
            Check(!list.Open && dock.Menu!.IsOpen, "a right click opens the menu instead");
            Pointed(dock, App());
            Screen("38-dock-menu-after-windows");
            dock.Menu!.IsOpen = false;
            Away();
            at = dock.Middle(App());
            SetCursorPos(at.X, at.Y);
            Wait(1);
            Check(list.Open);
            Away();
            Check(!list.Open, "the list goes away with the pointer");
        }
        finally
        {
            foreach (var m in more) m.Kill();
            SetCursorPos(900, 300);
            Wait(0.8);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfoW(uint action, uint size, string path, uint flags);

    /// <summary>Dark marks and letters on a light wallpaper.</summary>
    private static void LightWallpaper(MainDock dock)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var before = key?.GetValue("WallPaper") as string ?? "";
        var was = dock.Bright;
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xff, 0xf4, 0xe2), Color.FromRgb(0xdc, 0xec, 0xf8), 20), null, new(0, 0, 1600, 900));
        var image = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        Save(image, "light-wallpaper");
        // The file of Windows always has the same name, so an old picture could be shown again.
        for (var i = 0; i < 4; i++)
        {
            SystemParametersInfoW(20, 0, Path.GetFullPath(Path.Combine(output, "light-wallpaper.png")), 3);
            Wait(8, () => dock.Bright);
            Check(dock.Bright, $"dark marks on a light wallpaper, time {i}");
            if (i == 0)
            {
                Wait(0.5);
                OnWallpaper(dock, "32-dock-light");
            }
            SystemParametersInfoW(20, 0, before, 3);
            Wait(8, () => dock.Bright == was);
            Check(dock.Bright == was, $"as before with the first wallpaper, time {i}");
        }
        // While another application reads the last copy, Windows can not make a new one and shows only a color.
        if (DockArt.Wallpaper is { } copy && copy.EndsWith("TranscodedWallpaper", StringComparison.Ordinal))
        {
            var last = DockArt.Stamp(copy);
            using (new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                SystemParametersInfoW(20, 0, Path.GetFullPath(Path.Combine(output, "light-wallpaper.png")), 3);
                Wait(8, () => DockArt.Wallpaper is null && DockArt.Glass is null);
                Wait(1);
                Say($"  without a copy: bright {dock.Bright}, color {SystemColors.DesktopColor}, another copy {DockArt.Stamp(copy) != last}");
                Check(DockArt.Stamp(copy) == last && DockArt.Glass is null && !dock.Bright, "white marks on the black desktop when Windows made no copy");
            }
            SystemParametersInfoW(20, 0, before, 3);
            Wait(8, () => dock.Bright == was);
            Check(dock.Bright == was, "as before after that");
        }
    }

    /// <summary>The Windows logo has the same room on both sides, and above and below.</summary>
    private static void Centered(MainDock dock, string when)
    {
        var (left, right, up, down) = dock.Around;
        Check(Math.Abs(left - right) <= 1.5 && Math.Abs(up - down) <= 1.5, $"the Windows logo is in the middle {when}: {left:0.0} | {right:0.0}, {up:0.0} | {down:0.0}");
    }

    /// <summary>A Dock with two applications in every size, where the Windows button is always near the pointer.</summary>
    private static void SmallDock(Kitty kitty, MainDock dock)
    {
        Settings.Now.DockClock = false;
        Settings.Now.DockItems = [.. Apps.Standard().Take(2)];
        foreach (var size in new[] { 100, 85, 70, 60 })
        {
            Settings.Now.DockSize = size;
            SetCursorPos(900, 300);
            kitty.Apply();
            Wait(0.8);
            Centered(dock, $"at {size}%");
            if (size is 100 or 60) OnWallpaper(dock, $"39-dock-small-{size}");
            foreach (var i in new[] { 0, 2 })
            {
                var at = dock.Middle(i);
                SetCursorPos(at.X, at.Y);
                Wait(0.6);
                Centered(dock, $"at {size}% with the pointer on item {i}");
                if (size is 100 or 60) OnWallpaper(dock, $"39-dock-small-{size}-{i}");
            }
        }
        var (left, right, up, down) = dock.Around;
        Say($"  Windows logo at 60%: {left:0.0} | {right:0.0}, {up:0.0} | {down:0.0} pixels");
        SetCursorPos(900, 300);
        Settings.Now.DockSize = 100;
        Settings.Now.DockItems = null;
        Settings.Now.DockClock = true;
        kitty.Apply();
        Wait(0.6);
    }

    /// <summary>Used instead of the real folder.</summary>
    public static string? Downloads { get; private set; }

    /// <summary>The newest downloads above their folder, a click elsewhere, and a file dragged into another window.</summary>
    private static void DownloadList(Kitty kitty, MainDock dock)
    {
        Check(dock.Items.All(i => i.Kind != MainDock.Kind.Downloads), "the downloads are not in the Dock while they are switched off");
        Downloads = Path.Combine(output, "sample-downloads");
        Directory.CreateDirectory(Downloads);
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x5a, 0xb0, 0xf0), Color.FromRgb(0xff, 0xd9, 0xa0), 90), null, new(0, 0, 640, 420));
            g.DrawEllipse(Paint.Brush(0x3f8f5a), null, new(320, 470), 420, 190);
        }
        var photo = new RenderTargetBitmap(640, 420, 96, 96, PixelFormats.Pbgra32);
        photo.Render(visual);
        var now = DateTime.Now;
        (string Name, int Kilobytes, double Minutes)[] sample = [("운영체제_과제3.pdf", 1229, 0), ("여행사진.jpg", 0, 20), ("5주차_강의자료_최종본_수정_진짜마지막_배포용.pptx", 8294, 170), ("자기소개서_초안.docx", 48, 1500), ("프로젝트_자료.zip", 25600, 1600), ("오래된 파일.txt", 1, 90000), ("받는 중.zip.crdownload", 5, 0)];
        foreach (var (name, kilobytes, minutes) in sample)
        {
            var path = Path.Combine(Downloads, name);
            if (kilobytes > 0) File.WriteAllBytes(path, new byte[kilobytes * 1024]);
            else
            {
                using var file = File.Create(path);
                new JpegBitmapEncoder { Frames = { BitmapFrame.Create(photo) } }.Save(file);
            }
            File.SetCreationTime(path, now.AddMinutes(-minutes));
            File.SetLastWriteTime(path, now.AddMinutes(-minutes));
        }
        Settings.Now.DockClock = false;
        Settings.Now.DockDownloads = true;
        SetCursorPos(900, 300);
        kitty.Apply();
        Wait(0.8);
        var list = dock.Files;
        int Folder() => dock.Items.ToList().FindIndex(i => i.Kind == MainDock.Kind.Downloads);
        var drop = new Border { Background = Brushes.LightSteelBlue, AllowDrop = true };
        var target = new WidgetWindow("DeskKitty-Drop", drop, Level.Top) { Transient = true };
        try
        {
            Check(Folder() == dock.Items.Count - 2, "the folder is beside the Recycle Bin");
            var at = dock.Middle(Folder());
            if (At(at) != dock.Window.Handle)
            {
                Say($"  not checked: {ClassOf(At(at))} covers the Dock");
                return;
            }
            Click(at);
            var asked = System.Diagnostics.Stopwatch.StartNew();
            Wait(3, () => list.Open);
            Say($"  the list of downloads opened {(list.Open ? $"after {asked.ElapsedMilliseconds} ms" : "not at all")}");
            Wait(0.6);
            Say("  downloads: " + string.Join(", ", list.Files.Select(f => $"{f.Name} ({f.Details(DateTime.Now)})")));
            Check(list.Open && list.Files.Select(f => f.Name).SequenceEqual(sample.Take(5).Select(s => s.Name)), "the five newest files, without one that is not complete");
            if (!list.Open) return;
            Check(Math.Abs(list.Tip - dock.Middle(Folder()).X) <= 3, $"the list points at the folder, {list.Tip:0} and {dock.Middle(Folder()).X}");
            var first = list.Middle(0);
            SetCursorPos(first.X, first.Y);
            Wait(0.8);
            Check(list.Open && list.Hover == 0, "the list stays while the pointer is in it");
            Screen("40-dock-downloads");
            // The space bar shows the file under the pointer, and the arrow keys go on.
            Key(0x20);
            Wait(5, () => PreviewWindow.Now is { Ready: true });
            Check(PreviewWindow.Shown == list.Files[0].Path && list.Open, $"the space bar shows the file under the pointer, {PreviewWindow.Shown}");
            Key(0x28);
            Wait(5, () => PreviewWindow.Now is { Ready: true });
            Check(PreviewWindow.Shown == list.Files[1].Path && PreviewWindow.Now?.File?.Kind == PreviewKind.Picture, $"the arrow key shows the next one, {PreviewWindow.Shown}");
            Check(PreviewWindow.Now is { } above && above.Frame.Bottom - Bubble.Shade <= list.Top, "the preview is above the list");
            Wait(0.3);
            Screen("40-dock-downloads-preview");
            Key(0x1B);
            Check(PreviewWindow.Shown is null && list.Open && kitty.PreviewKeys.Held == "32", $"Esc closes only the preview, {kitty.PreviewKeys.Held}");
            Click(dock.Middle(Folder()));
            Check(!list.Open, "another click on the folder closes the list");
            Click(dock.Middle(Folder()));
            Wait(0.6);
            Check(list.Open, "and one more opens it");
            Click(new() { X = 700, Y = 300 });
            Check(!list.Open && kitty.PreviewKeys.Held == "", $"a click elsewhere closes it, and no key is held: {kitty.PreviewKeys.Held}");

            // Another thread moves the mouse, because dragging waits until the button is released.
            target.Place(new(300, 420, 360, 220));
            target.SetVisible(true);
            string[]? dropped = null;
            var over = 0;
            drop.DragOver += (_, e) =>
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                if (++over == 12) Screen("41-dock-downloads-drag");
            };
            drop.Drop += (_, e) => dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            void Pull(Native.POINT from, Native.POINT to) => System.Threading.Tasks.Task.Run(() =>
            {
                SetCursorPos(from.X, from.Y);
                System.Threading.Thread.Sleep(200);
                mouse_event(2, 0, 0, 0, 0);
                for (var i = 1; i <= 40; i++)
                {
                    System.Threading.Thread.Sleep(20);
                    SetCursorPos(from.X + (to.X - from.X) * i / 40, from.Y + (to.Y - from.Y) * i / 40);
                }
                for (var i = 0; i < 20; i++)
                {
                    System.Threading.Thread.Sleep(40);
                    SetCursorPos(to.X + i % 2, to.Y);
                }
                mouse_event(4, 0, 0, 0, 0);
            });
            Click(dock.Middle(Folder()));
            Wait(0.8);
            Check(list.Open);
            Pull(list.Middle(1), new() { X = 480, Y = 520 });
            Wait(6, () => dropped is not null);
            Wait(0.5);
            var photoPath = Path.Combine(Downloads, "여행사진.jpg");
            Check(dropped is [var one] && one == photoPath, $"the file arrives in the other window, {dropped?.FirstOrDefault()}");
            Check(File.Exists(photoPath) && !list.Open && !list.Dragging, "the file is still in the folder, and the list is closed");

            Click(dock.Middle(Folder()), true);
            Check(dock.Menu!.IsOpen && dock.Menu.Items.OfType<MenuItem>().Any(i => (string)i.Header == "다운로드 폴더 보이기"), "a right click has the option to hide it");
            dock.Menu.IsOpen = false;
            Wait(0.4);
            foreach (var path in Directory.GetFiles(Downloads)) File.Delete(path);
            Click(dock.Middle(Folder()));
            Wait(0.8);
            Check(list.Open && list.Files.Count == 0, "an empty folder says so");
            Screen("42-dock-downloads-empty");
        }
        finally
        {
            target.Close();
            Settings.Now.DockDownloads = false;
            Settings.Now.DockClock = true;
            SetCursorPos(900, 300);
            kitty.Apply();
            Wait(0.6);
            Check(!list.Open, "without the folder there is no list");
            Directory.Delete(Downloads, true);
            Downloads = null;
        }
    }

    /// <summary>Logos of Store apps are large enough, with a picture of every one before and after.</summary>
    private static void StoreLogos()
    {
        // What Windows 10 gives for its settings: a small white drawing on a blue square.
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle(Paint.Brush(0x0078d7), null, new(0, 0, 256, 256));
            g.DrawEllipse(null, Paint.Line(Paint.White, 1, 14), new(128, 128), 24, 24);
        }
        var plate = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        plate.Render(visual);
        Check(DockArt.Plated(plate) is { Width: > 55 and < 70 }, $"a small drawing on a square is noticed, {DockArt.Plated(plate)}");

        var apps = Apps.Installed().Where(a => Apps.Target(a.Item).Package is not null).ToList();
        var rows = new List<(string Name, ImageSource Before, ImageSource After)>();
        foreach (var (name, item) in apps)
        {
            if (Shell.Icon(item, 256) is not BitmapSource before || DockArt.Tile(item) is not BitmapSource after) continue;
            var plated = DockArt.Plated(before);
            Say($"  {name}: {(plated is { } d ? $"drawing of {d.Width} on a square" : "no square")}, {Path.GetFileName(Apps.Logo(item)) ?? "no logo"}");
            if (plated is null) continue;
            rows.Add((name, before, after));
            Check(DockArt.Plated(after) is not { } small || Math.Max(small.Width, small.Height) > 256 * 0.5, $"the drawing of {name} is large enough");
        }
        Say($"  {apps.Count} Store apps, {rows.Count} on a square");
        if (rows.Count == 0) return;
        var sheet = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(sheet, BitmapScalingMode.HighQuality);
        using (var g = sheet.RenderOpen())
        {
            g.DrawRectangle(Paint.Brush(0x6b5548), null, new(0, 0, 900, 90 * ((rows.Count + 2) / 3)));
            for (var i = 0; i < rows.Count; i++)
            {
                double x = i % 3 * 300 + 12, y = i / 3 * 90 + 13;
                g.DrawImage(rows[i].Before, new(x, y, 64, 64));
                g.DrawImage(rows[i].After, new(x + 76, y, 64, 64));
                g.Label(rows[i].Name, x + 150, y + 32, 13, FontWeights.Medium, max: 135);
            }
        }
        var image = new RenderTargetBitmap(1800, 180 * ((rows.Count + 2) / 3), 192, 192, PixelFormats.Pbgra32);
        image.Render(sheet);
        Save(image, "43-store-logos");
    }

    /// <summary>With more icons than fit, both ends stay on the screen wherever the pointer is.</summary>
    private static void FullDock(Kitty kitty, MainDock dock)
    {
        Settings.Now.DockItems = [.. Apps.Standard().Concat(Apps.Installed().Select(a => a.Item)).Distinct().Take(34)];
        kitty.Apply();
        Wait(1);
        var d = Displays.Primary;
        Check(dock.Scale < Settings.Now.DockSize / 100.0, $"the Dock is full, scale {dock.Scale:0.00}");
        double Wide() => dock.Window.Frame.W / dock.Scale;
        var small = dock.Items.Where(i => i.Kind == MainDock.Kind.App && Shell.Icon(i.Icon, 256) is BitmapSource b && DockArt.Framed(b)).ToList();
        Say($"  small icons: {string.Join(", ", small.Select(i => i.Name))}");
        foreach (var item in small) Check(DockArt.Tile(item.Icon) is BitmapSource b && !DockArt.Framed(b), $"the icon of {item.Name} is large enough");
        SetCursorPos((int)(d.Frame.MidX * d.Scale), (int)(d.Frame.MidY * d.Scale)); // Icons near the pointer push the others aside.
        Wait(0.7);
        var (first, last) = (dock.Middle(0), dock.Middle(dock.Items.Count - 1));
        for (var i = 0; i <= 8; i++)
        {
            SetCursorPos(first.X + (last.X - first.X) * i / 8, first.Y);
            Wait(0.5);
            var slots = dock.Slots;
            var (from, to) = (slots[0].X - MainDock.Pad, slots[^1].X + slots[^1].W + MainDock.Pad);
            Check(from >= 0 && to <= Wide(), $"both ends are on the screen with the pointer at {i} of 8: {from:0} to {to:0} of {Wide():0}");
            var end = dock.Window.Frame.X + to * dock.Scale;
            Check(end <= d.Frame.Right - dock.Corner.Room + 1, $"beside the clock, {end:0}");
            if (i == 0) Check(slots[0].W == DockLayout.Icon && slots[2].W > DockLayout.Icon + 4, $"icons beside the Start button grow, but not the button itself, {slots[2].W:0}");
            Centered(dock, $"in a full Dock with the pointer at {i} of 8");
            if (i is 0 or 4) OnWallpaper(dock, i == 0 ? "26-dock-full-start" : "27-dock-full");
            if (i == 4)
            {
                Check(slots.Max(s => s.W) is var most && slots.Any(s => s.W < most && s.W > DockLayout.Icon), "the icons have grown");
                Screen("28-dock-full-screen");
            }
        }
        Say($"  {dock.Items.Count} items, scale {dock.Scale:0.00}, {d.Frame.W} wide");
        SetCursorPos(first.X, first.Y - 400);
        Settings.Now.DockItems = null;
        Settings.Now.DockClock = false;
        kitty.Apply();
        Wait(0.6);
        Check(!dock.Corner.Window.IsVisible, "the clock goes away again");
    }

    private static void HidesByItself(Kitty kitty, MainDock dock, (nint State, Box Work) before)
    {
        var d = Displays.Primary;
        SetCursorPos(900, 300);
        Settings.Now.DockAutoHide = true;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return !dock.Window.IsVisible && Displays.Primary.Work.Bottom == Displays.Primary.Frame.Bottom; });
        Check(!dock.Window.IsVisible && Displays.Primary.Work.Bottom == Displays.Primary.Frame.Bottom, $"hidden, work {Displays.Primary.Work}");
        SetCursorPos((int)(d.Frame.MidX * d.Scale), (int)(d.Frame.Bottom * d.Scale) - 1);
        Wait(1);
        Check(dock.Visible && !TaskbarShown, "the Dock comes up at the lower edge");
        Screen("23-dock-edge");
        SetCursorPos(900, 300);
        Wait(1.2);
        Check(!dock.Window.IsVisible, "the Dock goes away again");

        Settings.Now.DockAutoHide = false;
        Settings.Now.DockTaskbar = true;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return TaskbarShown && dock.Visible && dock.Window.Frame.Bottom < Displays.Primary.Frame.Bottom - 20; });
        Wait(0.5);
        Check(TaskbarShown && dock.Window.Frame.Bottom < Displays.Primary.Frame.Bottom - 20, $"above the visible taskbar, {dock.Window.Frame}");
        Screen("24-dock-and-taskbar");

        Settings.Now.DockTaskbar = Settings.Now.BottomDock = false;
        Settings.Now.DockItems = null;
        kitty.Apply();
        Wait(4, () => { kitty.CheckDisplays(); return TaskbarShown && Displays.Primary.Work == before.Work; });
        Check(!dock.Window.IsVisible && TaskbarShown && Taskbar.State == before.State && Displays.Primary.Work == before.Work, $"as before, {Taskbar.State} {Displays.Primary.Work}");
        Check(!File.Exists(Store.At("taskbar.json")));
    }

    /// <summary>Ends a program that stands for DeskKitty and lets the second process do its work.</summary>
    private static void TaskbarReturns()
    {
        var before = Taskbar.State;
        using var app = Process.Start(new ProcessStartInfo("cmd.exe", "/k") { UseShellExecute = false, CreateNoWindow = true })!;
        Taskbar.Hide();
        var bin = DesktopBin.Hidden;
        DesktopBin.Hide();
        // The Dock, which has stopped by now, keeps the taskbar away while Windows arranges the desktop.
        Wait(1.5, () => { Taskbar.Keep(); return false; });
        Check(!TaskbarShown);
        var note = Store.At("taskbar.json");
        using var guard = Process.Start(Environment.ProcessPath!, [Taskbar.Watch, $"{app.Id}", note])!;
        Wait(2);
        Check(!guard.HasExited && !TaskbarShown, "it waits");
        app.KillAll();
        Wait(8, () => guard.HasExited);
        Check(guard.HasExited && TaskbarShown && Taskbar.State == before && !File.Exists(note), $"the taskbar is back, {before} {Taskbar.State}");
        Check(DesktopBin.Hidden == bin && !File.Exists(Store.At(DesktopBin.File)), "the Recycle Bin is back");
        Taskbar.Show();
    }

    /// <summary>Adds sample categories.</summary>
    private static void Tap(Tile tile, Rect at)
    {
        // Same path as a click without moving the real pointer.
        typeof(Tile).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(tile, [new Point(at.X + at.Width / 2, at.Y + at.Height / 2)]);
    }

    private static void Categories(Kitty kitty)
    {
        var list = kitty.Daily;
        var general = kitty.Todos.Open.Count;
        var before = kitty.Frames;
        Check(!kitty.Window(Piece.Today).IsVisible, "today's list starts switched off");
        Settings.Now.Show(Piece.Today, true);
        kitty.Apply();
        Wait(0.5);
        Check(kitty.Window(Piece.Today).IsVisible && kitty.Window(Piece.Reminders).IsVisible, "both lists are visible");
        foreach (var k in Pieces.Kinds.Where(k => k != Piece.Today)) Check(kitty.Frames[k] == before[k], $"{k} stays in place");
        Placed(kitty);
        Screen("15-today-empty");
        var study = Samples.Group(list);
        for (var i = 0; i < 12; i++) list.Add($"예시 {i + 1}", null, study);
        kitty.Today.InvalidateVisual();
        Wait(0.4);
        Check(kitty.Today.Scrolls, "a long list scrolls");
        list.Items.RemoveAll(i => i.Title.StartsWith("예시"));
        kitty.Today.InvalidateVisual();
        Wait(0.3);
        var item = list.Today(DateTime.Today)[0].Items[0];
        Check(kitty.Today.Spot(item) is not null && kitty.Today.Spot(Part.Write) is not null, "check box and plus button");
        Tap(kitty.Today, kitty.Today.Spot(item)!.Value);
        Wait(0.3);
        Check(item.Done?.Date == DateTime.Today && kitty.Today.Spot(item) is not null, "checked on the widget and still shown");
        Check(File.ReadAllText(Store.At("today.json")).Contains("학교 공부") && !(File.Exists(Store.At("todo.json")) && File.ReadAllText(Store.At("todo.json")).Contains("학교 공부")), "saved apart from the general list");
        Tap(kitty.Today, kitty.Today.Spot(item)!.Value);
        Check(item.Done is null, "unchecked again");
        Days(kitty, study);
        kitty.OpenToday();
        Wait(0.6);
        Check(kitty.DailyWindow is { IsVisible: true }, "the window opens");
        kitty.DailyWindow!.Add("도서관 가기");
        Check(list.Items[^1] is { Title: "도서관 가기" } added && added.Group == study.Id, "added to that category");
        Check(kitty.Todos.Open.Count == general && !kitty.Todos.Grouped, "the general list is unchanged");
        Wait(0.4);
        Screen("15-today");
        CategorySheet(kitty);

        // Move an item to the general list and back through the real menus.
        var moving = list.Items[^1];
        Choose(kitty.DailyWindow, "도서관 가기 날짜와 분류", "‘일정’으로 옮기기");
        Check(kitty.Todos.Items.Contains(moving) && !list.Items.Contains(moving) && moving.Group is null, "moved to the general list");
        moving.Created = DateTime.Today.AddDays(-9);
        kitty.DailyWindow.Hide();
        kitty.OpenTodos();
        Wait(0.5);
        Screen("16-general");
        Choose(kitty.TodoWindow!, "도서관 가기 날짜와 옮기기", "‘To do list’로 옮기기");
        Check(!kitty.Todos.Items.Contains(moving) && list.Items.Contains(moving) && moving.Created.Date == DateTime.Today, "and back to today");
        Check(File.ReadAllText(Store.At("today.json")).Contains("도서관 가기") && !File.ReadAllText(Store.At("todo.json")).Contains("도서관 가기"), "both files are saved");
        kitty.TodoWindow!.Hide();
        kitty.Apply();
    }

    /// <summary>Writing in the widget, the arrows, the calendar and moving items to another day.</summary>
    private static void Days(Kitty kitty, TodoGroup study)
    {
        var list = kitty.Daily;
        var tile = kitty.Today;
        var composer = kitty.Composer;
        var day = DateTime.Today;
        var kept = list.Items.ToList();
        void Part(Part part)
        {
            Tap(tile, tile.Spot(part)!.Value);
            Wait(0.4);
        }
        // Any program can take the keyboard at any time, and GitHub's own consoles do. That closes the text box, as
        // it should, so it is opened again. Nothing can come between a look at Writing and the next line.
        void Open()
        {
            for (var i = 0; i < 10 && !kitty.Writing; i++) Part(DeskKitty.Part.Write);
        }
        void Plus() => Tap(tile, tile.Spot(DeskKitty.Part.Write)!.Value);
        void Enter(string text)
        {
            Open();
            composer.Input.Text = text;
            Plus();
        }
        void LoseKeyboard()
        {
            typeof(Window).GetMethod("OnDeactivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(kitty.Window(Piece.Today), [EventArgs.Empty]);
            Wait(0.4);
        }
        static void Push(Button b) => b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        // A small widget has to scroll to an item first.
        bool Has(TodoItem item)
        {
            tile.Reveal(item);
            Wait(0.2);
            return tile.Spot(item) is not null;
        }

        // The plus button opens the text box, enters the text and closes the empty box.
        var corner = tile.Spot(DeskKitty.Part.Write);
        list.Items.Clear();
        kitty.Apply();
        Wait(0.3);
        Screen("15-today-nothing");
        Open();
        Check(kitty.Writing && composer.Chosen == study && composer.ActualHeight == composer.Room, $"the text box opens: {composer.ActualHeight}");
        Check(composer.Input.IsKeyboardFocused, "ready to type");
        Check(kitty.DailyWindow is not { IsVisible: true } && tile.Spot(DeskKitty.Part.Write) == corner, "in the widget, and plus stays in place");
        Screen("15-today-writing");
        Enter(" 단어 외우기 ");
        Check(list.Items is [{ Title: "단어 외우기" } written] && written.Group == study.Id && composer.Blank && kitty.Writing, "written, and ready for the next one");
        Wait(0.4);
        Open();
        Press(composer, "수영");
        Enter("물안경 찾기");
        Check(list.Items.Count == 2 && list.GroupOf(list.Items[1])?.Name == "수영", "written into the chosen category");
        Check(File.ReadAllText(Store.At("today.json")).Contains("물안경 찾기"), "saved at once");
        for (var i = 0; i < 12; i++)
        {
            if (i is 4 or 11) LoseKeyboard();
            Enter($"이어 적기 {i}");
            Check(list.Items[^1].Title == $"이어 적기 {i}", $"written: {i}");
            Wait(0.4);
            Check(tile.Spot(list.Items[^1]) is not null, $"the new item is scrolled into view: {i}");
        }
        Screen("15-today-written");
        Open();
        Plus();
        Check(!kitty.Writing && !kitty.Window(Piece.Today).TakesKeyboard, "an empty box closes");
        Open();
        composer.Input.Text = "적다 만 일";
        composer.Stop();
        Check(!kitty.Writing, "Esc closes the box");
        Open();
        Check(composer.Input.Text == "적다 만 일", "an unfinished text is kept");
        LoseKeyboard();
        Check(!kitty.Writing && composer.Input.Text == "적다 만 일", "also when another program takes the keyboard");
        composer.Input.Clear();
        Open();
        composer.Stop();

        // Earlier days show what was written on them.
        list.Items.Clear();
        list.Items.AddRange(kept);
        var late = list.Add("도서관 책 반납", null, study)!;
        var open = list.Add("새 화분 고르기", null, list.Groups[1])!;
        (late.Created, late.Done, open.Created) = (day.AddDays(-1).AddHours(10), DateTime.Now, day.AddDays(-1).AddHours(11));
        kitty.Apply();
        Wait(0.3);
        Check(!Has(late) && !Has(open) && Has(kept[0]) && Has(kept[^1]), "today only has its own items");
        Part(DeskKitty.Part.Next);
        Check(tile.Shown == day.AddDays(1) && !Has(kept[0]) && tile.Spot(DeskKitty.Part.Write) is not null, "tomorrow can be planned");
        Open();
        Enter("내일 챙길 준비물");
        var plan = list.Items[^1];
        Check(plan.Title == "내일 챙길 준비물" && plan.Created.Date == day.AddDays(1) && tile.Shown == day.AddDays(1), "written on tomorrow");
        Wait(0.3);
        Screen("15-today-tomorrow");
        composer.Stop();
        Part(DeskKitty.Part.Previous);
        Wait(0.2);
        Check(tile.Shown is null && !Has(plan) && Has(kept[0]), "today does not have it yet");
        list.Items.Remove(plan);
        kitty.Apply();
        Wait(0.2);
        var arrow = tile.Spot(DeskKitty.Part.Previous);
        Part(DeskKitty.Part.Previous);
        Check(tile.Shown == day.AddDays(-1) && tile.Spot(DeskKitty.Part.Previous) == arrow && !tile.Scrolled, "the day before, from the top");
        Check(Has(late) && Has(open) && !Has(kept[0]) && tile.Spot(DeskKitty.Part.Write) is null, "with its items and no plus button");
        Screen("15-today-before");

        // The calendar chooses a day with one click.
        var asked = 0;
        void Answer(Action<DaySheet> steps) => OnDay = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            asked++;
            Wait(0.4);
            try { steps(s); }
            finally { if (s.IsVisible) Push(s.Cancel); }
        });
        Answer(s =>
        {
            Check(s.Day(day.AddDays(-1)).IsKeyboardFocused && (string)s.Accept.Content == "오늘", "opens at the shown day");
            Check(s.Days.All(b => b.IsEnabled), "every day can be chosen");
            Check(System.Windows.Automation.AutomationProperties.GetName(s.Day(day.AddDays(-1))).EndsWith("할 일 있음"), "days with items are marked");
            var bounds = new Rect(0, 0, s.ActualWidth, s.ActualHeight);
            Check(bounds.Contains(s.Cancel.TransformToAncestor(s).TransformBounds(new(s.Cancel.RenderSize))), "everything fits");
            Screen("15-today-calendar");
            Press(s, "이전 달");
            Wait(0.2);
            Push(s.Days.First(b => ((DateTime)b.Tag).Day == 15));
        });
        Part(DeskKitty.Part.Date);
        Check(tile.Shown is { Day: 15 } far && far < day, $"chosen: {tile.Shown}");
        Answer(s => Push(s.Accept));
        Part(DeskKitty.Part.Date);
        Check(tile.Shown is null, "back to today");

        // The window follows the day, and an item moves from its menu.
        Part(DeskKitty.Part.Previous);
        kitty.OpenToday();
        Wait(0.5);
        Screen("15-today-before-window");
        Choose(kitty.DailyWindow!, "새 화분 고르기 날짜와 분류", "오늘로 옮기기");
        Check(open.Created.Date == day && tile.Shown == day.AddDays(-1) && !Has(open), "moved to today");
        Answer(s =>
        {
            if (s.Days.All(b => (DateTime)b.Tag != day.AddDays(-2))) Press(s, "이전 달");
            Push(s.Day(day.AddDays(-2)));
        });
        Choose(kitty.DailyWindow!, "도서관 책 반납 날짜와 분류", "날짜 옮기기…");
        Check(late.Created.Date == day.AddDays(-2) && late.Done is not null, "a finished item moves too");
        kitty.ShowDay(day);
        Choose(kitty.DailyWindow!, "새 화분 고르기 날짜와 분류", "내일로 옮기기");
        Check(open.Created.Date == day.AddDays(1) && !Has(open), "moved to tomorrow");
        kitty.ShowDay(day.AddDays(1));
        Wait(0.4);
        Check(Has(open), "and shown there");
        Screen("15-today-tomorrow-window");
        kitty.ShowDay(day.AddDays(-1));
        Check(asked == 3 && kitty.DailyWindow!.IsVisible, "three calendars");
        kitty.DailyWindow!.Add("오늘 새로 적은 일");
        Check(tile.Shown is null && list.Items[^1].Created.Date == day, "a new item goes back to today");
        OnDay = null;
        kitty.DailyWindow!.Hide();
        list.Items.Clear();
        list.Items.AddRange(kept);
        kitty.Apply();
        Wait(0.3);
    }

    /// <summary>Blank and repeated names, a chosen color, cancel and renaming.</summary>
    private static void CategorySheet(Kitty kitty)
    {
        var list = kitty.Daily;
        var window = kitty.DailyWindow!;
        static void Press(Button b) => b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var shown = 0;
        void Answer(Action<GroupSheet> steps) => OnGroup = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            shown++;
            Wait(0.4);
            try { steps(s); }
            finally { if (s.IsVisible) Press(s.Cancel); }
        });
        Answer(s =>
        {
            Check(s.Input.IsKeyboardFocusWithin && !s.Accept.IsEnabled && s.Tint == 0xc9b3ff, "starts empty with an unused color");
            Check(Math.Abs(s.CaretGap) < 2, $"the caret starts at the hint, {s.CaretGap:0.0}");
            Press(s.Accept);
            Check(s.IsVisible, "an empty name is refused");
            Screen("16-new-category");
            s.Input.Text = " 수영 ";
            Press(s.Accept);
            Check(s.IsVisible && !s.Accept.IsEnabled && s.Warning.Length > 0, "a repeated name is refused");
            Wait(0.2);
            Screen("16-new-category-repeated");
        });
        window.NewGroup();
        Check(list.Groups.Count == 3, "cancel adds nothing");
        Answer(s =>
        {
            s.Input.Text = "장보기";
            s.Input.CaretIndex = 3;
            s.Swatches[4].IsChecked = true;
            Check(s.Swatches.Count(w => w.IsChecked == true) == 1 && s.Accept.IsEnabled && s.Warning.Length == 0, "one color is chosen");
            Wait(0.2);
            Screen("16-new-category-typed");
            Press(s.Accept);
        });
        window.NewGroup();
        Check(list.Groups is [.., { Name: "장보기", Color: 0xffdf92 }] && list.Groups.Count == 4, "added with its color");
        var group = list.Groups[^1];
        Answer(s =>
        {
            Check(s.Input.Text == "장보기" && s.Tint == 0xffdf92 && s.Accept.IsEnabled, "shows the current name and color");
            s.Input.Text = "마트 가기";
            s.Swatches[6].IsChecked = true;
            Press(s.Accept);
        });
        Choose(window, "장보기 분류 설정", "이름과 색 바꾸기…");
        Wait(0.4);
        Check(group.Name == "마트 가기" && group.Color == 0xa9ecdd && File.ReadAllText(Store.At("today.json")).Contains("마트 가기"), "renamed and saved");
        Check(shown == 3 && window.IsVisible && window.Content is Decorator { Child.Opacity: 1 }, "the window is back to normal");
        OnGroup = null;
        list.RemoveGroup(group);
        window.Reload();
    }

    /// <summary>Pick any day for a new item and an existing one, by mouse and keyboard.</summary>
    private static void AnyDate(Kitty kitty)
    {
        const string calendar = "달력에서 고르기…";
        static void Push(Button b) => b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var shown = 0;
        void Answer(Action<DaySheet> steps) => OnDay = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            shown++;
            Wait(0.4);
            try { steps(s); }
            finally { if (s.IsVisible) Push(s.Cancel); }
        });
        void Touch(DaySheet s, Button button)
        {
            var spot = Pixel(button, button.ActualWidth / 2, button.ActualHeight / 2);
            if (At(spot) == s.Handle) { Click(spot); return; }
            Say($"  not checked: {ClassOf(At(spot))} covers the calendar");
            Push(button);
            Wait(0.2);
        }
        kitty.OpenTodos();
        Wait(0.5);
        var window = kitty.TodoWindow!;
        var today = DateTime.Today;
        var target = new DateTime(today.Year, today.Month, 15).AddMonths(1);
        Answer(s =>
        {
            Check(s.Month == $"{today.Year}년 {today.Month}월" && s.Day(today).IsKeyboardFocused, "starts at today");
            Check(s.Days.All(b => b.ActualWidth >= 40 && b.ActualHeight >= 36), "days are easy to click");
            var bounds = new Rect(0, 0, s.ActualWidth, s.ActualHeight);
            Check(bounds.Contains(s.Cancel.TransformToAncestor(s).TransformBounds(new(s.Cancel.RenderSize))), "everything fits");
            Screen("18-calendar");
            Press(s, "다음 달");
            Wait(0.2);
            Check(s.Month == $"{target.Year}년 {target.Month}월", "next month");
            Check(!s.Accept.IsEnabled, "nothing is chosen yet");
            Touch(s, s.Day(target));
            Check(s.IsVisible && s.Accept.IsEnabled && s.Summary.Contains("15일"), $"one day is chosen: {s.Summary}");
            Touch(s, s.Accept);
        });
        Choose(window, "새 일정 날짜", calendar);
        Check(System.Windows.Input.Keyboard.FocusedElement is TextBox && window.IsKeyboardFocusWithin, "typing continues after choosing");
        window.Add("치과 예약");
        var item = kitty.Todos.Items[^1];
        Check(item.Title == "치과 예약" && item.When == new Dates(target), $"the new item is due {item.When}");
        Check(File.ReadAllText(Store.At("todo.json")).Contains($"{target:yyyy-MM-dd}"), "the date is saved");

        Answer(s =>
        {
            Check(s.Month == $"{target.Year}년 {target.Month}월" && s.Day(target).IsKeyboardFocused, "opens at the current date");
            Push(s.Day(target.AddDays(1)));
            Push(s.Cancel);
        });
        Choose(window, "치과 예약 날짜와 옮기기", calendar);
        Check(item.When == new Dates(target), "cancel keeps the date");

        item.Title = "강릉 여행";
        window.Reload();
        Answer(s =>
        {
            Touch(s, s.Day(target.AddDays(2)));
            Touch(s, s.Day(target));
            Check(s.Summary.Contains("마지막 날"), "an earlier day starts again");
            Screen("18-calendar-chosen");
            Touch(s, s.Day(target.AddDays(2)));
            Check(s.IsVisible && s.Summary.EndsWith("3일간"), $"three days: {s.Summary}");
            Screen("18-calendar-range");
            Touch(s, s.Accept);
        });
        Choose(window, "강릉 여행 날짜와 옮기기", calendar);
        Check(item.When == new Dates(target, target.AddDays(2)), $"a period: {item.When}");
        Check(File.ReadAllText(Store.At("todo.json")).Contains($"{target.AddDays(2):yyyy-MM-dd}"), "the last day is saved");
        Wait(0.4);
        Screen("18-calendar-added");

        var later = target.AddMonths(1).AddDays(8);
        Answer(s =>
        {
            if (At(Middle(s)) == s.Handle)
            {
                foreach (byte key in new byte[] { 0x22, 0x27, 0x28 }) Key(key); // Page Down, Right, Down
                Check(s.IsVisible && s.Day(later).IsKeyboardFocused, "keys move through the calendar");
                foreach (byte key in new byte[] { 0x0D, 0x27, 0x0D, 0x0D }) Key(key); // Enter, Right, Enter, Enter
            }
            else
            {
                Press(s, "다음 달");
                foreach (var b in new[] { s.Day(later), s.Day(later.AddDays(1)), s.Accept }) Push(b);
            }
        });
        Choose(window, "강릉 여행 날짜와 옮기기", calendar);
        Check(item.When == new Dates(later, later.AddDays(1)), $"changed to {item.When}");
        Check(shown == 4 && window.IsVisible && window.Content is Decorator { Child.Opacity: 1 }, "the window is back to normal");
        OnDay = null;
        kitty.Todos.Items.Remove(item);
        window.Reload();
        window.Hide();
        kitty.Apply();
    }

    private static void Press(DependencyObject window, string button)
    {
        IEnumerable<Button> Buttons(DependencyObject from)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = VisualTreeHelper.GetChild(from, i);
                if (child is Button b) yield return b;
                foreach (var inner in Buttons(child)) yield return inner;
            }
        }
        var found = Buttons(window).FirstOrDefault(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == button);
        Check(found is not null, $"button {button}");
        found?.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static void Choose(DependencyObject window, string button, string item)
    {
        Press(window, button);
        Wait(0.3);
        var choice = Menu?.Items.OfType<MenuItem>().FirstOrDefault(i => (string)i.Header == item);
        Check(choice is not null, $"menu item {item}");
        choice?.RaiseEvent(new(MenuItem.ClickEvent));
        if (Menu is not null) Menu.IsOpen = false;
        Wait(0.4);
    }

    private static void CategoryHands(Kitty kitty, nint window)
    {
        var list = kitty.Daily;
        var study = list.Groups[0];
        for (var i = 0; i < 12; i++) list.Add($"예시 {i + 1}", null, list.Groups[2]);
        kitty.Today.InvalidateVisual();
        Native.SetWindowPos(window, 0, 60, 640, 700, 360, 0x40);
        Wait(0.5);
        var item = list.Today(DateTime.Today)[0].Items[0];
        Native.POINT Spot(object key)
        {
            var r = kitty.Today.Spot(key)!.Value;
            return Pixel(kitty.Today, r.X + r.Width / 2, r.Y + r.Height / 2);
        }
        if (At(Spot(item)) != kitty.Window(Piece.Today).Handle)
        {
            Say($"  not checked: {ClassOf(At(Spot(item)))} covers the widget");
            Check(ClassOf(At(Spot(item))) == "Windows.UI.Core.CoreWindow", "today's list can be clicked");
        }
        else
        {
            Click(Spot(item));
            Check(item.Done is not null, "a click checks the item");
            Check(kitty.DailyWindow is not { IsVisible: true }, "without opening the window");
            var before = kitty.Today.Spot(item);
            mouse_event(0x800, 0, 0, unchecked((uint)-120), 0);
            Wait(0.4);
            Check(kitty.Today.Spot(item) != before, "the wheel scrolls the card");
            mouse_event(0x800, 0, 0, 240, 0);
            Wait(0.4);
            Check(kitty.Today.Spot(item) == before, "and scrolls back");
            Click(Spot(Part.Write));
            Check(kitty.Writing && kitty.Composer.Input.IsKeyboardFocused, "plus takes the keyboard");
            Key(0x09); // Tab chooses the next category.
            Check(kitty.Composer.Chosen == study, "Tab chooses the category");
            Write("새 과제");
            Key(0x0D);
            Check(list.Items[^1].Title == "새 과제" && list.Items[^1].Group == study.Id, "typed into the chosen category");
            Write("다음 과제");
            Key(0x0D);
            Check(list.Items[^1].Title == "다음 과제" && kitty.Writing, "and the next one");
            Screen("17-today-typed");
            Under(kitty, 0, "while writing in the widget");
            Key(0x1B);
            Check(!kitty.Writing && Native.GetForegroundWindow() != kitty.Window(Piece.Today).Handle, "Esc gives the keyboard back");
            Click(Spot(Part.Write));
            Click(Middle(kitty.Window(Piece.Clock)));
            Say($"  a click on another widget: writing {kitty.Writing}");
            kitty.Composer.Stop();
            list.Items.RemoveAll(i => i.Title.StartsWith("예시"));
            kitty.Today.InvalidateVisual();
            Wait(0.3);
            Under(kitty, 0, "after using categories");
        }
        list.Items.Clear();
        list.Groups.Clear();
        Settings.Now.Today = false;
        kitty.Apply();
        Wait(0.3);
        Check(!kitty.Window(Piece.Today).IsVisible, "switched off again");
    }

    private static MenuItem Group(System.Collections.IEnumerable items, string name) => items.OfType<MenuItem>().First(i => (string)i.Header == name);

    private static void MenusAndDialogs(Kitty kitty)
    {
        SetCursorPos(500, 200);
        kitty.OpenMenu();
        var menu = Menu!;
        Wait(0.5);
        Screen("45-menu");
        foreach (var (name, picture) in new[] { ("위젯 관리", "46-menu-widgets"), ("더 보기", "47-menu-more") })
        {
            var group = Group(menu.Items, name);
            group.IsSubmenuOpen = true;
            Wait(0.5);
            Check(group.IsSubmenuOpen, $"{name} opens beside the menu");
            Screen(picture);
            group.IsSubmenuOpen = false;
            Wait(0.2);
        }
        menu.IsOpen = false;
        Wait(0.3);
        // The cat is at the right end of the taskbar.
        var bar = Displays.Primary;
        var cat = bar.ToPixels(new(bar.Frame.Right - 190, (bar.Work.Bottom + bar.Frame.Bottom) / 2, 1, 1));
        SetCursorPos(cat.Item1, cat.Item2);
        kitty.OpenTray();
        Wait(0.6);
        Screen("49-menu-cat");
        if (bar.Work.Bottom > bar.Frame.Bottom - 8) Say("  not checked: there is no taskbar at the bottom");
        else
        {
            var shape = (Bubble)Menu!.Template.FindName("Shape", Menu);
            var tail = shape.PointToScreen(new(shape.Tip, shape.ActualHeight - 5));
            var edge = bar.ToPixels(new(0, bar.Work.Bottom, 1, 1)).Item2;
            Check(Math.Abs(tail.X - cat.Item1) <= 3 && tail.Y <= edge && tail.Y > edge - 12 * bar.Scale, $"the menu of the cat rises from the taskbar, {tail.X:0},{tail.Y:0} for {cat.Item1},{edge}");
        }
        Menu!.IsOpen = false;
        Wait(0.3);
        // Opening a menu from any item must not throw while building the lists.
        void Walk(ItemsControl c) { foreach (var i in c.Items.OfType<MenuItem>()) { Check(i.Header is string { Length: > 0 }); Walk(i); } }
        Walk(menu);

        kitty.OpenTodos();
        Wait(0.6);
        Check(kitty.TodoWindow!.IsVisible, "to-do window is visible");
        kitty.TodoWindow.Add("새로 추가한 일");
        Check(kitty.Todos.Open.Any(i => i.Title == "새로 추가한 일") && File.ReadAllText(Store.At("todo.json")).Contains("새로 추가한 일"));
        kitty.Todos.Items[1].Done = DateTime.Now;
        Wait(0.3);
        Screen("10-todo-done");
        kitty.TodoWindow.Hide();

        void Answer(bool accept, string? picture = null) => OnSheet = s => s.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Wait(0.5);
            if (picture is not null) Screen(picture);
            (accept ? s.Accept : s.Cancel ?? s.Accept).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        });
        Answer(false, "11-confirm");
        Check(!Sheet.Confirm("‘여행 사진’을 휴지통으로 옮길까요?", "폴더와 안에 있는 파일이 함께 이동합니다.\n위치: 바탕 화면", "휴지통으로 이동", kitty.Window(Piece.Shelf).Frame));
        Answer(true);
        Check(Sheet.Confirm("확인", "내용", "이동"));
        Answer(true, "12-input");
        Check(Sheet.Ask("GitHub 잔디", "공개 기여 기록을 불러올 사용자 이름만 입력하세요. 비워 두면 연결을 해제합니다.", "octocat", _ => null) == "octocat");
        OnSheet = null;
        Check(File.ReadAllText(BugNotes.Create()).Contains("DeskKitty for Windows " + Program.Version));
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    // Scaling

    /// <summary>Uses the same private request as the Settings app. Test build only.</summary>
    private static bool SetScale(int steps)
    {
        Native.GetDisplayConfigBufferSizes(2, out var paths, out var modes);
        var path = new byte[paths * 72];
        if (Native.QueryDisplayConfig(2, ref paths, path, ref modes, new byte[modes * 64], 0) != 0) return false;
        var packet = new byte[24];
        BitConverter.GetBytes(-4).CopyTo(packet, 0);
        BitConverter.GetBytes(24).CopyTo(packet, 4);
        Array.Copy(path, 0, packet, 8, 12);
        BitConverter.GetBytes(steps).CopyTo(packet, 20);
        return DisplayConfigSetDeviceInfo(packet) == 0;
    }

    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(byte[] packet);

    private static void Scaling(Kitty kitty)
    {
        var before = Displays.Primary.Scale;
        if (!SetScale(2)) { Say("  scale cannot be changed on this machine"); return; }
        Wait(4, () => Displays.Primary.Scale > before);
        Wait(1.5);
        Say($"  scale {before} -> {Displays.Primary.Scale}, work {Displays.Primary.Work}");
        if (Displays.Primary.Scale <= before) return;
        Settings.Now.Terminal = Settings.Now.Garden = false;
        kitty.Apply();
        Wait(0.8);
        Placed(kitty);
        foreach (var key in Pieces.All.Where(Settings.Now.Shows)) Check(Displays.Primary.Work.Contains(kitty.Window(key).Frame));
        Screen("13-scaled");
        kitty.Editor.Begin();
        Wait(0.6);
        EditingOnTop(kitty);
        Screen("14-scaled-editing");
        kitty.Editor.End(false);
        SetScale(0);
        Wait(4, () => Displays.Primary.Scale == before);
        Wait(1);
        Placed(kitty);
    }

    // Pictures

    private static void Screen(string name)
    {
        var d = Displays.Primary;
        int w = (int)Math.Round(d.Frame.W * d.Scale), h = (int)Math.Round(d.Frame.H * d.Scale);
        if (Shot.Read((int)d.Frame.X, (int)d.Frame.Y, w, h) is { } bits) Save(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, w * 4), name);
        else Say($"  no picture {name}: the screen cannot be read");
    }

    private static BitmapSource Render(FrameworkElement view, double scale)
    {
        var image = new RenderTargetBitmap((int)(view.ActualWidth * scale), (int)(view.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(view);
        return image;
    }

    private static void Save(BitmapSource image, string name)
    {
        using var file = File.Create(Path.Combine(output, name + ".png"));
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        encoder.Save(file);
    }

    private static void Picture(FrameworkElement view, string name) => Save(Render(view, 2), name);

    /// <summary>A background on which glass can be seen, three pixels for each unit.</summary>
    private static BitmapSource Hills(double w, double h, (int Dark, int Light) tone)
    {
        static Color Of(int hex) => Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.DrawRectangle(new LinearGradientBrush(Of(tone.Dark), Of(tone.Light), new Point(0, 1), new Point(1, 0)), null, new(0, 0, w, h));
            foreach (var (level, bend, alpha, hex) in new[] { (0.38, 0.2, 0.35, tone.Light), (0.64, -0.24, 0.55, tone.Light), (0.88, 0.16, 0.8, tone.Dark) })
            {
                double y = h * level, d = -h * bend;
                var hill = new StreamGeometry();
                using (var c = hill.Open())
                {
                    c.BeginFigure(new(0, y), true, true);
                    c.BezierTo(new(w * 0.18, y + d * 1.5), new(w * 0.36, y - d * 1.4), new(w * 0.52, y - d * 0.3), false, false);
                    c.BezierTo(new(w * 0.68, y + d), new(w * 0.85, y - d * 0.5), new(w, y + d * 0.7), false, false);
                    c.LineTo(new(w, h), false, false);
                    c.LineTo(new(0, h), false, false);
                }
                g.DrawGeometry(Paint.Brush(hex, alpha), null, hill);
            }
        }
        var image = new RenderTargetBitmap((int)(w * 3), (int)(h * 3), 288, 288, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    /// <summary>A widget as it looks at a place of a background.</summary>
    private static BitmapSource OnGlass(FrameworkElement view, BitmapSource ground, double x, double y, double w, double h)
    {
        int wide = ground.PixelWidth, tall = ground.PixelHeight;
        var bits = new byte[wide * tall * 4];
        ground.CopyPixels(bits, wide * 4, 0);
        Ground.Stage = (new(bits, bits, wide, tall, 0, 0, 1), new(x * 3, y * 3), 3);
        try
        {
            view.Width = w;
            view.Height = h;
            view.Measure(new(w, h));
            view.Arrange(new(0, 0, w, h));
            view.UpdateLayout();
            return Render(view, 3);
        }
        finally { Ground.Stage = null; }
    }

    /// <summary>Each widget with sample data on a background, for the documentation.</summary>
    private static void Pictures()
    {
        Settings.Now.City = "서울";
        var day = new DateTime(2025, 4, 16);
        var clock = new ClockView();
        clock.Show(day.AddHours(9).AddMinutes(41), false);
        var todos = new TodoList();
        for (var i = 0; i < Samples.Titles.Length; i++) todos.Add(Samples.Titles[i], i == 0 ? DateTime.Today : null)!.Created = day.AddMinutes(-i);
        var groups = new TodoList();
        Samples.Group(groups);
        ShelfEntry[] folders = [.. new[] { "여행 사진", "드로잉", "독서 노트" }.Select(n => new ShelfEntry(new(), n))];
        (string, string, FrameworkElement, double, double, int)[] items =
        [
            ("clock", "플립 시계", clock, 334, 173, 0), ("calendar", "달력", new CalendarTile { Day = day }, 344, 90, 1),
            ("weather", "날씨", new WeatherTile { Weather = Samples.Weather }, 230, 116, 2), ("todo", "일정", new TodoTile { List = todos }, 280, 160, 2),
            ("github", "GitHub 잔디", new GardenTile { Garden = Samples.Garden(day), Today = day }, 340, 146, 0),
            ("monitor", "시스템 모니터", new MonitorTile { Load = Samples.Load() }, 300, 150, 1),
            ("folders", "폴더 보관함", new ShelfView { Entries = folders }, 370, 96, 1), ("focus", "포모도로", new FocusView(), 320, 102, 1),
            ("today", "To do list", new TodayTile { List = groups }, 270, 218, 2),
        ];
        (int, int)[] tones = [(0x1c3350, 0x9ab596), (0x24395a, 0xa29dc8), (0x272846, 0xc08a7e)];
        var sheet = new DrawingVisual();
        const double w = 400, h = 240, step = 290;
        using (var g = sheet.RenderOpen())
        {
            g.DrawRectangle(Paint.Brush(0x11161f), null, new(0, 0, 3 * (w + 20) + 20, 3 * step + 10));
            for (var i = 0; i < items.Length; i++)
            {
                var (_, title, view, vw, vh, tone) = items[i];
                var x = 20 + i % 3 * (w + 20);
                var y = 20 + i / 3 * step;
                var ground = Hills(w, h, tones[tone]);
                g.PushClip(new RectangleGeometry(new(x, y, w, h), 14, 14));
                g.DrawImage(ground, new(x, y, w, h));
                g.Pop();
                g.DrawImage(OnGlass(view, ground, (w - vw) / 2, (h - vh) / 2, vw, vh), new(x + (w - vw) / 2, y + (h - vh) / 2, vw, vh));
                g.Label(title, x + w / 2, y + h + 22, 17, FontWeights.SemiBold, align: TextAlignment.Center);
            }
        }
        var image = new RenderTargetBitmap((int)((3 * (w + 20) + 20) * 1.5), (int)((3 * step + 10) * 1.5), 144, 144, PixelFormats.Pbgra32);
        image.Render(sheet);
        Save(image, "gallery");

        var hills = Hills(330, 290, tones[0]);
        var card = OnGlass(new TodayTile { List = groups }, hills, 40, 30, 250, 230);
        var scene = new DrawingVisual();
        using (var g = scene.RenderOpen())
        {
            g.DrawImage(hills, new(0, 0, 330, 290));
            g.DrawImage(card, new(40, 30, 250, 230));
        }
        var shot = new RenderTargetBitmap(990, 870, 288, 288, PixelFormats.Pbgra32);
        shot.Render(scene);
        Save(shot, "categories");

        // Sizes and states that are easy to break: smallest cards, long text, weather symbols, tray icons.
        var states = new DrawingVisual();
        using (var g = states.RenderOpen())
        {
            g.DrawRectangle(Paint.Brush(0x35506a), null, new(0, 0, 1600, 760));
            var codes = new[] { 0, 1, 3, 45, 51, 61, 71, 95 };
            for (var i = 0; i < codes.Length; i++)
                foreach (var night in new[] { false, true })
                    g.Weather(new Conditions(1, codes[i], !night, 1, 1).Style.Sky, !night, 40 + i * 60, night ? 90 : 35, 40);
            g.DrawImage(Tray.Picture(64, Paint.White), new(540, 20, 32, 32));
            g.DrawImage(Tray.Picture(64, 0x202020), new(590, 20, 32, 32));
            g.DrawImage(Tray.Picture(128, Paint.White), new(640, 10, 96, 96));
            var stress = new TodoList();
            stress.Add("다음 주까지 준비할 내용과 일정을 아주 길게 정리해서 적어 둔 할 일", DateTime.Today.AddDays(-3));
            stress.Add("짧은 일", DateTime.Today.AddDays(1));
            stress.Add("겨울 여행 준비", null)!.When = new(new(DateTime.Today.Year, 12, 30), new(DateTime.Today.Year + 1, 1, 2));
            var x = 20.0;
            void Add(FrameworkElement v, double vw, double vh, double y)
            {
                v.Width = vw;
                v.Height = vh;
                v.Measure(new(vw, vh));
                v.Arrange(new(0, 0, vw, vh));
                v.UpdateLayout();
                g.DrawImage(Render(v, 2), new(x, y, vw, vh));
                x += vw + 14;
            }
            Add(new CalendarTile { Day = day }, 146, 60, 130);
            Add(new WeatherTile { Weather = new(-12.4, 71, false, -3, -14) }, 122, 62, 130);
            Add(new MonitorTile { Load = Samples.Load() }, 146, 98, 130);
            Add(new GardenTile { Garden = Samples.Garden(day), Today = day }, 218, 98, 130);
            Add(new FocusView(), 200, 64, 130);
            Add(new WeatherTile(), 188, 94, 130);
            x = 20;
            Add(new TodoTile { List = stress }, 184, 124, 250);
            Add(new TodoTile { List = stress }, 146, 121, 250);
            Add(new TodoTile(), 184, 124, 250);
            Add(new TodoTile { List = stress, Mode = 1 }, 184, 124, 250);
            Add(new TodoTile { List = stress }, 164, 82, 250);
            Add(new GardenTile { Garden = Samples.Garden(day), Today = day, Account = "a-very-long-name-with-thirty-nine-signs" }, 250, 138, 250);
            var grouped = new TodoList();
            Samples.Group(grouped);
            grouped.Add("분류 없는 일");
            x = 1230;
            Add(new TodayTile { List = grouped }, 240, 290, 130);
            var writing = new TodayView { Writing = true };
            writing.Tile.List = grouped;
            writing.Update();
            writing.Composer.Choose(grouped.Groups[1]);
            writing.Composer.Input.Text = "물 주기";
            var tight = new TodoList();
            tight.Add("다음 주까지 준비할 내용과 일정을 길게 적어 둔 할 일", DateTime.Today.AddDays(-3), tight.AddGroup("아주 긴 분류 이름을 붙인 경우의 모습"));
            x = 1230;
            Add(new TodayTile { List = tight }, 160, 121, 435);
            Add(new TodayTile(), 160, 121, 435);
            x = 1230;
            tight.Groups.Clear();
            Add(new TodayTile { List = tight }, 160, 121, 570);
            Add(writing, 184, 176, 570);
            x = 20;
            Add(new ShelfView { Entries = folders, Horizontal = false }, 240, 216, 410);
            Add(new ShelfView(), 252, 96, 410);
            foreach (var digits in new[] { (0, 23), (15, 48), (6, 7) })
            {
                var c = new ClockView();
                c.Show(day.AddHours(digits.Item1).AddMinutes(digits.Item2), false);
                Add(c, 209, 108, 410);
            }
        }
        var all = new RenderTargetBitmap(2400, 1140, 144, 144, PixelFormats.Pbgra32);
        all.Render(states);
        Save(all, "states");
    }
}
