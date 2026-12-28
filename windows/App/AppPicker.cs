using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>A Dock whose applications can be chosen.</summary>
internal sealed record AppShelf(string Name, Func<string, bool> Holds, Action<string> Add, Action<string> Remove);

/// <summary>Every installed application with a search box. A click adds it to a Dock or takes it out.</summary>
internal sealed class AppPicker : WidgetWindow
{
    private const double Wide = 400, Tall = 520;
    private const int Most = 60;
    private static AppPicker? shown;
    private readonly AppShelf dock;
    private readonly List<(string Name, string Item)> apps = Apps.Installed();
    private readonly TextBox input = new() { FontSize = 14, MaxLength = 60 };
    private readonly StackPanel rows = new();

    private AppPicker(AppShelf dock) : base(dock.Name + "에 앱 추가", null, Level.Normal, true)
    {
        this.dock = dock;
        Transient = true;
        var header = new DockPanel { Margin = new(0, 0, 0, 12), Background = Brushes.Transparent };
        var close = new Button { Content = "완료", FontSize = 12, MinHeight = 28, Padding = new(12, 0, 12, 0) };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        header.MouseLeftButtonDown += (_, _) => DragMove();
        AutomationProperties.SetName(input, "앱 이름으로 찾기");
        input.TextChanged += (_, _) => Fill();
        var hint = new TextBlock
        {
            Text = "앱 이름으로 찾기", FontSize = 12, Foreground = Paint.Brush(Paint.White, 0.7), Margin = new(2, 0, 0, 6),
        };
        input.Margin = new(0, 0, 0, 10);
        var panel = new DockPanel { Margin = new(18, 16, 14, 14) };
        foreach (var top in new UIElement[] { header, hint, input })
        {
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
        }
        panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = new Backdrop { Radius = 18, Strength = 0.97, Child = panel };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => { if (shown == this) shown = null; };
        Fill();
    }

    public static AppPicker Open(AppShelf dock, DisplayInfo screen)
    {
        if (shown is not null && shown.dock.Name != dock.Name) shown.Close();
        if (shown is null)
        {
            shown = new(dock);
            var area = screen.Work.Inset(12);
            var h = Math.Min(Tall, area.H);
            shown.Place(new(area.MidX - Wide / 2, Math.Max(area.Y, area.MidY - h / 2), Wide, h));
            shown.SetVisible(true);
        }
        shown.Raise();
        Native.SetForegroundWindow(shown.Handle);
        shown.Activate();
        shown.input.Focus();
        return shown;
    }

    private void Fill()
    {
        rows.Children.Clear();
        var words = input.Text.Trim();
        var found = apps.Where(a => a.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase)).ToList();
        foreach (var (name, item) in found.Take(Most)) rows.Children.Add(Row(name, item));
        var note = found.Count == 0 ? "이 이름의 앱이 없습니다."
            : found.Count > Most ? $"{found.Count - Most}개가 더 있습니다. 이름을 입력해 찾으세요." : null;
        if (note is not null) rows.Children.Add(new TextBlock
        {
            Text = note, FontSize = 13, Foreground = Paint.Brush(Paint.White, 0.75), TextWrapping = TextWrapping.Wrap, Margin = new(4, 8, 8, 8),
        });
    }

    private Button Row(string name, string item)
    {
        var state = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) };
        var button = new Button { Background = Brushes.Transparent, MinHeight = 44, Padding = new(8, 0, 10, 0), Margin = new(0, 0, 4, 2) };
        void Mark()
        {
            var on = dock.Holds(item);
            state.Text = on ? dock.Name + "에 있음" : "추가";
            state.Foreground = on ? Paint.Brush(0xb3edd6) : Paint.Brush(Paint.White, 0.75);
            AutomationProperties.SetName(button, name + ", " + state.Text);
        }
        Mark();
        DockPanel.SetDock(state, Dock.Right);
        var icon = new Image { Source = Shell.Icon(item, 64), Width = 28, Height = 28, Margin = new(0, 0, 10, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        var text = new TextBlock { Text = name, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        // The button centers its content, so the row takes the full width by itself.
        button.Content = new DockPanel { Width = Wide - 18 - 14 - 4 - 18 - 12, Children = { state, icon, text } };
        button.Click += (_, _) =>
        {
            if (dock.Holds(item)) dock.Remove(item); else dock.Add(item);
            Mark();
        };
        return button;
    }

#if DESKKITTY_TESTS
    public static AppPicker? Shown => shown;
    public TextBox Search => input;
    public List<Button> Rows => [.. rows.Children.OfType<Button>()];
    public int Count => apps.Count;
#endif
}
