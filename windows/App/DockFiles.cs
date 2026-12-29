using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>The newest downloads above their folder in the Dock. A click opens one, and it can be dragged into any application.</summary>
internal sealed class DockFiles() : DockList("최근에 받은 파일", "Dock 다운로드")
{
    private const double Row = 44, Last = 32, Rule = 11, Wide = 300, Picture = 32;
    private const int Most = 5, Quiet = 0x5b5f6b;
    public static double Tallest => Tall(Most * Row + Rule + Last);

    private List<RecentFile> files = [];
    private ImageSource?[] pictures = [];
    private DateTime now;
    private Point start;
    private int pressed = -1;

    /// <summary>It is closed, for any reason.</summary>
    public required Action Closed { get; init; }
    public IReadOnlyList<RecentFile> Files => files;
    /// <summary>A file is being dragged out of the list.</summary>
    public bool Dragging { get; private set; }

    /// <summary>Reads the folder without holding up the Dock, because it can have thousands of files.</summary>
    public static async Task<(List<RecentFile> Files, ImageSource?[] Icons, Task Drawn)> Read(string folder)
    {
        var files = await Task.Run(() => RecentFiles.In(folder, Most));
        var icons = new ImageSource?[files.Count];
        var drawn = Task.Run(() => { for (var i = 0; i < icons.Length; i++) icons[i] = Shell.Picture(files[i].Path, 96, false); });
        // Windows can need seconds for the first icons. The names do not wait for them.
        await Task.WhenAny(drawn, Task.Delay(150));
        return (files, icons, drawn);
    }

    /// <param name="drawn">Ends when all icons are there.</param>
    public void Show(DisplayInfo on, List<RecentFile> found, ImageSource?[] icons, Task drawn, double x, double edge, Func<Shot?> shot)
    {
        (files, pictures, now, pressed) = (found, icons, DateTime.Now, -1);
        AutomationProperties.SetHelpText(this, string.Join(", ", files.Select(f => f.Name)));
        InvalidateVisual();
        Show(on, x, x, edge, shot);
        Preview(found, icons, drawn);
    }

    /// <summary>Photos and videos show what is in them as soon as Windows has made a small picture.</summary>
    private async void Preview(List<RecentFile> of, ImageSource?[] icons, Task drawn)
    {
        await drawn;
        if (files != of) return;
        InvalidateVisual();
        for (var i = 0; i < of.Count; i++)
        {
            var file = of[i];
            if (file.Folder || await Task.Run(() => Shell.Picture(file.Path, 96, true)) is not { } picture) continue;
            if (files != of) return;
            icons[i] = picture;
            InvalidateVisual();
        }
    }

    public override void Close()
    {
        if (!Open) return;
        base.Close();
        pressed = -1;
        Closed();
        Pointed?.Invoke();
    }

    // The preview

    /// <summary>The pointer is on another row, or the list is closed.</summary>
    public Action? Pointed { get; set; }
    /// <summary>The file under the pointer.</summary>
    public string? Aimed => Open && !Dragging && Hover >= 0 && Hover < files.Count ? files[Hover].Path : null;
    protected override void Lit() => Pointed?.Invoke();

    /// <summary>To the next or the previous file.</summary>
    public void Go(int by)
    {
        if (files.Count == 0) return;
        var now = files.FindIndex(f => f.Path == PreviewWindow.Shown);
        Light(Math.Clamp(now + by, 0, files.Count - 1));
    }

    // The files, and the folder itself behind a line.
    protected override int Rows => files.Count + 1;
    protected override Size Room => new(Wide, Math.Max(1, files.Count) * Row + Rule + Last);
    protected override (double, double) Line(int i) => i < files.Count ? (i * Row, Row) : (Math.Max(1, files.Count) * Row + Rule, Last);

    protected override void Pick(int i)
    {
        var path = i < files.Count ? files[i].Path : Shell.Downloads;
        Close();
        Shell.Open(path);
    }

    protected override void Paint(DrawingContext g, int i, Rect r, bool chosen)
    {
        var ink = chosen ? DeskKitty.Paint.White : Bubble.Ink;
        if (i == files.Count)
        {
            g.Label("다운로드 폴더 열기", r.X + 12, r.Y + r.Height / 2 - 0.5, 13.5, FontWeights.Normal, ink);
            return;
        }
        var gone = Dragging && i == pressed;
        if (gone) g.PushOpacity(0.35);
        Entry(g, files[i], pictures[i], now, r, ink, chosen ? DeskKitty.Paint.White : Quiet, chosen);
        if (gone) g.Pop();
    }

