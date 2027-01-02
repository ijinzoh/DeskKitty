using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// What an item of the top bar opens, on cards of glass: only the network, the sound, the battery or the month, or
/// everything together with Bluetooth, the brightness, round buttons and the music, like the menus and the Control
/// Center of a Mac.
/// </summary>
internal sealed class ControlPanel : Tile
{
    public enum View { All, Network, Sound, Battery, Date }
    public enum Card { Network, Bluetooth, Battery, Timer, Music, Brightness, Sound, Month, Dark, Capture, Calculator, Microphone, Quick, Networks, NetworkSettings, SoundSettings, BatterySettings, Notices }
    /// <summary>The sizes of the Control Center of macOS, measured on a Mac.</summary>
    public const double Wide = 292;
    private const double Gap = 12, Inside = 14, High = 64, Half = (Wide - Gap) / 2, Button = 26, Weeks = 78, Week = 28, Round = 24, Shade = Bubble.Shade;
    /// <summary>How far the soft background reaches beyond the cards.</summary>
    private const double Far = 56;
    private const int Blue = 0x007aff;

    private readonly WidgetWindow window;
    private readonly SystemStatus status;
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private readonly Dictionary<Card, Pane> panes = [];
    private readonly TranslateTransform slide = new();
    private readonly Latest sound, light;
    private List<(Card Card, Rect Area)> cards = [];
    private DisplayInfo screen = Displays.Primary;
    private Scenery? behind;
    /// <summary>As on a Mac everything behind the cards is out of focus, and it fades out around them.</summary>
    private (BitmapSource Picture, Rect Place)? haze;
    private double? brightness, volume;
    private Card? held;
    private int hover = -1, turn;
    /// <summary>The arrow of the month or the button of the music below the pointer.</summary>
    private Rect? arrow;
    private bool open;
    private GlassLook look = GlassLook.Panel(1);
    private nint front;
    private double left, top;
    private string? name;
    /// <summary>Whether Bluetooth is on. It stays known, so that the next time everything is in its place at once.</summary>
    private bool? bluetooth;
    private IReadOnlyList<string> devices = [];
    /// <summary>The next click really switches Bluetooth off, although a device is connected. It could be the mouse.</summary>
    private bool warned;
    private int switched, hushed;
    private bool dark;
    /// <summary>Whether the microphones are off, or null without one. It stays known too.</summary>
    private bool? silent;
    /// <summary>What plays. Like Bluetooth it stays known.</summary>
    private Song? song;
    /// <summary>Until then the application may not have done what was asked, so its answer does not count.</summary>
    private DateTime asked;
    private readonly ToolTip tip;
    private DateTime pointed;
    private string clock = "";
    /// <summary>The first day of the month on screen.</summary>
    private DateTime month;

    public Action Closed { get; init; } = () => { };
    /// <summary>The pomodoro, which works with and without its widget.</summary>
    public FocusView? Timer { get; set; }
    public Action<string> Captured { get; set; } = _ => { };
    public bool Open => open;
    public View Shown { get; private set; }
    public WidgetWindow Window => window;
    public IReadOnlyList<(Card Card, Rect Area)> Cards => cards;
    public GlassLook Look => look;

