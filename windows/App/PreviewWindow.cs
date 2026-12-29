using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// Shows what is in a file, large and in the middle of the screen. It never takes the keyboard, so the arrow keys
/// still choose files in the window below. Everything it needs is gone when it closes.
/// </summary>
internal sealed class PreviewWindow : WidgetWindow
{
    private const double Inside = 8, Head = 46, Round = 22, Around = 24, Least = 384;
    private const int Blue = 0x0a56c0, Gray = 0x5b5f6b;

    private static PreviewWindow? shown;
    /// <summary>It was opened or closed.</summary>
    public static event Action? Changed;

    private readonly DisplayInfo screen;
    /// <summary>The largest content, in units.</summary>
    private readonly Extent room;
    private readonly Box area;
    private readonly Action<string> open;
    private readonly Face face;
    private readonly Marks marks;
    private readonly TextBox text = new()
    {
        IsReadOnly = true, Focusable = false, IsTabStop = false, BorderThickness = new(0), Background = Brushes.Transparent, Foreground = Paint.Brush(Bubble.Ink),
        TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new(14, 14, 14, 14), Cursor = Cursors.Arrow, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    private Scenery? behind;
    private PreviewFile? file;
    private Extent size;
    private string wanted;
    private int turn;
    private bool closing;
    /// <summary>The file is read, not only its name and icon.</summary>
    public bool Ready { get; private set; }

    private PreviewWindow(string path, DisplayInfo screen, double floor, Action<string> open) : base("미리보기", null, Level.Top)
    {
        (this.screen, this.open, wanted) = (screen, open, path);
        Transient = true;
        var work = screen.Work;
        double bottom = Math.Min(work.Bottom, floor) - Around, top = work.Y + Around;
        room = new(Math.Max(Least, Math.Min(work.W * 0.74, 1180)), Math.Max(200, Math.Min(bottom - top, work.H * 0.86) - Head - 2 * Inside));
        var (w, h) = (room.W + 2 * Inside + 2 * Bubble.Shade, room.H + Head + 2 * Inside + 2 * Bubble.Shade);
        area = new(Math.Round(work.MidX - w / 2), Math.Round((top + bottom - h) / 2), w, h);
        (face, marks) = (new(this), new(this));
        text.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => marks.InvalidateVisual()));
        Content = new Grid { Children = { face, text, marks } };
        Closed += (_, _) => End();
    }

    /// <summary>The file it shows or is about to show. Null while it is closed.</summary>
    public static string? Shown => shown?.wanted;
    public static nint Window => shown?.Handle ?? 0;

    /// <summary>Whether a point of the layout is on it.</summary>
    public static bool Covers(Vec p) => shown is { IsVisible: true } w && w.Frame.Inset(Bubble.Shade).Contains(p);

    /// <summary>Opens it, or goes on to another file.</summary>
    /// <param name="floor">It ends above this line.</param>
    /// <param name="open">Opens the file in its own application, after a click on the button.</param>
    public static void Show(string path, DisplayInfo screen, double floor, Action<string> open)
    {
        if (shown is not null)
        {
            if (path == shown.wanted) return;
            shown.wanted = path;
            shown.Load();
            return;
        }
        shown = new(path, screen, floor, open);
        shown.Load();
        Changed?.Invoke();
    }

    public static void Leave() => shown?.Close();

    private void End()
    {
        if (closing) return;
        closing = true;
        turn++;
        if (shown == this) shown = null;
        Forget(file);
        file = null;
        Changed?.Invoke();
    }

    /// <summary>A page may still be drawn on another thread.</summary>
    private void Forget(PreviewFile? old)
    {
        if (old is not null) face.Quiet.ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
    }

    private double PageWide => Math.Min(720, room.W) - 2 * Around;

    private async void Load()
    {
        var me = ++turn;
        Ready = false;
        var path = wanted;
        int w = (int)(room.W * screen.Scale), h = (int)(room.H * screen.Scale), page = (int)(PageWide * screen.Scale);
        var reading = Task.Run(() => PreviewFile.Read(path, w, h, page));
        // A large file can take a moment. Its name and icon do not wait for it.
        if (await Task.WhenAny(reading, Task.Delay(300)) != reading && me == turn)
        {
            var quick = await Task.Run(() => PreviewFile.Read(path, w, h, page, true));
            if (me == turn && !reading.IsCompleted && quick is not null) Present(quick);
        }
        var found = await reading;
        if (me != turn) found?.Dispose();
        else if (found is null) Close(); // It is gone.
        else
        {
            Present(found);
            Ready = true;
        }
    }

    private void Present(PreviewFile next)
    {
        Forget(file);
        file = next;
        size = next.Kind switch
        {
            PreviewKind.Picture => PreviewText.Fit(next.Picture!.PixelWidth / screen.Scale, next.Picture.PixelHeight / screen.Scale, room) is var fit
                ? new(Math.Max(Least, fit.W), Math.Max(216, fit.H)) : default,
            PreviewKind.Pdf => new(Math.Min(720, room.W), room.H),
            PreviewKind.Text or PreviewKind.Code => new(Math.Min(720, room.W), Math.Min(560, room.H)),
            _ => new(Least, 168),
        };
        size = new(Math.Round(size.W), Math.Round(size.H));
        var written = next.Kind is PreviewKind.Text or PreviewKind.Code;
        text.Visibility = written ? Visibility.Visible : Visibility.Collapsed;
        (text.Width, text.Height) = (size.W, size.H);
        text.Margin = new(Bubble.Shade + Inside, Bubble.Shade + Inside + Head, 0, 0);
        text.FontFamily = next.Kind == PreviewKind.Code ? Paint.Mono : Paint.Font;
        text.FontSize = next.Kind == PreviewKind.Code ? 13 : 14.5;
        text.Text = next.Text;
        text.ScrollToHome();
        AutomationProperties.SetName(this, "미리보기 " + next.Name);
        AutomationProperties.SetHelpText(this, string.Join(", ", next.Facts.Prepend(next.Details).Where(s => s.Length > 0)));
        Title = "미리보기 · " + next.Name;
        face.Reset();

        double wide = size.W + 2 * Inside + 2 * Bubble.Shade, tall = size.H + Head + 2 * Inside + 2 * Bubble.Shade;
        var frame = new Box(Math.Round(area.MidX - wide / 2), Math.Round(area.MidY - tall / 2), wide, tall);
        if (IsVisible)
        {
            Place(frame);
            face.InvalidateVisual();
            marks.InvalidateVisual();
            return;
        }
        if (Shot.Take(screen, area) is { } shot)
        {
            var (x, y, w, h) = screen.ToPixels(area);
            behind = shot.Behind(x, y, w, h, Bubble.Blur * screen.Scale);
        }
        Place(frame);
        if (SystemParameters.ClientAreaAnimation) ((Grid)Content).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        SetVisible(true);
        Raise();
    }

    private Rect Page => new(Bubble.Shade + Inside, Bubble.Shade + Inside + Head, size.W, size.H);

    /// <summary>The glass, the name and everything that is not text.</summary>
    private sealed class Face : FrameworkElement
    {
        private const double Gap = 16;
        private readonly PreviewWindow window;
        private readonly Pane left = new(), right = new(), top = new(), bottom = new();
        private readonly Dictionary<int, BitmapSource> pages = [];
        private Rect button;
        private bool drawing, pressed;

        public Face(PreviewWindow window)
        {
            this.window = window;
            Quiet = Task.CompletedTask;
        }

        /// <summary>Ends when no page is being drawn.</summary>
        public Task Quiet { get; private set; }
        /// <summary>How far a PDF file is scrolled, in units.</summary>
        public double Offset { get; private set; }

        private PreviewFile? File => window.file;
        private double PageTall => File is { Pdf: not null, Picture: { } first } ? window.PageWide * first.PixelHeight / first.PixelWidth : 0;
        /// <summary>The height of all pages with what is between them.</summary>
        public double All => File?.Pdf is { } pdf ? pdf.Pages * (PageTall + Gap) + Gap : 0;
        private int Current => File?.Pdf is { } pdf ? Math.Clamp((int)((Offset + window.size.H * 0.4) / (PageTall + Gap)), 0, pdf.Pages - 1) : 0;

        public void Reset()
        {
            pages.Clear();
            Offset = 0;
            if (File is { Pdf: not null, Picture: { } first }) pages[0] = first;
            More();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (File?.Pdf is null) return;
            var next = Math.Clamp(Offset - e.Delta * 0.9, 0, Math.Max(0, All - window.size.H));
            if (next == Offset) return;
            Offset = next;
            InvalidateVisual();
            window.marks.InvalidateVisual();
            More();
        }

        /// <summary>Draws the pages that can be seen and the next one, and forgets those far away.</summary>
        private async void More()
        {
            if (drawing) return;
            drawing = true;
            while (File is { Pdf: { } pdf } file && !window.closing)
            {
                var now = Current;
                foreach (var far in pages.Keys.Where(p => Math.Abs(p - now) > 3).ToList()) pages.Remove(far);
                var next = new[] { now, now + 1, now - 1, now + 2 }.FirstOrDefault(p => p >= 0 && p < pdf.Pages && !pages.ContainsKey(p), -1);
                if (next < 0) break;
                var wide = (int)(window.PageWide * window.screen.Scale);
                var work = Task.Run(() =>
                {
                    try { return pdf.Page(next, wide); }
                    catch (Exception e) when (e is not OutOfMemoryException) { return null; }
                });
                Quiet = work;
                var made = await work;
                if (file != File) continue;
                pages[next] = made ?? Blank;
                InvalidateVisual();
            }
            drawing = false;
        }

        /// <summary>For a page that Windows cannot draw.</summary>
        private static readonly BitmapSource Blank = Empty();
        private static BitmapSource Empty()
        {
            var one = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[] { 255, 255, 255, 255 }, 4);
            one.Freeze();
            return one;
        }