    protected override void Paint(DrawingContext g, Rect inside)
    {
        var y = inside.Y + Math.Max(1, files.Count) * Row;
        if (files.Count == 0) g.Label("받은 파일이 없습니다", inside.X + inside.Width / 2, y - Row / 2, 13.5, FontWeights.Normal, Quiet, align: TextAlignment.Center);
        g.DrawRectangle(DeskKitty.Paint.Brush(0, 0.15), null, new(inside.X + 11, y + 5, inside.Width - 22, 1));
    }

    private static void Entry(DrawingContext g, RecentFile file, ImageSource? picture, DateTime now, Rect r, int ink, int quiet, bool chosen = false)
    {
        if (picture is not null)
        {
            var k = Picture / Math.Max(picture.Width, picture.Height);
            double w = picture.Width * k, h = picture.Height * k;
            g.DrawImage(picture, new(r.X + 9 + (Picture - w) / 2, r.Y + (r.Height - h) / 2, w, h));
        }
        var (left, most) = (r.X + 9 + Picture + 11, Math.Max(20, r.Width - Picture - 32));
        g.Label(Fit(file.Name, most), left, r.Y + 14, 13.5, FontWeights.SemiBold, ink, max: most);
        g.Label(file.Details(now) + (chosen && Settings.Now.Preview ? " · 스페이스로 미리보기" : ""), left, r.Y + 31, 11.5, FontWeights.Normal, quiet, max: most);
    }

    /// <summary>A long name loses its middle, so that the kind of file can still be seen.</summary>
    public static string Fit(string name, double most, double size = 13.5)
    {
        bool Fits(string s) => DeskKitty.Paint.Text(s, size, FontWeights.SemiBold, Brushes.Black).Width <= most;
        if (Fits(name)) return name;
        var end = Math.Min(name.Length / 2, Path.GetExtension(name).Length + 4);
        for (var keep = name.Length - end - 1; keep > 0; keep--)
            if (name[..keep].TrimEnd() + "…" + name[^end..] is var shorter && Fits(shorter)) return shorter;
        return name;
    }

    // Dragging

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        start = e.GetPosition(this);
        pressed = Hit(start) is >= 0 and var i && i < files.Count ? i : -1;
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.LeftButton != MouseButtonState.Pressed || pressed < 0 || Dragging) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - start.X) >= 6 || Math.Abs(p.Y - start.Y) >= 6) Drag(files[pressed], pictures[pressed]);
    }

    protected override void OnClick(Point p)
    {
        // Letting go on another row is not a click.
        if (Hit(p) is >= 0 and var i && (i == files.Count ? pressed < 0 : i == pressed)) Pick(i);
    }

    private void Drag(RecentFile file, ImageSource? picture)
    {
        ReleaseMouseCapture();
        if (!File.Exists(file.Path) && !Directory.Exists(file.Path))
        {
            System.Media.SystemSounds.Beep.Play();
            Close();
            return;
        }
        Dragging = true;
        InvalidateVisual();
        var ghost = new WidgetWindow("Dock 파일", new Ghost(file, picture, now), Level.Top) { Transient = true };
        ghost.PassThrough(true); // The application below has to notice the file.
        void Follow()
        {
            Native.GetCursorPos(out var p);
            if (Displays.At(p.X, p.Y) is not { } d) return;
            var at = d.ToLayout(p.X, p.Y);
            ghost.Place(new(at.X + 14, at.Y + 12, Ghost.W, Ghost.H));
            ghost.SetVisible(true);
        }
        void Moved(object sender, GiveFeedbackEventArgs e)
        {
            Follow();
            (e.UseDefaultCursors, e.Handled) = (true, true);
        }
        GiveFeedback += Moved;
        var taken = false;
        try
        {
            Follow();
            // Never a move: the file stays in the folder.
            taken = DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, new[] { file.Path }), DragDropEffects.Copy | DragDropEffects.Link) != DragDropEffects.None;
        }
        catch (System.Runtime.InteropServices.COMException) { } // The other application failed.
        finally
        {
            GiveFeedback -= Moved;
            ghost.Close();
            (Dragging, pressed) = (false, -1);
            InvalidateVisual();
        }
        if (taken) Close();
    }

    /// <summary>The file beside the pointer while it is dragged.</summary>
    private sealed class Ghost(RecentFile file, ImageSource? picture, DateTime now) : FrameworkElement
    {
        public const double W = 236, H = 48;
        protected override void OnRender(DrawingContext g)
        {
            g.Pill(new(1, 1, W - 2, H - 2), 11, DeskKitty.Paint.Brush(DeskKitty.Paint.White, 0.93), DeskKitty.Paint.Line(0, 0.14, 1));
            Entry(g, file, picture, now, new(2, 2, W - 4, H - 4), Bubble.Ink, Quiet);
        }
    }
}
