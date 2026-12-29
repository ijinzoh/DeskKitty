using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>Finds applications and the files of the user by name, in the middle of the screen. Everything it needs is gone when it closes.</summary>
internal sealed class SearchWindow : WidgetWindow
{
    private const double Wide = 560, Inside = 8, Ask = 50, Row = 46, Caption = 25, Foot = 30, Round = 22, Picture = 32;
    private const int Blue = 0x0a66e0, Gray = 0x5b5f6b, Apps = 3, Files = 4, Folders = 2;
    private const double Tallest = 2 * Inside + Ask + 9 + 3 * Caption + (Apps + Files + Folders) * Row + Foot;

    private sealed record Found(string Name, string Details, string Target, Hit Hit, string Group);

    private static SearchWindow? shown;
    /// <summary>It is shown at once the next time and read again meanwhile.</summary>
    private static List<(string Name, string Item)>? installed;

    private readonly CancellationTokenSource stop = new();
    private readonly FileSearch search;
    private readonly DisplayInfo screen;
    private readonly nint before = Native.GetForegroundWindow();
    private readonly string keys;
    private readonly Face face;
    private readonly TextBox input = new()
    {
        FontSize = 22, FontWeight = FontWeights.Medium, MaxLength = 80, Padding = new(0), Background = Brushes.Transparent, Foreground = Paint.Brush(Bubble.Ink),
        CaretBrush = Paint.Brush(Blue), SelectionBrush = Paint.Brush(Blue), VerticalContentAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Margin = new(Bubble.Shade + Inside + 51, Bubble.Shade + Inside + 7, 0, 0), Width = Wide - 2 * Inside - 65, Height = Ask - 14,
    };
    private readonly Dictionary<string, ImageSource?> pictures = new(StringComparer.OrdinalIgnoreCase);
    private Query query = new("");
    private List<FoundFile> files = [];
    private List<Found> rows = [];
    private int chosen;
    private string? switched;
    private bool looking, again, answered, drawing, closing;
    /// <summary>The arrow keys were used last, so the space bar is not a letter.</summary>
    private bool moved;

    private SearchWindow(DisplayInfo screen, string keys) : base("검색", null, Level.Top, true)
    {
        (this.screen, this.keys) = (screen, keys);
        Transient = true;
        search = new(stop.Token);
        face = new(this);
        Content = new Grid { Children = { face, input } };
        AutomationProperties.SetName(input, "앱과 파일 이름으로 찾기");
        input.TextChanged += (_, _) => Typed();
        PreviewKeyDown += Pressed;
        // Letting go of Alt must not open the menu that windows have at Alt + Space.
        HwndSource.FromHwnd(Handle)!.AddHook((nint _, int message, nint w, nint _, ref bool handled) =>
        {
            if (message == 0x112 && ((int)w & 0xFFF0) == 0xF100) handled = true; // SC_KEYMENU
            return IntPtr.Zero;
        });
        Deactivated += (_, _) => Leave(false);
        Closed += (_, _) =>
        {
            closing = true;
            stop.Cancel();
            if (shown == this) shown = null;
            PreviewWindow.Changed -= Redraw;
            PreviewWindow.Leave();
        };
        PreviewWindow.Changed += Redraw;
    }

    private void Redraw() => face.InvalidateVisual();

    /// <summary>Opens it on the screen with the pointer, or closes it.</summary>
    /// <param name="keys">What opens it, for the hint.</param>
    public static void Toggle(string? keys)
    {
        if (shown is not null)
        {
            shown.Leave(true);
            return;
        }
        if (Native.SHQueryUserNotificationState(out var state) == 0 && state == 3) return; // A game over the full screen.
        Displays.Cursor(out var screen);
        shown = new(screen, keys is null ? "Esc로 닫기" : $"{keys}로 열고 Esc로 닫기");
        var work = screen.Work;
        var y = Math.Max(8, Math.Min(work.H * 0.18, work.H - Tallest - 8));
        var frame = new Box(Math.Round(work.MidX - Wide / 2 - Bubble.Shade), Math.Round(work.Y + y - Bubble.Shade), Wide + 2 * Bubble.Shade, Tallest + 2 * Bubble.Shade);
        shown.face.Behind = Shot.Take(screen, frame);
        shown.Place(frame);
        shown.SetVisible(true);
        shown.Raise();
        shown.Front();
        shown.Activate();
        shown.input.Focus();
        shown.ReadApps();
    }

