using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>The widgets that are not on the desktop, each with a picture. It exists only while it is open.</summary>
internal sealed class WidgetGallery : WidgetWindow
{
    private const double Wide = 208, Tall = 154, Gap = 12, Edge = 18, Head = 32;
    private readonly Dictionary<Piece, BitmapSource> pictures = [];
    private readonly Canvas page = new();
    private readonly Action<Piece> add;

    public IReadOnlyList<(Piece Key, Button Card)> Cards { get; private set; } = [];

    public WidgetGallery(Action<Piece> add) : base("위젯 추가", null, Level.Top)
    {
        this.add = add;
        Transient = true;
        Content = new Backdrop { Radius = 20, Strength = 0.95, Child = page };
    }

    /// <summary>Fill the panel and place it over the editing bar, or under it when the bar was dragged up.</summary>
    public void Fill(IReadOnlyList<Piece> keys, bool several, Box bar)
    {
        var area = Displays.For(bar).Work.Inset(8);
        var room = Math.Max(1, (int)((area.W - 2 * Edge + Gap) / (Wide + Gap)));
        var columns = Math.Min(room, Math.Min(keys.Count, keys.Count > 8 ? 5 : 4));
        var rows = (keys.Count + columns - 1) / columns;
        var w = columns * (Wide + Gap) - Gap + 2 * Edge;
        var h = rows * (Tall + Gap) - Gap + 2 * Edge + Head;
        var y = bar.Y - 10 - h;
        if (y < area.Y) y = bar.Bottom + 10;
        page.Children.Clear();
        Add(new TextBlock { Text = Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }, Edge, Edge - 3);
        Cards = [.. keys.Select((key, i) =>
        {
            if (!pictures.TryGetValue(key, out var picture)) pictures[key] = picture = WidgetPreview.Image(key);
            var card = Card(key.IsTerminal() && several ? "새 터미널 창" : key.Label(), picture);
            card.Click += (_, _) => add(key);
            Add(card, Edge + i % columns * (Wide + Gap), Edge + Head + i / columns * (Tall + Gap));
            return (key, card);
        })];
        Place(new(
            Math.Round(Math.Clamp(bar.MidX - w / 2, area.X, Math.Max(area.X, area.Right - w))),
            Math.Round(Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - h))), w, h));
    }

    private void Add(UIElement item, double x, double y)
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        page.Children.Add(item);
    }

    private static Button Card(string name, BitmapSource picture)
    {
        var image = new Image { Source = picture, VerticalAlignment = VerticalAlignment.Center };
        var frame = new Border { Width = 184, Height = 106, Margin = new(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = image };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var plus = new Grid
        {
            Width = 19, Height = 19, Margin = new(0, 0, 9, 9), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Children =
            {
                new Ellipse { Fill = Paint.Brush(0x34c759) },
                new Path
                {
                    Data = Geometry.Parse("M9.5,5 V14 M5,9.5 H14"), Stroke = Brushes.White, StrokeThickness = 1.8,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                },
            },
        };
        var label = new TextBlock
        {
            Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        var card = new Button { Width = Wide, Height = Tall, Focusable = false, Content = new Grid { Children = { frame, label, plus } } };
        card.SetResourceReference(StyleProperty, "Card");
        AutomationProperties.SetName(card, name + " 추가");
        return card;
    }
}

/// <summary>
/// Pictures of the widgets, made with their real views and invented data. They never show the
/// to-dos, folders or terminal output of the user.
/// </summary>
internal static class WidgetPreview
{
    public static BitmapSource Image(Piece key)
    {
        var (view, w, h) = View(key);
        view.Width = w;
        view.Height = h;
        view.Measure(new(w, h));
        view.Arrange(new(0, 0, w, h));
        view.UpdateLayout();
        const double scale = 1.5;
        var image = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(view);
        image.Freeze();
        return image;
    }

    private static (FrameworkElement View, double W, double H) View(Piece key)
    {
        switch (key)
        {
            case Piece.Clock:
                var clock = new ClockView();
                clock.Show(DateTime.Today.AddHours(9).AddMinutes(41), false);
                return (clock, 330, 171);
            case Piece.Weather: return (new WeatherTile { Weather = Samples.Weather }, 212, 106);
            case Piece.Calendar: return (new CalendarTile { Day = DateTime.Today }, 304, 80);
            case Piece.Reminders:
                var todos = new TodoList();
                foreach (var title in Samples.Titles) todos.Add(title);
                return (new TodoTile { List = todos }, 250, 152);
            case Piece.Garden: return (new GardenTile { Garden = Samples.Garden(), Today = DateTime.Today }, 300, 136);
            case Piece.Monitor: return (new MonitorTile { Load = Samples.Load() }, 270, 134);
            case Piece.Shelf:
                return (new ShelfView { Entries = [.. new[] { "여행 사진", "드로잉", "독서 노트" }.Select(n => new ShelfEntry(new(), n))] }, 370, 96);
            case Piece.Focus: return (new FocusView(), 280, 90);
            case Piece.Today:
                var day = new TodoList();
                Samples.Group(day);
                return (new TodayTile { List = day }, 230, 190);
            default: return (Terminal(), 320, 160);
        }
    }

    /// <summary>A new terminal that never runs anything, taken out of its window.</summary>
    private static FrameworkElement Terminal()
    {
        var view = new TerminalView("", () => { });
        view.Append("❯ ", TerminalView.Blue);
        view.Append("echo 'Hello, DeskKitty!'\nHello, DeskKitty!");
        view.Window.Content = null;
        view.Window.Discard();
        TextElement.SetFontFamily(view, Paint.Font);
        return view;
    }
}

internal static class Samples
{
    public static readonly string[] Titles = ["도서관에 책 반납하기", "작은 화분에 물 주기", "자전거 타이어 점검", "전시회 입장권 예매", "새 원두 주문하기", "산책 코스 찾아보기"];
    public static readonly Conditions Weather = new(21.2, 2, true, 24, 14);

    public static Garden Garden(DateTime? today = null)
    {
        var random = new Random(7);
        var g = new Garden();
        for (var i = 0; i < 370; i++)
        {
            var n = Math.Max(0, random.Next(-3, 14));
            g.Days[Core.Garden.Key((today ?? DateTime.Today).AddDays(-i))] = new(i == 0 ? 4 : n == 0 ? 0 : Math.Min(4, 1 + n / 4), i == 0 ? 12 : n);
        }
        return g;
    }

    public static SystemLoad Load()
    {
        var load = new SystemLoad();
        const ulong gb = 1073741824;
        load.Show(24, 40, new(16 * gb, 7 * gb, 12 * gb, 24 * gb, false));
        return load;
    }

    public static TodoGroup Group(TodoList list)
    {
        var study = list.AddGroup("학교 공부")!;
        var moss = list.AddGroup("식물 관찰")!;
        list.AddGroup("수영");
        list.Add("과학사 책 읽기", null, study);
        list.Add("발표 자료 만들기", null, study);
        list.Add("이끼 사진 정리", null, moss)!.Done = DateTime.Now;
        list.Add("관찰 일지 쓰기", null, moss);
        return study;
    }
}
