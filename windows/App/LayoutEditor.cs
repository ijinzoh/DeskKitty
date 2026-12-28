using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>Moves, resizes, adds and removes widgets. Only Save commits the preview to the current set of displays.</summary>
internal sealed class LayoutEditor
{
    private readonly Kitty app;
    private readonly Dictionary<Piece, (WidgetWindow Window, Handle Face)> covers = [];
    private readonly Dictionary<Piece, Level> levels = [];
    private readonly DispatcherTimer motion = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly Arrangement targets = [];
    private WidgetWindow? bar;
    private TextBlock? info;
    private Button? mode, more;
    private WidgetGallery? gallery;
    /// <summary>What was switched on before editing. Cancel puts it back.</summary>
    private (List<Piece> Shown, List<Piece> Terminals)? before;
    private Arrangement staged = [];
    private PushHistory history = new(), draft = new(), dragHistory = new();
    private Arrangement? dragOrigin;
    private (Piece Key, Box Start, int? Corner, double Dx, double Dy, DisplayInfo Display)? last;
    private List<DisplayInfo> displays = [];
    private bool dirty;

    public bool Active { get; private set; }
    public Arrangement Saved { get; private set; } = [];
    public bool Custom => Saved.Count > 0;
    public static bool Smart => !Settings.Now.FreePlacement;

    public LayoutEditor(Kitty app)
    {
        this.app = app;
        motion.Tick += (_, _) => StepMotion();
        SelectDisplays();
    }

    /// <summary>Hot-plugging never replaces a saved arrangement. Only an explicit edit does.</summary>
    public void SelectDisplays()
    {
        if (displays.SequenceEqual(Displays.All)) return;
        displays = Displays.All;
        Saved = Settings.Now.Profiles.Resolve(displays);
        history = Settings.Now.Profiles.HistoryFor(displays);
    }

    private void Persist()
    {
        Settings.Now.Profiles.Save(Saved, displays, history);
        Settings.Save();
    }

    private Box Bounded(Piece key, Box box, Box area) =>
        DisplayLayout.Bounded(key, box, area, app.ShelfSize, DefaultLayout.Horizontal(Settings.Now.ShelfPlace));

    /// <summary>Where every widget belongs now, including those without a saved position.</summary>
    public Arrangement Resolve()
    {
        var options = app.Options;
        var wanted = DefaultLayout.Fill(Active ? staged : Saved, options, Displays.Primary.Work);
        var owners = Active ? [] : Settings.Now.Profiles.Owners(displays);
        return DefaultLayout.Recover(wanted, options.Visible, (key, box) =>
            // Keep a widget on its own screen even if its old coordinates now touch another one.
            (owners.TryGetValue(key, out var id) ? displays.FirstOrDefault(d => d.Id == id) : null)?.Work ?? Displays.For(box).Work,
            app.ShelfSize, DefaultLayout.Horizontal(Settings.Now.ShelfPlace));
    }

    public void SetSmart(bool smart)
    {
        Settings.Now.FreePlacement = !smart;
        Settings.Save();
        if (Active) Hint();
    }

    private Arrangement Solve(
        Piece key, Box start, Box proposal, Box region, Arrangement frames, PushHistory memory, bool smart, bool snap, int? corner, bool proportional)
    {
        var next = new Arrangement(frames);
        if (!smart)
        {
            memory.Forget(key);
            next[key] = proposal;
            return next;
        }
        var visible = app.Options.Visible;
        var local = new Arrangement(frames.Where(p => p.Key == key || (visible.Contains(p.Key) && region.Contains(p.Value.Center))));
        var origin = memory.Resting(key, local);
        if (!region.Contains(start) || !origin.Values.All(region.Contains)) origin = local;
        if (!region.Contains(start)) origin[key] = proposal;
        var requested = snap && proposal != start
            ? SmartLayout.Snap(proposal, origin.Where(p => p.Key != key).Select(p => p.Value), corner, proportional) : proposal;
        if (snap && corner is not null && origin.TryGetValue(key, out var home)
            && Math.Abs(home.X - proposal.X) <= 3 && Math.Abs(home.Y - proposal.Y) <= 3
            && Math.Abs(home.W - proposal.W) <= 3 && Math.Abs(home.H - proposal.H) <= 3) requested = home;
        var result = SmartLayout.Fit(key, start, Bounded(key, requested, region), origin, region, b => Bounded(key, b, region));
        if (result is null) return next;
        foreach (var (k, box) in result) next[k] = box;
        memory.Record(key, origin, result);
        return next;
    }

