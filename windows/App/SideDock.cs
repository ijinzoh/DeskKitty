using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>A launcher that opens when the pointer rests at the left edge of a screen.</summary>
internal sealed class SideDock
{
    private const int Most = 6;
    /// <param name="App">What the user can take out. File Explorer and the downloads always stay.</param>
    private readonly record struct Item(string Name, string Target, string IconPath, bool App = false);
    private List<Item> items = Load();
    private ContextMenu? menu;
    private readonly WidgetWindow window;
    private readonly Face face;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private DateTime? entered;
    private DateTime until;
    private Native.POINT seen;
    private string screenId = "";

    public bool Visible => window.IsVisible;
    public WidgetWindow Window => window;
    private double Height => 76 + 52 * (items.Count - 1);

    private static List<string> Kept
    {
        get
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string[] standard =
            [
                Path.Combine(programs, @"Microsoft\Edge\Application\msedge.exe"), Path.Combine(windows, "notepad.exe"),
                Path.Combine(windows, @"System32\calc.exe"),
            ];
            return [.. (Settings.Now.DockApps ?? [.. standard]).Where(Apps.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(Most)];
        }
    }

    private static List<Item> Load() =>
    [
        new("파일 탐색기", Shell.Home, Apps.Explorer), .. Kept.Select(a => new Item(NameOf(a), a, a, true)), new("다운로드", Shell.Downloads, Shell.Downloads),
    ];

    // Choosing applications

    public bool Holds(string item) => Kept.Exists(k => Apps.Same(k, item));

    public void Add(string item)
    {
        if (Holds(item)) return;
        if (Kept.Count >= Most) Sheet.Notice($"보조 Dock에는 앱을 {Most}개까지 넣을 수 있습니다", "안 쓰는 앱을 먼저 빼 주세요.");
        else Keep([.. Kept, Apps.Own(Apps.Lasting(item))]);
    }

    public void Remove(string item) => Keep([.. Kept.Where(k => !Apps.Same(k, item))]);

    /// <param name="apps">Null for the ones of a new installation.</param>
    public void Keep(List<string>? apps)
    {
        Settings.Now.DockApps = apps;
        Settings.Save();
        var middle = window.Frame.MidY;
        items = Load();
        face.Hover = -1;
        if (Visible)
        {
            Stand(Displays.For(window.Frame), middle);
            until = DateTime.UtcNow.AddSeconds(1.5); // Long enough to see it.
        }
        face.InvalidateVisual();
    }

    public void Choose()
    {
        Displays.Cursor(out var screen);
        AppPicker.Open(new("보조 Dock", Holds, Add, Remove), screen);
    }

    private void OpenMenu(int i)
    {
        var item = i >= 0 ? items[i] : default;
        menu = Menus.OpenGlass([
            .. i < 0 ? [] : new object?[] { Menus.Item("열기", () => Open(item.Target)) },
            .. item.App ? new object?[] { Menus.Item("보조 Dock에서 제거", () => Remove(item.Target)) } : [],
            .. i < 0 ? [] : new object?[] { Menus.Line() },
            Menus.Item("앱 추가…", Choose),
        ]);
    }

    private void Stand(DisplayInfo screen, double middle)
    {
        var safe = screen.Work;
        var y = Math.Min(safe.Bottom - Height - 8, Math.Max(safe.Y + 8, middle - Height / 2));
        window.Place(new(Math.Max(screen.Frame.X, safe.X) + 7, Math.Round(y), 68, Height));
    }

    private static string NameOf(string path) => Path.GetFileNameWithoutExtension(path).ToLowerInvariant() switch
    {
        "msedge" => "Microsoft Edge",
        "notepad" => "메모장",
        "calc" => "계산기",
        _ => Apps.Name(path),
    };

    public SideDock()
    {
        face = new(this);
        window = new("보조 Dock", face, Level.Top);
        timer.Tick += (_, _) => Poll();
    }

    public void Enable(bool on)
    {
        timer.IsEnabled = on;
        if (!on) Hide();
    }

    public void Hide()
    {
        entered = null;
        window.SetVisible(false);
        face.Hover = -1;
        face.Look(null, default);
    }

    public void Close()
    {
        Enable(false);
        window.Hide();
    }

    private void Poll()
    {
        Native.GetCursorPos(out var p);
        if (!Visible && entered is null && p.X == seen.X && p.Y == seen.Y) return;
        seen = p;
        if (menu is { IsOpen: true })
        {
            until = DateTime.UtcNow.AddSeconds(0.65);
            return;
        }
        if (Displays.At(p.X, p.Y) is not { } screen) { Hide(); return; }
        if (Visible && screen.Id != screenId) Hide();
        Track(screen, screen.ToLayout(p.X, p.Y), DateTime.UtcNow);
    }