    /// <summary>Takes the keyboard, on the second try together with the application that has it. The Start menu never lets go.</summary>
    private void Front()
    {
        if (Native.SetForegroundWindow(Handle) && Native.GetForegroundWindow() == Handle) return;
        var (own, other) = (Native.GetCurrentThreadId(), Native.GetWindowThreadProcessId(before, out _));
        if (before == 0 || other == own || !Native.AttachThreadInput(own, other, true)) return;
        try { Native.SetForegroundWindow(Handle); }
        finally { Native.AttachThreadInput(own, other, false); }
    }

    /// <param name="back">To the window that was in front before.</param>
    private void Leave(bool back)
    {
        if (closing) return;
        closing = true;
        if (back && before != 0 && Native.IsWindow(before)) Native.SetForegroundWindow(before);
        Close();
    }

    private void ReadApps()
    {
        // The list of applications belongs to Explorer, which wants a thread of this kind.
        var thread = new Thread(() =>
        {
            var apps = DeskKitty.Apps.Installed();
            Dispatcher.BeginInvoke(() =>
            {
                installed = apps;
                if (!closing) Fill();
            });
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // Finding

    private void Typed()
    {
        query = new(input.Text);
        (chosen, answered, moved) = (0, false, false);
        PreviewWindow.Leave();
        if (query.Empty) files = [];
        Fill();
        if (!query.Empty) Look();
    }

    /// <summary>One question at a time. What is typed meanwhile is asked afterwards.</summary>
    private async void Look()
    {
        again = true;
        if (looking) return;
        looking = true;
        while (again && !closing)
        {
            again = false;
            await Task.Delay(90);
            var asked = query;
            if (closing || asked.Empty) break;
            var found = await Task.Run(() => search.Find(asked));
            if (closing || asked != query) continue;
            (files, answered) = (found, true);
            Fill();
        }
        looking = false;
    }

    private void Fill()
    {
        var kept = chosen > 0 && chosen < rows.Count ? rows[chosen].Target : null;
        rows = [];
        switched = null;
        if (!query.Empty)
        {
            var apps = query.Pick(installed ?? [], a => a.Name, out var other)
                .OrderBy(a => a.Hit.Rank).ThenBy(a => a.Item.Name.Length).ThenBy(a => a.Item.Name, StringComparer.CurrentCultureIgnoreCase);
            // The files of the last letters stay until the index has answered, unless they no longer fit.
            var mine = query.Pick(files, f => f.Name, out var otherFiles).OrderBy(f => f.Hit.Rank / 2).ThenByDescending(f => f.Item.When).ToList();
            var now = DateTime.Now;
            rows.AddRange(apps.Take(Apps).Select(a => new Found(a.Item.Name, "앱", a.Item.Item, a.Hit, "앱")));
            rows.AddRange(mine.Where(f => !f.Item.Folder).Take(Files).Select(f =>
                new Found(f.Item.Name, FoundFile.Place(f.Item.Path, FileSearch.Known) + " · " + RecentFile.Age(f.Item.When, now), f.Item.Path, f.Hit, "파일")));
            rows.AddRange(mine.Where(f => f.Item.Folder).Take(Folders).Select(f => new Found(f.Item.Name, FoundFile.Place(f.Item.Path, FileSearch.Known), f.Item.Path, f.Hit, "폴더")));
            if (other || otherFiles) switched = query.Other!.Text;
        }
        chosen = kept is null ? 0 : Math.Max(0, rows.FindIndex(r => r.Target == kept));
        Changed();
        Draw();
    }

    private void Changed()
    {
        AutomationProperties.SetHelpText(input, chosen < rows.Count ? $"{rows[chosen].Group}, {rows[chosen].Name}, {rows[chosen].Details}" : "");
        face.InvalidateVisual();
        if (PreviewWindow.Shown is null) return;
        if (Previewed is { } path) Preview(path);
        else PreviewWindow.Leave();
    }

    /// <summary>The chosen file or folder. Applications have no preview.</summary>
    private string? Previewed => Settings.Now.Preview && chosen < rows.Count && rows[chosen].Group != "앱" ? rows[chosen].Target : null;

    private void Preview(string path) => PreviewWindow.Show(path, screen, double.MaxValue, target =>
    {
        Leave(false);
        Shell.Open(target);
    });

    /// <summary>Reads the icons without holding up the names.</summary>
    private async void Draw()
    {
        if (drawing) return;
        drawing = true;
        while (!closing && rows.Find(r => !pictures.ContainsKey(r.Target)) is { } next)
        {
            pictures[next.Target] = await Task.Run(() => Shell.Picture(next.Target, 64, false));
            face.InvalidateVisual();
        }
        drawing = false;
    }

    // Choosing

    private void Pressed(object sender, KeyEventArgs e)
    {
        // A Korean keyboard gives the key with another name.
        var space = e.Key == Key.Space || (e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.Space);
        if (space && Keyboard.Modifiers == ModifierKeys.None && (moved || PreviewWindow.Shown is not null) && Previewed is { } path)
        {
            e.Handled = true;
            if (PreviewWindow.Shown is null) Preview(path);
            else PreviewWindow.Leave();
            return;
        }
        if (e.Key is Key.Down or Key.Up or Key.Tab) moved = true;
        switch (e.Key)
        {
            case Key.Escape when PreviewWindow.Shown is not null: PreviewWindow.Leave(); break;
            case Key.Escape: Leave(true); break;
            case Key.Enter: Open(chosen); break;
            case Key.Down or Key.Tab when rows.Count > 0: chosen = (chosen + 1) % rows.Count; break;
            case Key.Up when rows.Count > 0: chosen = (chosen + rows.Count - 1) % rows.Count; break;
            case Key.Down or Key.Up or Key.Tab: break;
            default: return;
        }
        e.Handled = true;
        if (!closing) Changed();
    }

    private void Open(int i)
    {
        if (i < 0 || i >= rows.Count) return;
        var target = rows[i].Target;
        Leave(false);
        Shell.Open(target);
    }

    /// <summary>Everything except the text that is typed.</summary>
    private sealed class Face(SearchWindow window) : FrameworkElement
    {
#if DESKKITTY_TESTS
        /// <summary>For a picture as on a PC with the index, which these machines do not have.</summary>
        public static bool Plain { get; set; }
#else
        private const bool Plain = false;
#endif
        private readonly Pane pane = new();
        private Scenery? behind;
        private Shot? shot;
        private Point last = new(double.NaN, 0);

        /// <summary>The screen without the window.</summary>
        public Shot? Behind { set => shot = value; }

        /// <summary>The top of every row, and where the last one ends.</summary>
        private List<double> Tops(out double end)
        {
            var tops = new List<double>();
            end = Bubble.Shade + Inside + Ask;
            if (window.rows.Count > 0) end += 9;
            for (var i = 0; i < window.rows.Count; i++)
            {
                if (i == 0 || window.rows[i].Group != window.rows[i - 1].Group) end += Caption;
                tops.Add(end);
                end += Row;
            }
            return tops;
        }

        public Rect Place(int i) => new(Bubble.Shade + Inside, Tops(out _)[i], Wide - 2 * Inside, Row);

        private int Hit(Point p) => Enumerable.Range(0, window.rows.Count).Where(i => Place(i).Contains(p)).DefaultIfEmpty(-1).First();

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            // New rows below a resting pointer do not count.
            var moved = !double.IsNaN(last.X) && p != last;
            last = p;
            if (!moved || Hit(p) is not (>= 0 and var i) || i == window.chosen) return;
            window.chosen = i;
            window.Changed();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => window.Open(Hit(e.GetPosition(this)));

        private string? Note => window.query.Empty || Plain ? null
            : window.search.Alone ? "Windows의 파일 색인이 꺼져 있어 바탕 화면, 다운로드, 문서에서만 찾습니다."
            : window.rows.Count == 0 && window.answered ? "이 이름의 앱이나 파일이 없습니다." : null;

        protected override void OnRender(DrawingContext g)
        {
            if (PresentationSource.FromVisual(this) is null) return;
            var (x, y, w, h) = window.screen.ToPixels(window.Frame);
            var scale = window.screen.Scale;
            behind ??= shot?.Behind(x, y, w, h, Bubble.Blur * scale);
            shot = null;
            var (tops, note) = (Tops(out var end), Note);
            if (note is not null) end += Foot;
            var body = new Rect(Bubble.Shade, Bubble.Shade, Wide, end + Inside - Bubble.Shade);
            // Only as large as it has to be, because every pixel is computed.
            pane.Draw(g, behind, new(x, y), scale, body, Round, null, GlassLook.Page, new(0, 0, Wide + 2 * Bubble.Shade, body.Bottom + Bubble.Shade));

            double left = body.X + Inside, right = body.Right - Inside, middle = Bubble.Shade + Inside + Ask / 2;
            var pen = Paint.Line(Gray, 1, 2.3, true);
            g.DrawEllipse(null, pen, new(left + 24.5, middle - 1.5), 6.5, 6.5);
            g.DrawLine(pen, new(left + 29.4, middle + 3.4), new(left + 34.5, middle + 8.5));
            var text = window.input.Text;
            if (text.Length == 0) g.Label("앱과 파일 찾기", left + 53, middle, 22, FontWeights.Medium, Gray, 0.62);
            Hint(g, window.switched is { } word ? Hangul.Toward(word, $"‘{word}’") + " 찾음" : window.keys, text, left + 53, right - 8, middle);
            if (tops.Count > 0) g.DrawRectangle(Paint.Brush(0, 0.12), null, new(left + 6, Bubble.Shade + Inside + Ask + 3, right - left - 12, 1));

            for (var i = 0; i < tops.Count; i++)
            {
                var row = window.rows[i];
                if (i == 0 || row.Group != window.rows[i - 1].Group) g.Label(row.Group, left + 12, tops[i] - Caption / 2 + 1, 12, FontWeights.SemiBold, Gray);
                Entry(g, row, new(left, tops[i], right - left, Row), i == window.chosen);
            }
            if (note is not null) g.Label(note, left + 12, end - Foot / 2, 12.5, FontWeights.Normal, Gray, max: right - left - 24);
        }

        /// <summary>The pill at the right end. It makes room for a long text.</summary>
        private static void Hint(DrawingContext g, string hint, string text, double from, double right, double middle)
        {
            var label = Paint.Text(hint, 12.5, FontWeights.SemiBold, Paint.Brush(0x0a56c0));
            var pill = new Rect(right - label.Width - 22, middle - 13, label.Width + 22, 26);
            var typed = Paint.Text(text, 22, FontWeights.Medium, Brushes.Black).WidthIncludingTrailingWhitespace;
            if (from + Math.Max(typed, text.Length == 0 ? 140 : 0) + 16 > pill.X) return;
            g.Pill(pill, 13, Paint.Brush(0xdce9fd));
            g.DrawText(label, new(pill.X + 11, middle - label.Height / 2 - 0.5));
        }

        private void Entry(DrawingContext g, Found row, Rect r, bool on)
        {
            if (on) g.Pill(r, 12, Paint.Brush(Blue));
            if (window.pictures.TryGetValue(row.Target, out var picture) && picture is not null)
            {
                var k = Picture / Math.Max(picture.Width, picture.Height);
                double w = picture.Width * k, h = picture.Height * k;
                g.DrawImage(picture, new(r.X + 10 + (Picture - w) / 2, r.Y + (r.Height - h) / 2, w, h));
            }
            var left = r.X + 10 + Picture + 12;
            var most = r.Right - 12 - left;
            if (on)
            {
                var enter = Paint.Text("Enter로 열기", 12, FontWeights.SemiBold, Brushes.White);
                var key = new Rect(r.Right - 10 - enter.Width - 18, r.Y + r.Height / 2 - 12, enter.Width + 18, 24);
                g.Pill(key, 6, Paint.Brush(Paint.White, 0.24));
                g.DrawText(enter, new(key.X + 9, key.Y + 12 - enter.Height / 2 - 0.5));
                if (window.moved && window.Previewed is not null)
                {
                    var look = Paint.Text(PreviewWindow.Shown is null ? "스페이스로 미리보기" : "스페이스로 닫기", 12, FontWeights.SemiBold, Brushes.White);
                    key = new(key.X - 8 - look.Width - 18, key.Y, look.Width + 18, key.Height);
                    g.Pill(key, 6, Paint.Brush(Paint.White, 0.24));
                    g.DrawText(look, new(key.X + 9, key.Y + 12 - look.Height / 2 - 0.5));
                }
                most = key.X - 10 - left;
            }
            var name = Paint.Text(row.Name, 14, FontWeights.SemiBold, Paint.Brush(on ? Paint.White : Bubble.Ink));
            foreach (var (from, length) in row.Hit.Parts)
            {
                if (on) name.SetTextDecorations(TextDecorations.Underline, from, length);
                else name.SetForegroundBrush(Paint.Brush(Blue), from, length);
            }
            (name.MaxTextWidth, name.MaxLineCount, name.Trimming) = (most, 1, TextTrimming.CharacterEllipsis);
            g.DrawText(name, new(left, r.Y + 15 - name.Height / 2));
            g.Label(row.Details, left, r.Y + 32, 11.5, FontWeights.Normal, on ? Paint.White : Gray, max: most);
        }
    }

#if DESKKITTY_TESTS
    public static SearchWindow? Shown => shown;
    public static bool Plain { set => Face.Plain = value; }
    public string Text { get => input.Text; set => input.Text = value; }
    public string? Switched => switched;
    public bool Answered => answered;
    public bool Alone => search.Alone;
    public int Chosen => chosen;
    public List<(string Name, string Details, string Target)> Rows => [.. rows.Select(r => (r.Name, r.Details, r.Target))];
    public bool Drawn => rows.TrueForAll(r => pictures.TryGetValue(r.Target, out var p) && p is not null);
    public Native.POINT Middle(int i)
    {
        var r = face.Place(i);
        var p = face.PointToScreen(new(r.X + r.Width / 2, r.Y + r.Height / 2));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