    public void ResetPlacement(Piece key)
    {
        history.Forget(key);
        if (Saved.Remove(key)) Persist();
    }

    /// <summary>Save a spot for a new terminal. <paramref name="open"/> makes it visible.</summary>
    public void AddTerminal(Piece key, Piece source, Action open)
    {
        var before = Shown();
        var display = Displays.For(before[source]);
        var spot = DefaultLayout.NextTerminal(before[source], display.Work, [.. before.Values], display == Displays.Primary);
        open();
        history.Forget(key);
        Saved[key] = spot;
        Hold(before);
    }

    public void CloseTerminal(Piece key, Action close)
    {
        var before = Shown();
        before.Remove(key);
        close();
        history.Forget(key);
        Saved.Remove(key);
        Hold(before);
    }

    private Arrangement Shown()
    {
        var visible = app.Options.Visible;
        return new(app.Frames.Where(p => visible.Contains(p.Key)));
    }

    /// <summary>Save the spots of automatically placed widgets that would move otherwise.</summary>
    private void Hold(Arrangement before)
    {
        while (true)
        {
            var now = Resolve();
            var moved = before.Where(p => !Saved.ContainsKey(p.Key) && now[p.Key] != p.Value).ToList();
            if (moved.Count == 0) break;
            foreach (var (key, box) in moved) Saved[key] = box;
        }
        Persist();
    }

    /// <summary>Apply a size chosen in the menu to a widget that was already moved by hand.</summary>
    public void Preset(Piece key, Extent size)
    {
        if (!Saved.TryGetValue(key, out var start)) return;
        var region = Displays.For(start).Work;
        var frames = app.Frames;
        Saved = Solve(key, start, Bounded(key, start with { W = size.W, H = size.H }, region), region, frames, history, Smart, false, 1, false);
        Persist();
    }

    public void ResetAll()
    {
        history = new();
        Saved = [];
        Persist();
    }

    public void Begin()
    {
        if (Active) return;
        foreach (var terminal in app.Terminals.Values) terminal.Collapse();
        app.Dock.Hide();
        staged = app.Frames;
        draft = history.Copy();
        dirty = false;
        Active = true;
        var now = Settings.Now;
        before = ([.. Kinds.Where(On)], [.. now.TerminalWindows]);
        foreach (var key in Pieces.All.Where(now.Shows)) Cover(key);
        ShowBar();
        if (covers.Count == 0) OpenGallery();
    }

    /// <summary>Lift a widget over other windows and put the handles on it.</summary>
    private void Cover(Piece key)
    {
        var window = app.Window(key);
        if (!levels.ContainsKey(key)) levels[key] = window.Level;
        window.Level = Level.Top;
        var face = new Handle(this, key);
        var cover = new WidgetWindow(key.Label() + " 편집", face, Level.Top) { Transient = true };
        covers[key] = (cover, face);
        cover.Place(staged[key].Inset(-7));
        cover.SetVisible(true);
        cover.Raise();
    }

    // Adding and removing. The switches change at once, and Cancel puts them back.

    private static readonly Piece[] Kinds =
    [
        Piece.Clock, Piece.Weather, Piece.Calendar, Piece.Reminders, Piece.Garden, Piece.Monitor, Piece.Terminal, Piece.Focus, Piece.Today,
        Piece.Shelf,
    ];

    private static bool On(Piece kind) => kind == Piece.Terminal ? Settings.Now.Terminal : Settings.Now.Shows(kind);

    /// <summary>What the gallery offers. Another terminal can be added until there are four.</summary>
    public static List<Piece> Addable => [.. Kinds.Where(k => !On(k) || (k == Piece.Terminal && !Kitty.TerminalsFull))];

    /// <summary>Off in the checks, except in the one for this animation.</summary>
    public bool Fades { get; set; } = !Kitty.Testing;
    private bool Animated => SystemParameters.ClientAreaAnimation && Fades;