    public ControlPanel(SystemStatus status) : base("제어 센터")
    {
        this.status = status;
        window = new("상단 바 조절", this, Level.Top);
        RenderTransform = slide;
        sound = new(SystemStatus.Volume);
        light = new(v => Brightness.Set(screen, v));
        tip = new() { PlacementTarget = this, Placement = PlacementMode.Custom };
        // Below the middle of the button. Both sizes are in pixels.
        tip.CustomPopupPlacementCallback = (its, button, _) => [new(new((button.Width - its.Width) / 2, button.Height + 2 * screen.Scale), PopupPrimaryAxis.Horizontal)];
        watch.Tick += (_, _) => Watch();
        HwndSource.FromHwnd(window.Handle)!.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message == 0x312) Close(); // Esc
            return IntPtr.Zero;
        });
    }

    /// <summary>Opens it, or changes to other cards when it is open.</summary>
    /// <param name="left">Where it starts, if there is room to the right.</param>
    public async void Show(View view, DisplayInfo on, double left, double top)
    {
        var me = ++turn;
        var again = open;
        if (!again) front = Native.GetForegroundWindow();
        (screen, this.left, this.top, open, Shown, held, hover) = (on, left, top, true, view, null, -1);
        (warned, month, arrow) = (false, First(DateTime.Today), null);
        // A monitor that does not answer takes long, so its card comes later and what is known opens at once.
        var known = Task.Run(() => (Name: view is View.All or View.Network ? SystemStatus.NetworkName() : null,
            Volume: view is View.All or View.Sound ? SystemStatus.Volume() : null, Light: view == View.All ? Brightness.Read(on) : null,
            Silent: view == View.All ? Microphone.Off : null));
        var heard = Task.CompletedTask;
        if (view == View.All)
        {
            dark = Appearance.Dark;
            Ask(me);
            var first = Task.Run(() => Music.Now);
            Follow(me, first);
            heard = first;
        }
        await Task.WhenAny(Task.WhenAll(known, heard), Task.Delay(250));
        if (me != turn) return;
        (name, volume, brightness, silent) = known.IsCompleted ? known.Result : (null, null, null, silent);
        Arrange();
        if (!again)
        {
            const uint once = 0x4000;
            Native.RegisterHotKey(window.Handle, 1, once, 0x1B);
            window.SetVisible(true);
            window.Raise();
            Move(true);
            Pressed(); // The click that opened it.
            watch.Start();
        }
        if (known.IsCompleted) return;
        var clicks = hushed;
        var late = await known;
        if (me != turn) return;
        (name, volume, brightness) = (late.Name, late.Volume, late.Light);
        if (clicks == hushed) silent = late.Silent; // What was clicked meanwhile is newer.
        Arrange();
    }

    private async void Ask(int me)
    {
        var known = await Task.Run(() => Bluetooth.On);
        if (me != turn) return;
        var other = known is null != bluetooth is null;
        bluetooth = known;
        if (cards.Count > 0 && window.IsVisible) { if (other) Arrange(); else InvalidateVisual(); }
        devices = known == true ? await Task.Run(() => Bluetooth.Connected) : [];
        if (me == turn) InvalidateVisual();
    }

    /// <summary>Once a second while it is open, because an application can go on to the next song at any time.</summary>
    private async void Follow(int me, Task<Song?> first)
    {
        var gone = 0;
        for (var next = first; ; next = Task.Run(() => Music.Now))
        {
            var now = await next;
            if (me != turn) return;
            // Between two songs there can be nothing for a moment.
            gone = now is null && next != first ? gone + 1 : 0;
            if (DateTime.UtcNow >= asked && now != song && (now is not null || gone is 0 or > 2))
            {
                song = now;
                InvalidateVisual();
            }
            await Task.Delay(1000);
            if (me != turn) return;
        }
    }

    /// <param name="way">0 plays or pauses, 1 goes to the next song and -1 to the one before.</param>
    private void Play(int way)
    {
        if (song is null) return;
        asked = DateTime.UtcNow.AddSeconds(way != 0 ? 0.3 : 1.2);
        if (way == 0) song = song with { Playing = !song.Playing };
        InvalidateVisual();
        Task.Run(() => Music.Press(way));
    }

    private async void Hush()
    {
        if (silent is not { } was) return;
        var (me, mine) = (turn, ++hushed);
        silent = !was;
        InvalidateVisual();
        var now = await Task.Run(() => Microphone.Set(!was));
        if (me != turn || mine != hushed || now == silent) return;
        silent = now ?? was; // Windows did not do it.
        InvalidateVisual();
    }

    /// <summary>The picture is taken when this window is no longer on it.</summary>
    private async void Photograph()
    {
        Close();
        if (window.IsVisible) Vanish();
        if (await Capture.Take() is { } file) Captured(file);
        else Native.Press(0x5B, 0x10, 0x53); // The other way of Windows, where the part of the screen is chosen.
    }

    private async void Switch()
    {
        if (bluetooth is not { } was) return;
        if (was && devices.Count > 0 && !warned)
        {
            warned = true;
            InvalidateVisual();
            return;
        }
        var (me, mine) = (turn, ++switched);
        (warned, bluetooth) = (false, !was);
        if (was) devices = [];
        InvalidateVisual();
        if (!await Task.Run(() => Bluetooth.Set(!was)))
        {
            if (me != turn || mine != switched) return;
            Close();
            Shell.Open("ms-settings:bluetooth");
            return;
        }
        // Devices come back by themselves, but not at once.
        for (var i = 0; !was && i < 4; i++)
        {
            await Task.Delay(1500);
            if (me != turn || mine != switched) return;
            devices = await Task.Run(() => Bluetooth.Connected);
            if (me != turn || mine != switched) return;
            InvalidateVisual();
        }
    }

    public void Close()
    {
        if (!open) return;
        open = false;
        turn++;
        held = null;
        hover = -1;
        watch.Stop();
        tip.IsOpen = false;
        Native.UnregisterHotKey(window.Handle, 1);
        Move(false);
        Closed();
    }

    private void Move(bool comes)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            if (comes) Still();
            else Vanish();
            return;
        }
        var time = TimeSpan.FromMilliseconds(comes ? 260 : 220);
        var ease = new CubicEase { EasingMode = comes ? EasingMode.EaseOut : EasingMode.EaseIn };
        var fade = new DoubleAnimation(comes ? 1 : 0, time) { EasingFunction = ease };
        if (comes) fade.From = 0;
        else fade.Completed += (_, _) => { if (!open) Gone(); };
        BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(comes ? 0 : -8, time) { EasingFunction = ease, From = comes ? -8 : null });
    }

    private void Still()
    {
        BeginAnimation(OpacityProperty, null);
        slide.BeginAnimation(TranslateTransform.YProperty, null);
        (Opacity, slide.Y) = (1, 0);
    }

    /// <summary>Gone at once.</summary>
    private void Vanish()
    {
        window.SetVisible(false);
        Still();
        Gone();
    }

    private void Gone()
    {
        window.SetVisible(false);
        (behind, haze) = (null, null);
        panes.Clear();
    }

    private void Watch()
    {
        // Only what counts down has to be drawn again.
        if (Timer is { } t && t.Session.Clock is var time && time != clock)
        {
            clock = time;
            if (Shown == View.All) InvalidateVisual();
        }
        if (!tip.IsOpen && hover >= 0 && Tip(cards[hover].Card) is { } text && (DateTime.UtcNow - pointed).TotalSeconds > 0.6)
        {
            tip.Content = text;
            tip.PlacementRectangle = cards[hover].Area;
            tip.IsOpen = true;
        }
        var clicked = Pressed();
        // A click beside it or another window in front closes it. The bar itself decides about its own clicks.
        if (Native.GetForegroundWindow() is not 0 and var now && now != front) { Close(); return; }
        if (!clicked || held is not null) return;
        var at = Displays.Cursor(out _);
        if (!Body.Contains(at) && at.Y > top - 8) Close();
    }

    private int clicks;

    /// <summary>Whether a button of the mouse was pressed since the last time.</summary>
    private bool Pressed()
    {
        Native.Pressing(1);
        Native.Pressing(2);
        var before = clicks;
        clicks = Native.Clicks;
        return clicks != before;
    }

    /// <summary>The cards alone, on the screen.</summary>
    public Box Body { get; private set; }

    // Look

    private void Arrange()
    {
        var next = new List<(Card, Rect)>();
        double x = Far, y = Shade;
        void Add(Card card)
        {
            next.Add((card, new(x, y, Wide, High)));
            y += High + Gap;
        }
        void Buttons(params Card[] those)
        {
            var wide = those.Select(c => Math.Ceiling(Paint.Text(Title(c), 12, FontWeights.SemiBold, Paint.Brush(0)).Width) + 28).ToArray();
            var at = x + (Wide - wide.Sum() - Gap * (wide.Length - 1)) / 2;
            for (var i = 0; i < wide.Length; at += wide[i++] + Gap) next.Add((those[i], new(Math.Round(at), y, wide[i], Button)));
            y += Button + Gap;
        }
        // The grid of a Mac: four columns, and a card has one, two or all of them.
        void Set(Card card, int column, int row, int wide = 1, int tall = 1) =>
            next.Add((card, new(x + column * (High + Gap), y + row * (High + Gap), wide * (High + Gap) - Gap, tall * (High + Gap) - Gap)));
        void Row(int row, params Card[] those)
        {
            for (var i = 0; i < those.Length; i++) Set(those[i], i, row);
        }
        // Without a microphone.
        void Rest(int row)
        {
            Set(Card.Dark, 0, row, 2);
            Set(Card.Capture, 2, row);
            Set(Card.Calculator, 3, row);
        }
        switch (Shown)
        {
            case View.Network:
                Add(Card.Network);
                if (status.Network != Link.Wired) Buttons(Card.Networks, Card.NetworkSettings);
                else Buttons(Card.NetworkSettings);
                break;
            case View.Sound:
                if (volume is not null) Add(Card.Sound);
                Buttons(Card.SoundSettings);
                break;
            case View.Battery:
                Add(Card.Battery);
                Buttons(Card.BatterySettings);
                break;
            case View.Date:
                next.Add((Card.Month, new(x, y, Wide, Weeks + 6 * Week)));
                y += Weeks + 6 * Week + Gap;
                Buttons(Card.Notices);
                break;
            default:
                Set(Card.Network, 0, 0, 2);
                Set(Card.Music, 2, 0, 2, 2);
                var rows = 3;
                if (bluetooth is not null && status.Battery is not null)
                {
                    Set(Card.Bluetooth, 0, 1, 2);
                    Set(Card.Battery, 0, 2, 2);
                    if (silent is not null)
                    {
                        Set(Card.Calculator, 2, 2);
                        Set(Card.Microphone, 3, 2);
                        Set(Card.Dark, 0, 3);
                        Set(Card.Capture, 1, 3);
                        Set(Card.Timer, 2, 3, 2);
                    }
                    else
                    {
                        Set(Card.Timer, 2, 2, 2);
                        Rest(3);
                    }
                    rows = 4;
                }
                else if (bluetooth is null && status.Battery is null)
                {
                    Set(Card.Timer, 0, 1, 2);
                    if (silent is not null) Row(2, Card.Dark, Card.Capture, Card.Calculator, Card.Microphone);
                    else Rest(2);
                }
                else
                {
                    Set(bluetooth is not null ? Card.Bluetooth : Card.Battery, 0, 1, 2);
                    Row(2, Card.Dark, Card.Capture, Card.Timer, Card.Calculator);
                }
                y += rows * (High + Gap);
                if (brightness is not null) Add(Card.Brightness);
                if (volume is not null) Add(Card.Sound);
                Buttons(Card.Quick);
                break;
        }
        y -= Gap;
        cards = next;
        Body = new(Math.Min(left, screen.Frame.Right - 16 - Wide), top, Wide, y - Shade);
        var frame = new Box(Body.X - Far, top - Shade, Far + Wide + Math.Min(Far, screen.Frame.Right - Body.Right), Body.H + Shade + Far);
        // A card that comes later is on a part of the screen that was not read before.
        if (!window.IsVisible || frame != window.Frame)
        {
            var hidden = window.IsVisible;
            if (hidden)
            {
                window.SetVisible(false);
                Native.DwmFlush(); // Until it is off the screen, it would be seen through its own glass.
            }
            var shot = Shot.Take(screen, frame);
            if (hidden) window.SetVisible(true);
            window.Place(frame);
            var soft = shot?.Soft(2.2 * screen.Scale);
            haze = soft is null ? null : Fade(soft);
            behind = soft?.Behind(soft.X, soft.Y, soft.W * 2, soft.H * 2, 2 * screen.Scale);
            look = GlassLook.Panel(behind is null ? 1 : behind.Brightest());
            if (Contrast.On) look = look.Firmer(behind?.Peak(behind.X, behind.Y, behind.W / behind.K, behind.H / behind.K, 12 * screen.Scale) ?? 1);
        }
        AutomationProperties.SetHelpText(this, string.Join(", ", cards.Select(c => Title(c.Card) + " " + Detail(c.Card))));
        InvalidateVisual();
    }

    private (BitmapSource, Rect) Fade(Shot soft)
    {
        var (bx, by, bw, bh) = screen.ToPixels(Body);
        var (wx, wy, _, _) = screen.ToPixels(window.Frame);
        double far = Far * screen.Scale, up = 14 * screen.Scale;
        var bits = new byte[soft.Bits.Length];
        for (var row = 0; row < soft.H; row++)
        {
            double y = soft.Y + 2 * row + 1, v = Math.Max((by - y) / up, (y - by - bh) / far);
            for (var column = 0; column < soft.W; column++)
            {
                double x = soft.X + 2 * column + 1, u = Math.Max(bx - x, x - bx - bw) / far;
                var away = Math.Clamp(Math.Sqrt(Math.Max(0, u) * Math.Max(0, u) + Math.Max(0, v) * Math.Max(0, v)), 0, 1);
                var there = 1 - away * away * (3 - 2 * away);
                var o = (row * soft.W + column) * 4;
                for (var c = 0; c < 3; c++) bits[o + c] = (byte)(soft.Bits[o + c] * there + 0.5);
                bits[o + 3] = (byte)(255 * there + 0.5);
            }
        }
        var picture = BitmapSource.Create(soft.W, soft.H, 96, 96, PixelFormats.Pbgra32, null, bits, soft.W * 4);
        picture.Freeze();
        var k = screen.Scale;
        return (picture, new((soft.X - wx) / k, (soft.Y - wy) / k, soft.W * 2 / k, soft.H * 2 / k));
    }

    private string Title(Card card) => card switch
    {
        Card.Network => status.Network == Link.Wired ? "유선 인터넷" : "와이파이",
        Card.Bluetooth => "블루투스",
        Card.Month => $"{month.Year}년 {month.Month}월",
        Card.Notices => "Windows 알림",
        Card.Battery => "배터리",
        Card.Brightness => "화면 밝기",
        Card.Sound => "소리",
        Card.Music => "재생 중",
        Card.Capture => "화면 캡처",
        Card.Dark => "다크 모드",
        Card.Timer => "타이머",
        Card.Calculator => "계산기",
        Card.Microphone => "마이크",
        Card.Networks => "다른 네트워크 고르기",
        Card.NetworkSettings => "네트워크 설정",
        Card.SoundSettings => "소리 설정",
        Card.BatterySettings => "배터리 설정",
        _ => "Windows 빠른 설정",
    };

    private string Detail(Card card) => card switch
    {
        Card.Network => status.Network == Link.None ? "연결 안 됨" : status.Network == Link.Wireless && name is not null ? name : "연결됨",
        Card.Battery => $"{status.Battery * 100:0}%" + (status.Charging ? status.Filling ? ", 충전 중" : ", 전원 연결됨"
            : (Shown == View.Battery || bluetooth is not null) && status.Left is { } t ? ", " + (t.TotalHours >= 1 ? $"{(int)t.TotalHours}시간 " : "") + $"{t.Minutes}분 남음" : ""),
        Card.Bluetooth => warned ? "다시 누르면 끔" : bluetooth != true ? "꺼짐" : devices.Count == 0 ? "켜짐" : devices.Count == 1 ? devices[0] : $"기기 {devices.Count}개",
        Card.Brightness => $"{brightness * 100:0}%",
        Card.Sound => $"{volume * 100:0}%",
        Card.Music => song is null ? "재생 중이 아님" : song.Title + (song.Artist == "" ? "" : ", " + song.Artist),
        Card.Dark => dark ? "켜짐" : "꺼짐",
        Card.Microphone => silent == true ? "꺼짐" : "켜짐",
        Card.Timer => !Counts ? $"{Timer?.Session.Duration / 60:0}분" : Timer!.Session.Clock + (Timer.Session.Running ? "" : ", 멈춤"),
        _ => "",
    };

    /// <summary>What is not written on a round button.</summary>
    private string? Tip(Card card) => card switch
    {
        Card.Capture => "전체 화면 캡처",
        Card.Dark => dark ? "다크 모드 끄기" : "다크 모드 켜기",
        Card.Timer when Counts => (Timer!.Session.Running ? "타이머 일시 정지" : "타이머 계속") + " · 우클릭하면 처음부터",
        Card.Timer => $"타이머 {Timer?.Session.Duration / 60:0}분 시작",
        Card.Calculator => "계산기 열기",
        Card.Microphone => silent == true ? "마이크 켜기" : "마이크 끄기",
        _ => null,
    };

    /// <summary>The timer runs or waits in the middle of a period.</summary>
    private bool Counts => Timer?.Session is { } s && (s.Running || s.Left < s.Duration);
    /// <summary>White as a whole, like a button of a Mac that is on.</summary>
    private bool Lit(Card card) => card == Card.Dark ? dark : card == Card.Microphone ? silent == true : card == Card.Timer && Timer?.Session.Running == true;

    private double? Value(Card card) => card == Card.Brightness ? brightness : card == Card.Sound ? volume : null;

    private static bool Simple(Card card) => card >= Card.Quick;
    /// <summary>In its own window the network or the battery is only told, and buttons follow.</summary>
    private bool Usable(Card card) => Simple(card) || (Shown == View.All && Value(card) is null && card != Card.Music);
    private static double Corner(Card card, Rect r) => card == Card.Music ? 28 : r.Width <= Half || r.Height == Button ? r.Height / 2 : Round;

    private static DateTime First(DateTime day) => new(day.Year, day.Month, 1);
    private static Rect Circle(Rect r) => new(r.X + Inside, r.Y + (r.Height - 36) / 2, 36, 36);
    /// <summary>The arrows beside the name of the month.</summary>
    private static (Rect Back, Rect Next) Arrows(Rect r) => (new(r.Right - 8 - 72, r.Y + 6, 36, 36), new(r.Right - 8 - 36, r.Y + 6, 36, 36));

    /// <summary>Back, play and next, below the name of the music.</summary>
    private static Rect[] Keys(Rect r) => [.. new[] { 29.0, 70, 111 }.Select(x => new Rect(r.X + x - 18, r.Y + 111 - 18, 36, 36))];

    /// <summary>Which of them is below the pointer and can be used.</summary>
    private int? Way(Rect r, Point p) => song is null ? null : Array.FindIndex(Keys(r), k => k.Contains(p)) switch
    {
        0 when song.Back => -1,
        1 => 0,
        2 when song.Skips => 1,
        _ => null,
    };

    /// <summary>The line between the two icons of a slider.</summary>
    private static (double From, double To, double Y) Track(Rect r) => (r.X + Inside + 24, r.Right - Inside - 28, r.Y + 42);

    protected override void OnRender(DrawingContext g)
    {
        var (x, y, _, _) = screen.ToPixels(window.Frame);
        if (haze is { } around) g.DrawImage(around.Picture, around.Place);
        for (var i = 0; i < cards.Count; i++)
        {
            var (card, r) = cards[i];
            if (!panes.TryGetValue(card, out var pane)) panes[card] = pane = new();
            var round = Corner(card, r);
            pane.Draw(g, behind, new(x, y), screen.Scale, r, round, null, look, Rect.Inflate(r, Shade, Shade));
            if (Lit(card) && r.Width == High) g.Pill(r, round, Paint.Brush(Paint.White, i == hover ? 1 : 0.92));
            else if (i == hover && Usable(card)) g.Pill(r, round, Paint.Brush(Paint.White, 0.1));
        }
        OnGlass(Write, Soft);
    }

    /// <summary>Hardly to be seen. A stronger one makes small letters look smeared.</summary>
    private static readonly Effect Soft = Lifted();
    private static Effect Lifted()
    {
        var shadow = new DropShadowEffect { BlurRadius = 9, ShadowDepth = 0, Opacity = 0.22, Color = Colors.Black };
        shadow.Freeze();
        return shadow;
    }

    protected override void Write(DrawingContext g)
    {
        const int ink = Paint.White;
        foreach (var (card, r) in cards)
        {
            switch (card)
            {
                case Card.Music:
                    Draw(g, r);
                    break;
                case var _ when r.Width == High:
                    Sign(g, card, new(r.X + High / 2, r.Y + High / 2), 30, Lit(card) ? Bubble.Ink : ink);
                    break;
                case Card.Network or Card.Bluetooth or Card.Battery or Card.Timer or Card.Dark:
                    var middle = new Point(r.X + Inside + 18, r.Y + r.Height / 2);
                    var live = card == Card.Network ? status.Network != Link.None : card == Card.Bluetooth ? bluetooth == true : Lit(card);
                    var sign = live ? Blue : ink;
                    g.DrawEllipse(Paint.Brush(ink, live ? 1 : 0.16), null, middle, 18, 18);
                    if (card == Card.Network) g.Network(status.Network, middle.X, middle.Y, 21, sign);
                    else if (card == Card.Bluetooth) g.Bluetooth(middle.X, middle.Y, 22, sign);
                    else if (card is Card.Timer or Card.Dark) Sign(g, card, middle, 24, sign);
                    else g.Battery(middle.X, middle.Y, 22, status.Battery ?? 0, status.Charging, ink);
                    var tx = middle.X + 18 + 6;
                    g.Label(Title(card), tx, middle.Y - 8, 13, FontWeights.SemiBold, ink);
                    // In half the width there is only room for the number. The flash in the battery tells the rest.
                    g.Label(r.Width < Wide && card == Card.Battery ? $"{status.Battery * 100:0}%" : Detail(card), tx, middle.Y + 9, 12, FontWeights.Normal, ink, max: r.Right - 12 - tx);
                    break;
                case Card.Month:
                    Weekdays(g, r);
                    break;
                case >= Card.Quick:
                    g.Label(Title(card), r.X + r.Width / 2, r.Y + r.Height / 2, 12, FontWeights.SemiBold, ink, align: TextAlignment.Center);
                    break;
                default:
                    var value = Value(card) ?? 0;
                    var used = held == card || (held is null && hover >= 0 && hover < cards.Count && cards[hover].Card == card);
                    g.Label(Title(card), r.X + Inside, r.Y + 19, 13, FontWeights.SemiBold, ink);
                    var (from, to, line) = Track(r);
                    double low = r.X + Inside + 7, high = r.Right - Inside - 9;
                    if (card == Card.Sound)
                    {
                        g.Volume(value < 0.005, low + 3, line, 19, ink, waves: false);
                        g.Volume(false, high, line, 21, ink);
                    }
                    else
                    {
                        g.Sun(low, line, 17, false, ink);
                        g.Sun(high, line, 20, true, ink);
                    }
                    g.Pill(new(from, line - 2, to - from, 4), 2, Paint.Brush(ink, 0.28));
                    g.Pill(new(from, line - 2, (to - from) * value, 4), 2, Paint.Brush(ink));
                    if (!used) break;
                    // As on the Mac the knob only comes with the pointer, and the number with it.
                    g.Label(Detail(card), r.Right - Inside, r.Y + 19, 12, FontWeights.Normal, ink, align: TextAlignment.Right);
                    var knob = Math.Clamp(from + (to - from) * value, from + 11, to - 11);
                    for (var s = 3; s > 0; s--) g.Pill(new(knob - 11 - s * 0.6, line - 7 + 0.6, 22 + s * 1.2, 14 + s * 0.9), 7 + s * 0.6, Paint.Brush(0x001030, 0.07));
                    g.Pill(new(knob - 11, line - 7, 22, 14), 7, Knob, Paint.Line(0x001030, 0.14, 0.5));
                    break;
            }
        }
    }

    private void Sign(DrawingContext g, Card card, Point at, double size, int ink)
    {
        switch (card)
        {
            case Card.Capture: g.Camera(at.X, at.Y, size, ink); break;
            case Card.Dark: g.Halves(at.X, at.Y, size, ink); break;
            case Card.Calculator: g.Draw(Icon.Calculator, at.X, at.Y, size * 0.94, false, ink, stroke: 1.8); break;
            case Card.Microphone: g.Microphone(silent == true, at.X, at.Y, size * 0.94, ink); break;
            case Card.Timer when Counts && size > 24: g.Label(Timer!.Session.Clock, at.X, at.Y, 15, FontWeights.SemiBold, ink, align: TextAlignment.Center); break;
            case Card.Timer: g.Draw(Icon.Timer, at.X, at.Y, size, false, ink, stroke: 1.9); break;
        }
    }

    /// <summary>The music in a square, with the measures of a Mac. It keeps its place when nothing plays.</summary>
    private void Draw(DrawingContext g, Rect r)
    {
        var art = new Rect(r.X + Inside, r.Y + Inside, 40, 40);
        if (song?.Art is { } picture) g.Pill(art, 10, new ImageBrush(picture) { Stretch = Stretch.UniformToFill });
        else
        {
            g.Pill(art, 10, Paint.Brush(Paint.White, 0.14));
            if (song is not null) g.Draw(Icon.Note, art.X + 20, art.Y + 20, 23, false, Paint.White, stroke: 2);
        }
        var most = r.Width - 2 * Inside;
        var one = song is null || song.Artist == "";
        g.Label(song?.Title ?? Detail(Card.Music), art.X, r.Y + (one ? 79 : 71), 13, FontWeights.SemiBold, Paint.White, max: most);
        if (!one) g.Label(song!.Artist, art.X, r.Y + 87, 12, FontWeights.Normal, Paint.White, max: most);
        var keys = Keys(r);
        for (var i = 0; i < 3; i++)
        {
            double x = keys[i].X + 18, y = keys[i].Y + 18;
            var can = song is not null && (i == 1 || (i == 0 ? song.Back : song.Skips));
            if (can && arrow == keys[i]) g.DrawEllipse(Paint.Brush(Paint.White, 0.18), null, new(x, y), 17, 17);
            if (i == 1) g.Start(song?.Playing == true, x, y, 24, Paint.White, can ? 1 : 0.5);
            else g.Skip(i == 0, x, y, 23, Paint.White, can ? 1 : 0.4);
        }
    }

    private void Weekdays(DrawingContext g, Rect r)
    {
        const string names = "일월화수목금토";
        g.Label(Title(Card.Month), r.X + Inside + 6, r.Y + 24, 14, FontWeights.SemiBold, Paint.White);
        var (back, next) = Arrows(r);
        foreach (var (area, icon) in new[] { (back, Icon.Left), (next, Icon.Right) })
        {
            var middle = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
            if (arrow == area) g.DrawEllipse(Paint.Brush(Paint.White, 0.18), null, middle, 14, 14);
            g.Draw(icon, middle.X, middle.Y, 15, false, Paint.White, stroke: 2.4);
        }
        var (start, step) = (TodoList.MonthStart(month), (r.Width - 2 * Inside) / 7);
        for (var i = 0; i < 7; i++) g.Label($"{names[i]}", r.X + Inside + (i + 0.5) * step, r.Y + 55, 11, FontWeights.SemiBold, Paint.White, 0.75, TextAlignment.Center);
        for (var i = 0; i < TodoList.MonthDays; i++)
        {
            var day = start.AddDays(i);
            double x = r.X + Inside + (i % 7 + 0.5) * step, y = r.Y + Weeks - 5 + (i / 7 + 0.5) * Week;
            var today = day == DateTime.Today;
            if (today) g.Head(x, y, 26, 0.34); // As in the calendar widget.
            g.Label($"{day.Day}", x, y, 13, today ? FontWeights.Bold : FontWeights.SemiBold, Paint.White, day.Month == month.Month ? 1 : 0.4, TextAlignment.Center);
        }
    }

    private void Turn(int months)
    {
        month = months == 0 ? First(DateTime.Today) : month.AddMonths(months);
        AutomationProperties.SetHelpText(this, Title(Card.Month));
        InvalidateVisual();
    }

    private static readonly Brush Knob = Frozen(new LinearGradientBrush(Color.FromArgb(0xFA, 255, 255, 255), Color.FromArgb(0xE0, 0xF2, 0xF6, 0xFC), 90));
    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // Use

    /// <summary>The buttons are as low as on a Mac, but easier to hit than they look.</summary>
    private int Hit(Point p) => cards.FindIndex(c => (Simple(c.Card) ? Rect.Inflate(c.Area, Gap / 2, Gap) : c.Area).Contains(p));

    private void Slide(Card card, Point p)
    {
        var (from, to, _) = Track(cards.Find(c => c.Card == card).Area);
        var value = Math.Round(Math.Clamp((p.X - from) / (to - from), 0, 1), 2);
        if (value == Value(card)) return;
        if (card == Card.Sound) sound.Set((volume = value).Value);
        else light.Set((brightness = value).Value);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        // The upper half has only the name.
        if (Hit(p) is >= 0 and var i && Value(cards[i].Card) is not null && p.Y > cards[i].Area.Y + 28) Slide((held = cards[i].Card).Value, p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (held is { } card) { Slide(card, p); return; }
        var i = Hit(p);
        Rect? over = null;
        if (i >= 0 && cards[i].Card == Card.Month)
        {
            var (back, next) = Arrows(cards[i].Area);
            over = back.Contains(p) ? back : next.Contains(p) ? next : null;
        }
        else if (i >= 0 && cards[i].Card == Card.Music && Way(cards[i].Area, p) is { } way) over = Keys(cards[i].Area)[way + 1];
        if (i == hover && over == arrow) return;
        if (i != hover) (pointed, tip.IsOpen) = (DateTime.UtcNow, false);
        (hover, arrow) = (i, over);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hover < 0 || held is not null) return;
        tip.IsOpen = false;
        (hover, arrow) = (-1, null);
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        if (Hit(p) is not (>= 0 and var i)) return;
        if (cards[i].Card == Card.Month) { Turn(-Math.Sign(e.Delta)); return; }
        if (Value(cards[i].Card) is not { } value) return;
        var (from, to, _) = Track(cards[i].Area);
        Slide(cards[i].Card, new(from + (to - from) * (value + Math.Sign(e.Delta) * 0.04), p.Y));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        held = null;
        hover = Hit(e.GetPosition(this)); // It can have ended beside the card.
        InvalidateVisual();
    }

    protected override void OnClick(Point p)
    {
        if (Hit(p) is not (>= 0 and var i)) return;
        var (card, area) = cards[i];
        if (card == Card.Month)
        {
            var (back, next) = Arrows(area);
            if (back.Contains(p)) Turn(-1);
            else if (next.Contains(p)) Turn(1);
            else if (p.Y < back.Bottom) Turn(0); // The name of the month goes back to today.
            return;
        }
        if (card == Card.Music)
        {
            if (Way(area, p) is { } way) Play(way);
            return;
        }
        if (!Usable(card)) return;
        tip.IsOpen = false;
        pointed = DateTime.UtcNow;
        switch (card)
        {
            case Card.Capture: Photograph(); return;
            case Card.Dark:
                Appearance.Dark = dark = !dark;
                InvalidateVisual();
                return;
            case Card.Microphone: Hush(); return;
            case Card.Timer:
                Timer?.Call(1);
                InvalidateVisual();
                return;
        }
        // As on the Mac the circle switches it and the rest shows more.
        if (card == Card.Bluetooth && p.X < Circle(area).Right + 4) { Switch(); return; }
        Close();
        if (card == Card.Quick) Native.Press(0x5B, 0x41);
        else if (card == Card.Calculator) Shell.Open(Path.Combine(Environment.SystemDirectory, "calc.exe"));
        else Shell.Open(card switch
        {
            Card.Networks => "ms-availablenetworks:",
            Card.Network when status.Network != Link.Wired => "ms-availablenetworks:",
            Card.Network or Card.NetworkSettings => "ms-settings:network",
            Card.Bluetooth => "ms-settings:bluetooth",
            Card.Notices => "ms-actioncenter:",
            Card.SoundSettings => "ms-settings:sound",
            _ => "ms-settings:powersleep",
        });
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Hit(e.GetPosition(this)) is not (>= 0 and var i) || cards[i].Card != Card.Timer || !Counts) return;
        tip.IsOpen = false;
        pointed = DateTime.UtcNow;
        Timer!.Call(0);
        InvalidateVisual();
    }

    /// <summary>Sets a value on another thread. While it is busy only the newest one waits.</summary>
    private sealed class Latest(Action<double> set)
    {
        private double? next;
        private bool busy;

        public async void Set(double value)
        {
            next = value;
            if (busy) return;
            busy = true;
            while (next is { } now)
            {
                next = null;
                await Task.Run(() => set(now));
            }
            busy = false;
        }
    }

#if DESKKITTY_TESTS
    public double? Sound => volume;
    public DateTime Month => month;
    public Song? Song => song;
    public ToolTip Told => tip;
    public Point Key(int way) => Middle(Keys(cards.Find(c => c.Card == Card.Music).Area)[way + 1]);
    public Point Center(Card card) => Middle(cards.Find(c => c.Card == card).Area);
    public string About(Card card) => Detail(card);
    public Point Toggle => Middle(Circle(cards.Find(c => c.Card == Card.Bluetooth).Area));
    public Point Next => Middle(Arrows(cards.Find(c => c.Card == Card.Month).Area).Next);
    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    public Native.POINT At(Card card, double part)
    {
        var (from, to, y) = Track(cards.Find(c => c.Card == card).Area);
        var p = PointToScreen(new(from + (to - from) * part, y));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