#if DESKKITTY_TESTS
        public Rect Button => button;
#endif

        protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

        protected override void OnMouseMove(MouseEventArgs e) => Cursor = button.Contains(e.GetPosition(this)) ? Cursors.Hand : Cursors.Arrow;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => pressed = button.Contains(e.GetPosition(this));

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!pressed || !button.Contains(e.GetPosition(this))) return;
            pressed = false;
            var (open, path) = (window.open, window.wanted);
            window.Close();
            open(path);
        }

        protected override void OnRender(DrawingContext g)
        {
            if (File is not { } file || PresentationSource.FromVisual(this) is null) return;
            var scale = window.screen.Scale;
            var (x, y, _, _) = window.screen.ToPixels(window.Frame);
            var page = window.Page;
            var body = new Rect(Bubble.Shade, Bubble.Shade, page.Width + 2 * Inside, page.Height + Head + 2 * Inside);
            double wide = body.Right + Bubble.Shade, tall = body.Bottom + Bubble.Shade;
            // Every pixel of glass is computed, so there is none behind a photo or a page. The parts meet between two pixels.
            double from = Math.Ceiling((page.X + Round) * scale) / scale, to = Math.Floor((page.Right - Round) * scale) / scale;
            double upper = Math.Ceiling((page.Y + 1) * scale) / scale, lower = Math.Floor((page.Bottom - 1) * scale) / scale;
            void Part(Pane pane, double x0, double y0, double x1, double y1) => pane.Draw(g, window.behind, new(x, y), scale, body, Round, null, GlassLook.Page, new(x0, y0, x1 - x0, y1 - y0));
            if (file.Kind == PreviewKind.Other) Part(left, 0, 0, wide, tall); // An icon lies on the glass itself.
            else
            {
                Part(left, 0, 0, from, tall);
                Part(right, to, 0, wide, tall);
                Part(top, from, 0, to, upper);
                Part(bottom, from, lower, to, tall);
            }

            var middle = body.Y + Inside + Head / 2 - 2;
            var label = Paint.Text("Enter로 열기", 12.5, FontWeights.SemiBold, Paint.Brush(Blue));
            var pill = new Rect(page.Right - 8 - label.Width - 24, middle - 14, label.Width + 24, 28);
            g.Pill(pill, 14, Paint.Brush(0xdce9fd));
            g.DrawText(label, new(pill.X + 12, middle - label.Height / 2 - 0.5));
            button = new(pill.X - 8, body.Y, page.Right - pill.X + 8, page.Y - body.Y); // Larger than it looks.
            var details = file.Pdf is { } pdf ? $"{Current + 1} / {pdf.Pages}쪽" : file.Details;
            double start = page.X + 8, room = pill.X - 16 - start;
            var beside = details.Length > 0 ? Paint.Text(details, 12.5, FontWeights.Normal, Paint.Brush(Gray)).Width + 10 : 0;
            if (beside > room - 120) beside = 0; // The name is more important.
            var name = DockFiles.Fit(file.Name, room - beside, 15.5);
            var w = g.Label(name, start, middle, 15.5, FontWeights.SemiBold, Bubble.Ink, max: room - beside);
            if (beside > 0) g.Label(details, start + w + 10, middle + 1, 12.5, FontWeights.Normal, Gray);

            g.PushClip(new RectangleGeometry(page, Round - Inside, Round - Inside));
            switch (file.Kind)
            {
                case PreviewKind.Picture:
                    var picture = file.Picture!;
                    var fit = PreviewText.Fit(picture.PixelWidth / scale, picture.PixelHeight / scale, new(page.Width, page.Height));
                    // Up to one pixel more, so that no line is left at the edge.
                    if (fit.W < page.Width - 1 || fit.H < page.Height - 1) g.DrawRectangle(Paint.Brush(0xe6eaf0), null, page);
                    else fit = new(page.Width, page.Height);
                    g.DrawImage(picture, new(page.X + (page.Width - fit.W) / 2, page.Y + (page.Height - fit.H) / 2, fit.W, fit.H));
                    break;
                case PreviewKind.Pdf:
                    g.DrawRectangle(Paint.Brush(0xdfe4ec), null, page);
                    var step = PageTall + Gap;
                    for (var i = Math.Max(0, (int)((Offset - Gap) / step)); i < file.Pdf!.Pages && i * step + Gap - Offset < page.Height; i++)
                    {
                        var sheet = new Rect(page.X + (page.Width - window.PageWide) / 2, page.Y + Gap + i * step - Offset, window.PageWide, PageTall);
                        g.DrawRectangle(Paint.Brush(0, 0.05), null, new(sheet.X - 1, sheet.Y, sheet.Width + 2, sheet.Height + 2));
                        g.DrawRectangle(Brushes.White, null, sheet);
                        if (!pages.TryGetValue(i, out var made)) continue;
                        // A page with another shape is centered on its sheet.
                        var k = Math.Min(sheet.Width / made.PixelWidth, sheet.Height / made.PixelHeight);
                        double pw = made.PixelWidth * k, ph = made.PixelHeight * k;
                        g.DrawImage(made, new(sheet.X + (sheet.Width - pw) / 2, sheet.Y + (sheet.Height - ph) / 2, pw, ph));
                    }
                    break;
                case PreviewKind.Text or PreviewKind.Code: g.DrawRectangle(Brushes.White, null, page); break;
                default: Card(g, file, page); break;
            }
            g.Pop();
        }

        private static void Card(DrawingContext g, PreviewFile file, Rect page)
        {
            const double most = 112;
            var x = page.X + Around;
            if (file.Picture is { } icon)
            {
                var k = most / Math.Max(icon.PixelWidth, icon.PixelHeight);
                double w = icon.PixelWidth * k, h = icon.PixelHeight * k;
                g.DrawImage(icon, new(x + (most - w) / 2, page.Y + (page.Height - h) / 2, w, h));
            }
            x += most + Around;
            const double line = 25;
            var y = page.Y + page.Height / 2 - (file.Facts.Count - 1) * line / 2;
            for (var i = 0; i < file.Facts.Count; i++)
                g.Label(file.Facts[i], x, y + i * line, 14, i == 0 ? FontWeights.SemiBold : FontWeights.Normal, i == 0 ? Bubble.Ink : Gray, max: page.Right - 16 - x);
        }
    }

    /// <summary>Shows how far a long file is scrolled. It lies over the text.</summary>
    private sealed class Marks : FrameworkElement
    {
        private readonly PreviewWindow window;

        public Marks(PreviewWindow window)
        {
            this.window = window;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext g)
        {
            var (all, at) = window.text.Visibility == Visibility.Visible ? (window.text.ExtentHeight, window.text.VerticalOffset) : (window.face.All, window.face.Offset);
            var page = window.Page;
            if (all <= page.Height + 1) return;
            double track = page.Height - 16, tall = Math.Max(32, track * page.Height / all);
            var y = page.Y + 8 + (track - tall) * Math.Clamp(at / (all - page.Height), 0, 1);
            g.Pill(new(page.Right - 9, y, 5, tall), 2.5, Paint.Brush(0, 0.28));
        }
    }

#if DESKKITTY_TESTS
    public static PreviewWindow? Now => shown;
    public PreviewFile? File => file;
    public Native.POINT Button
    {
        get
        {
            var p = face.PointToScreen(new(face.Button.X + face.Button.Width / 2, face.Button.Y + face.Button.Height / 2));
            return new() { X = (int)p.X, Y = (int)p.Y };
        }
    }
    public double Scrolled => file?.Pdf is null ? text.VerticalOffset : face.Offset;
#endif
}