    /// <summary>Take a widget off the desktop. Its contents and its place are kept.</summary>
    public void Remove(Piece key)
    {
        if (!Active || !covers.ContainsKey(key)) return;
        var now = Settings.Now;
        var several = key.IsTerminal() && now.TerminalWindows.Count > 1;
        if (several && (!app.MayClose(key) || !Active || !covers.ContainsKey(key))) return;
        FinishMotion();
        if (several) now.TerminalWindows = [.. now.TerminalWindows.Where(k => k != key)];
        else now.Show(key, false);
        dirty = true;
        covers[key].Window.Close();
        covers.Remove(key);
        ShowChoices();
        if (Animated) Fade(app.Window(key), 0, () => { if (Active) app.ShowWidgets(); });
        else app.ShowWidgets();
    }

    private static void Fade(Window window, double to, Action? done = null)
    {
        var turn = new DoubleAnimation(1 - to, to, TimeSpan.FromMilliseconds(170));
        turn.Completed += (_, _) =>
        {
            done?.Invoke();
            window.BeginAnimation(UIElement.OpacityProperty, null);
        };
        window.BeginAnimation(UIElement.OpacityProperty, turn);
    }

    public void Add(Piece kind)
    {
        if (!Active || !Addable.Contains(kind)) return;
        if (kind == Piece.Garden && Settings.Now.GitHubUser.Length == 0 && !Kitty.Testing) app.ChooseGitHub(() => TurnOn(kind));
        else TurnOn(kind);
    }

    private void TurnOn(Piece kind)
    {
        if (!Active) return;
        FinishMotion();
        var now = Settings.Now;
        var occupied = covers.Keys.Select(k => staged[k]).ToList();
        Piece? another = null;
        if (kind == Piece.Terminal && now.Terminal)
        {
            var source = now.TerminalWindows[0];
            var key = Pieces.Terminals.First(k => !now.TerminalWindows.Contains(k));
            now.TerminalWindows = [.. now.TerminalWindows, key];
            another = key; // On a full screen it lies partly over the first one.
            if (!staged.TryGetValue(key, out var old) || occupied.Any(old.Intersects))
            {
                var display = Displays.For(staged[source]);
                staged[key] = DefaultLayout.NextTerminal(staged[source], display.Work, occupied, display == Displays.Primary);
            }
        }
        else now.Show(kind, true);
        dirty = true;
        app.CreateTerminals();
        foreach (var key in Pieces.All.Where(k => now.Shows(k) && !covers.ContainsKey(k)))
        {
            draft.Forget(key);
            // The place it had, unless another widget is there now.
            if (staged.TryGetValue(key, out var box) && occupied.Any(box.Intersects) && key != another) staged.Remove(key);
            if (!staged.ContainsKey(key)) staged[key] = Resolve()[key];
            occupied.Add(staged[key]);
            app.Put(key, staged[key]);
            app.Window(key).BeginAnimation(UIElement.OpacityProperty, null);
            if (!app.Window(key).IsVisible) app.Window(key).SetVisible(true);
            Cover(key);
            if (Animated) Fade(app.Window(key), 1);
        }
        app.ShowWidgets();
        ShowChoices();
        bar?.Raise();
        gallery?.Raise();
    }

    /// <summary>Put the switches back, for Cancel and when DeskKitty quits while editing.</summary>
    public void Revert()
    {
        if (before is not { } old) return;
        foreach (var kind in Kinds) Settings.Now.Show(kind, old.Shown.Contains(kind));
        Settings.Now.TerminalWindows = old.Terminals;
        before = null;
        Settings.Save();
    }

    private void ShowChoices()
    {
        if (more is not null)
        {
            more.IsEnabled = Addable.Count > 0;
            more.ToolTip = "바탕 화면에 없는 위젯을 미리 보고 넣습니다.";
        }
        if (Addable.Count == 0) CloseGallery();
        else if (bar is not null) gallery?.Fill(Addable, Settings.Now.Terminal, bar.Frame);
        Hint();
    }

    private void OpenGallery()
    {
        if (gallery is not null || bar is null || Addable.Count == 0) return;
        gallery = new(Add);
        gallery.Fill(Addable, Settings.Now.Terminal, bar.Frame);
        gallery.SetVisible(true);
        gallery.Raise();
        if (Animated) Fade(gallery, 1);
    }