    /// <summary>A game must not lose its left edge. Over other full screens the user can allow it.</summary>
    private static bool Closed(DisplayInfo screen, Vec p)
    {
        var state = Native.SHQueryUserNotificationState(out var s) == 0 ? s : 0;
        if (state == 3 || Native.PointerTaken) return true; // Direct3D has the whole screen, or a game has the pointer.
        if (Settings.Now.SideDockFullScreen) return false;
        var (x, y, _, _) = screen.ToPixels(new(p.X, p.Y, 0, 0));
        return state == 4 || Desk.Fills(Native.GetForegroundWindow(), screen) // 4 is a presentation.
            || Desk.Fills(Native.GetAncestor(Native.WindowFromPoint(new() { X = x, Y = y }), 2), screen);
    }

    public void Track(DisplayInfo screen, Vec p, DateTime now)
    {
        var s = screen.Frame;
        if (!Visible)
        {
            var edge = p.X >= s.X && p.X < s.X + 3 && p.Y > s.Y + 32 && p.Y < s.Bottom - 28;
            // Dragging a window or selecting text to the edge must not open it.
            if (!edge || (Native.GetAsyncKeyState(1) & 0x8000) != 0) { entered = null; return; }
            entered ??= now;
            if ((now - entered.Value).TotalSeconds < 0.14) return;
            if (Closed(screen, p)) return;
            screenId = screen.Id;
            Stand(screen, p.Y);
            face.Look(screen, window.Frame);
            window.SetVisible(true);
            window.Raise();
            until = now.AddSeconds(0.65);
        }
        var f = window.Frame;
        if (new Box(f.X - 13, f.Y - 12, f.W + 26, f.H + 24).Contains(p))
        {
            until = now.AddSeconds(0.32);
            face.Hover = face.Hit(p.X - f.X, p.Y - f.Y);
        }
        else if (now > until) Hide();
    }

    private void Open(string target)
    {
        Hide();
        Shell.Open(target);
    }

    private sealed class Face(SideDock dock) : Tile("보조 Dock")
    {
        private int hover = -1;
        protected override bool Springs => false;

        /// <summary>It opens over other windows, so its glass shows what is there now.</summary>
        public void Look(DisplayInfo? screen, Box frame)
        {
            ground.Behind = null;
            if (screen is null || Shot.Take(screen, frame.Inset(-24)) is not { } shot) return;
            ground.Behind = shot.Behind(shot.X, shot.Y, shot.W * 2, shot.H * 2, Ground.Blur * screen.Scale);
            InvalidateVisual();
        }

        public int Hover
        {
            get => hover;
            set
            {
                if (hover == value) return;
                hover = value;
                ToolTip = value >= 0 ? dock.items[value].Name : null;
                InvalidateVisual();
            }
        }

        private Rect Slot(int i) => new(11, i == dock.items.Count - 1 ? dock.Height - 56 : 10 + i * 52, 46, 46);

        public int Hit(double x, double y)
        {
            for (var i = 0; i < dock.items.Count; i++) if (Slot(i).Contains(x, y)) return i;
            return -1;
        }

        protected override void OnClick(Point p)
        {
            if (Hit(p.X, p.Y) is >= 0 and var i) dock.Open(dock.items[i].Target);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            var p = e.GetPosition(this);
            dock.OpenMenu(Hit(p.X, p.Y));
        }

        protected override void OnRender(DrawingContext g)
        {
            ground.Draw(g, Bounds, opacity: 0.62);
            for (var i = 0; i < dock.items.Count; i++)
            {
                var r = Slot(i);
                r.Inflate(i == hover ? 1 : -3, i == hover ? 1 : -3);
                if (Shell.Icon(dock.items[i].IconPath, 96) is { } image) g.DrawImage(image, r);
                else g.Label(dock.items[i].Name[..1], r.X + r.Width / 2, r.Y + r.Height / 2, 18, FontWeights.Bold, align: TextAlignment.Center);
            }
            g.Pill(new(13, dock.Height - 64, 42, 0.8), 0.4, Paint.Brush(Paint.White, 0.3));
        }
    }
#if DESKKITTY_TESTS
    public List<string> Names => [.. items.Select(i => i.Name)];
    public Native.POINT Middle(int i)
    {
        var p = face.PointToScreen(new(34, 33 + i * 52));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