    private void CloseGallery()
    {
        gallery?.Close();
        gallery = null;
    }

    private void ToggleGallery()
    {
        if (gallery is null) OpenGallery();
        else CloseGallery();
    }

    private void ShowBar()
    {
        info = new() { FontSize = 12.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        mode = new() { Width = 116, Padding = new(6, 0, 6, 0), ToolTip = "스마트 배치에서는 주변 위젯이 자동으로 자리를 옮깁니다." };
        mode.Click += (_, _) => SetSmart(!Smart);
        Button Make(string text, Action action, Brush? fill = null)
        {
            var b = new Button { Content = text, Margin = new(6, 0, 0, 0) };
            if (fill is not null) b.Background = fill;
            b.Click += (_, _) => action();
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        var row = new DockPanel { Margin = new(12, 10, 12, 10) };
        DockPanel.SetDock(mode, Dock.Left);
        row.Children.Add(mode);
        row.Children.Add(Make("완료", () => End(true), Paint.Brush(0x78d5ff, 0.36)));
        row.Children.Add(Make("취소", () => End(false)));
        row.Children.Add(Make("초기화", ResetPreview));
        more = Make("＋ 위젯 추가", ToggleGallery);
        row.Children.Add(more);
        row.Children.Add(info);
        bar = new("위젯 편집", new Backdrop { Radius = 20, Strength = 0.95, Child = row }, Level.Top, true) { Transient = true };
        bar.PreviewKeyDown += BarKey;
        bar.PreviewKeyUp += (_, e) => { if (Modifier(e)) { UpdateModifiers(); e.Handled = true; } };
        row.Background = Brushes.Transparent;
        row.MouseLeftButtonDown += (_, _) => MoveBar();
        var area = Displays.Primary.Work;
        bar.Place(new(Math.Round(area.MidX - 341), area.Bottom - 68, 682, 52));
        bar.SetVisible(true);
        ShowChoices();
        bar.Raise();
        Native.SetForegroundWindow(bar.Handle);
        bar.Activate();
    }

    private void MoveBar()
    {
        CloseGallery();
        bar?.DragMove();
        // Windows moved it, so the frame is read again for the gallery.
        if (bar is null || !Native.GetWindowRect(bar.Handle, out var r)) return;
        var display = Displays.At((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2) ?? Displays.Primary;
        var corner = display.ToLayout(r.Left, r.Top);
        bar.Place(bar.Frame with { X = corner.X, Y = corner.Y });
    }

    private static bool Modifier(KeyEventArgs e) =>
        (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift;

    private void BarKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && gallery is not null) CloseGallery();
        else if (e.Key == Key.Escape) End(false);
        else if (e.Key == Key.Enter) End(true);
        else if (Modifier(e)) UpdateModifiers();
        else return;
        e.Handled = true;
    }

    private static bool Down(int key) => (Native.GetAsyncKeyState(key) & 0x8000) != 0;

    private void UpdateModifiers()
    {
        if (last is { } l) Drag(l.Key, l.Start, l.Corner, l.Dx, l.Dy, l.Display, Down(0x10), Down(0x12));
    }

    public void StartDrag(Piece key)
    {
        FinishMotion();
        CloseGallery();
        dragOrigin = new(staged);
        dragHistory = draft.Copy();
        last = null;
        BringForward(key);
        Describe(key);
    }

    public void StopDrag()
    {
        dragOrigin = null;
        last = null;
        Hint();
    }

    public Box Frame(Piece key) => staged[key];

    public void Drag(Piece key, Box start, int? corner, double dx, double dy, DisplayInfo display, bool proportional, bool free)
    {
        if (!Active) return;
        Box r;
        var region = display.Work;
        if (corner is { } c)
        {
            region = Displays.For(start).Work;
            var left = c % 2 == 0;
            var lower = c < 2;
            var gx = left ? -dx : dx;
            var gy = lower ? dy : -dy;
            var min = key.Minimum();
            var w = Math.Max(min.W, start.W + gx);
            var h = Math.Max(min.H, start.H + gy);
            if (key is Piece.Clock or Piece.Shelf || proportional)
            {
                var relative = (start.W * gx + start.H * gy) / (start.W * start.W + start.H * start.H);
                var scale = Math.Max(1 + relative, Math.Max(min.W / start.W, min.H / start.H));
                (w, h) = (start.W * scale, start.H * scale);
            }
            r = Bounded(key, new(left ? start.Right - w : start.X, lower ? start.Y : start.Bottom - h, w, h), region);
            if (left) r = r with { X = start.Right - r.W };
            if (!lower) r = r with { Y = start.Bottom - r.H };
            r = Bounded(key, r, region);
        }
        else r = Bounded(key, start.Offset(dx, dy), region);
        var memory = (dragOrigin is null ? draft : dragHistory).Copy();
        if (dragOrigin is not null) last = (key, start, corner, dx, dy, display);
        var next = Solve(key, start, r, region, dragOrigin ?? staged, memory, Smart && !free, true, corner,
            proportional || key is Piece.Clock or Piece.Shelf);
        draft = memory;
        dirty = true;
        Preview(next, key, SystemParameters.ClientAreaAnimation && !Kitty.Testing);
        Describe(key);
        if (Smart && free && info is not null) info.Text = "Alt · 자유 배치";
    }

    /// <summary>The dragged widget tracks the pointer. Neighbours glide to their latest destination.</summary>
    private void Preview(Arrangement next, Piece root, bool animate)
    {
        foreach (var (key, box) in next)
        {
            if (staged.TryGetValue(key, out var old) && old == box) continue;
            if (!animate || key == root || app.Window(key).Frame.Size != box.Size)
            {
                targets.Remove(key);
                Put(key, box);
            }
            else targets[key] = box;
        }
        staged = next;
        if (targets.Count > 0) motion.Start();
    }

    private void Put(Piece key, Box box)
    {
        app.Put(key, box);
        if (covers.TryGetValue(key, out var cover)) cover.Window.Place(box.Inset(-7));
    }

    private void StepMotion()
    {
        foreach (var (key, end) in targets.ToArray())
        {
            var now = app.Window(key).Frame;
            var dx = end.X - now.X;
            var dy = end.Y - now.Y;
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 2)
            {
                Put(key, end);
                targets.Remove(key);
            }
            else Put(key, now.Offset(Math.Round(dx * 0.42), Math.Round(dy * 0.42)));
        }
        if (targets.Count == 0) motion.Stop();
    }

    private void FinishMotion()
    {
        motion.Stop();
        foreach (var (key, end) in targets) Put(key, end);
        targets.Clear();
    }

    public void BringForward(Piece key)
    {
        app.Window(key).Raise();
        if (covers.TryGetValue(key, out var cover)) cover.Window.Raise();
        bar?.Raise();
    }

    private void Describe(Piece key)
    {
        if (info is not null) info.Text = $"{key.Label()}    {staged[key].W:0} × {staged[key].H:0}";
    }

    private void Hint()
    {
        if (mode is not null) mode.Content = Smart ? "스마트 배치" : "자유 배치";
        if (info is not null) info.Text = covers.Count == 0 ? "위젯 추가를 눌러 고르세요" : Smart ? "Alt를 누르는 동안 자유 배치" : "모서리를 끌어 크기 조절";
    }

    public void ResetPreview()
    {
        if (!Active) return;
        FinishMotion();
        StopDrag();
        draft = new();
        staged = [];
        staged = Resolve();
        foreach (var (key, box) in staged) Put(key, box);
        dirty = true;
        reset = true;
    }

    private bool reset;

    public void End(bool commit)
    {
        if (!Active) return;
        FinishMotion();
        StopDrag();
        CloseGallery();
        if (!commit) Revert();
        before = null;
        Active = false;
        foreach (var (key, level) in levels) app.Window(key).Level = level;
        // Removed terminals end now, and those added before Cancel go again.
        foreach (var key in Pieces.Terminals.Where(k => levels.ContainsKey(k) && !Settings.Now.TerminalWindows.Contains(k)))
        {
            app.EndTerminal(key);
            if (key != Piece.Terminal) staged.Remove(key);
        }
        if (commit && dirty && displays.SequenceEqual(Displays.All))
        {
            // A preview that still matches the default layout is stored as a reset.
            Saved = [];
            var standard = Resolve();
            Saved = reset && standard.All(p => staged.TryGetValue(p.Key, out var b) && b == p.Value) ? [] : staged;
            history = draft;
            Persist();
        }
        else if (commit) Settings.Save();
        reset = false;
        bar?.Close();
        (bar, info, mode, more) = (null, null, null, null);
        foreach (var cover in covers.Values) cover.Window.Close();
        covers.Clear();
        levels.Clear();
        staged = [];
        app.Apply();
    }

#if DESKKITTY_TESTS
    public WidgetWindow? Bar => bar;
    public int CoverCount => covers.Count;
    public WidgetGallery? Gallery => gallery;
    public Button? More => more;
    public Handle Face(Piece key) => covers[key].Face;
#endif

    /// <summary>Transparent layer with three corner grips and a remove button at the top left. Corners: bottom left, bottom right, top left, top right.</summary>
    internal sealed class Handle : FrameworkElement
    {
        private readonly LayoutEditor editor;
        private readonly Piece key;
        private Box original;
        private Vec origin;
        private int? corner;
        private bool tracking, pressing;
        public static readonly Rect Badge = new(1, 1, 20, 20);

        public Handle(LayoutEditor editor, Piece key)
        {
            this.editor = editor;
            this.key = key;
            Cursor = Cursors.SizeAll;
        }

        private Point[] Dots => [new(7, ActualHeight - 7), new(ActualWidth - 7, ActualHeight - 7), new(7, 7), new(ActualWidth - 7, 7)];

        private static readonly int[] Grips = [0, 1, 3];

        private int? Grip(Point p)
        {
            var dots = Dots;
            foreach (var i in Grips) if (Math.Abs(dots[i].X - p.X) <= 13 && Math.Abs(dots[i].Y - p.Y) <= 13) return i;
            return null;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (Badge.Contains(e.GetPosition(this)))
            {
                pressing = CaptureMouse();
                InvalidateVisual();
                return;
            }
            editor.StartDrag(key);
            original = editor.Frame(key);
            origin = Displays.Cursor(out _);
            corner = Grip(e.GetPosition(this));
            tracking = CaptureMouse();
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!tracking)
            {
                var at = e.GetPosition(this);
                Cursor = Badge.Contains(at) ? Cursors.Hand : Grip(at) switch { 0 or 3 => Cursors.SizeNESW, 1 or 2 => Cursors.SizeNWSE, _ => Cursors.SizeAll };
                return;
            }
            var p = Displays.Cursor(out var display);
            editor.Drag(key, original, corner, p.X - origin.X, p.Y - origin.Y, display, Down(0x10), Down(0x12));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            var remove = pressing && Badge.Contains(e.GetPosition(this));
            ReleaseMouseCapture();
            // Later, because this window closes.
            if (remove) Dispatcher.BeginInvoke(() => editor.Remove(key));
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            pressing = false;
            InvalidateVisual();
            if (!tracking) return;
            tracking = false;
            editor.StopDrag();
        }

        protected override void OnRender(DrawingContext g)
        {
            var r = new Rect(7, 7, Math.Max(1, ActualWidth - 14), Math.Max(1, ActualHeight - 14));
            var tint = tracking ? 0x9deaff : Paint.White;
            // Nearly transparent pixels still receive the mouse. Fully transparent ones do not.
            g.DrawRectangle(Paint.Brush(Paint.White, 0.008), null, new(0, 0, ActualWidth, ActualHeight));
            g.Pill(r, 14, Paint.Brush(Paint.White, tracking ? 0.06 : 0.02), Paint.Line(0x242331, 0.4, 3));
            g.Pill(r, 14, null, Paint.Line(tint, 0.95, 1.4));
            var dots = Dots;
            foreach (var i in Grips) g.DrawEllipse(Paint.Brush(tint), Paint.Line(0x131620, 0.62, 1), dots[i], 5.5, 5.5);
            g.Pill(Badge, 10, Paint.Brush(pressing ? 0xb9bcc6 : 0xeceef3), Paint.Line(0x131620, 0.4, 1));
            g.Pill(new(6, 9.9, 10, 2.2), 1.1, Paint.Brush(0x20232c));
        }
    }
}
