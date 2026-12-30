using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>Menu building shared by the tray icon and the widgets.</summary>
internal static class Menus
{
    public static MenuItem Item(string text, Action action, bool check = false, bool enabled = true, Geometry? icon = null)
    {
        var item = new MenuItem { Header = text, IsChecked = check, IsEnabled = enabled, Icon = icon };
        // Let the menu close first so that dialogs receive the keyboard focus.
        item.Click += (_, _) => item.Dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        return item;
    }

    public static MenuItem Title(string text) => new() { Header = text, IsEnabled = false, FontWeight = FontWeights.SemiBold };

    /// <summary>The first line of the menu of DeskKitty: a pill with a light. Only the menus of glass have it.</summary>
    public static MenuItem Status(string text, int light)
    {
        var item = new MenuItem { Header = text, IsEnabled = false, Background = Paint.Brush(light) };
        item.SetResourceReference(FrameworkElement.StyleProperty, "Status");
        return item;
    }

    public static MenuItem Group(string text, params IEnumerable<object?> items) => Group(text, null, items);

    public static MenuItem Group(string text, Geometry? icon, params IEnumerable<object?> items)
    {
        var group = new MenuItem { Header = text, Icon = icon };
        foreach (var i in items) if (i is not null) group.Items.Add(i);
        return group;
    }

    public static Separator Line() => new();

    private static WidgetWindow? anchor;

    /// <summary>An invisible window in the corner of the primary monitor.</summary>
    private static WidgetWindow Anchor
    {
        get
        {
            if (anchor is null)
            {
                anchor = new("DeskKitty 메뉴", null, Level.Normal, true);
                anchor.Deactivated += (_, _) => { if (anchor.Tag is ContextMenu open) open.IsOpen = false; };
            }
            return anchor;
        }
    }

    public static ContextMenu Open(params IEnumerable<object?> items) => Open(new ContextMenu { Placement = PlacementMode.MousePoint }, items);

    private static readonly Lazy<ResourceDictionary> bubble = new(() => new() { Source = new("pack://application:,,,/DeskKitty;component/Bubble.xaml") });

    /// <summary>The menu of DeskKitty at the pointer, of the same glass as the menus of the Dock.</summary>
    public static ContextMenu OpenGlass(IEnumerable<object?> items)
    {
        var at = Displays.Cursor(out var screen);
        return Open(new() { Placement = PlacementMode.MousePoint, HorizontalOffset = -Bubble.Shade, VerticalOffset = -Bubble.Shade },
            "Loose", Shot.Take(screen, new(at.X - 900, at.Y - 700, 1800, 1400)), items);
    }

    /// <summary>The menu of the cat in the taskbar. It rises from the taskbar as it comes down from the menu bar on a Mac.</summary>
    public static ContextMenu OpenTray(IEnumerable<object?> items)
    {
        var at = Displays.Cursor(out var screen);
        // The taskbar can be at another edge, hidden, or on a monitor with its own scale. The hidden icons can be below the top bar.
        if (screen != Displays.Primary || at.Y < screen.Frame.MidY || screen.Work.Bottom > screen.Frame.Bottom - 8) return OpenGlass(items);
        return OpenAbove(Anchor, new(at.X - screen.Frame.X, screen.Work.Bottom - screen.Frame.Y - 2),
            Shot.Take(screen, new(at.X - 900, screen.Work.Bottom - 900, 1800, 900)), items);
    }

    /// <summary>The menu of an item of the top bar. It comes down from the bar, as on a Mac.</summary>
    public static ContextMenu OpenBelow(UIElement target, Rect item, DisplayInfo screen, IEnumerable<object?> items)
    {
        const double gap = 6;
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Custom, PlacementTarget = target, PlacementRectangle = item,
            CustomPopupPlacementCallback = (_, part, _) => [new(new(-Bubble.Shade * screen.Scale, part.Height + (gap - Bubble.Shade) * screen.Scale), PopupPrimaryAxis.Horizontal)],
        };
        return Open(menu, "Loose", Shot.Take(screen, new(screen.Frame.Right - 1600, screen.Frame.Y, 1600, 1000)), items);
    }

    private static ContextMenu Open(ContextMenu menu, string style, Shot? behind, IEnumerable<object?> items)
    {
        menu.Resources = bubble.Value;
        menu.Style = (Style)bubble.Value[style];
        Bubble.Behind = behind;
        menu.Closed += (_, _) => { if (Bubble.Behind == behind) Bubble.Behind = null; };
        return Open(menu, items);
    }

    /// <summary>A menu of the Dock: a bubble right above a point of a window, with its tail at the point.</summary>
    /// <param name="behind">The screen without the menu, for the glass.</param>
    public static ContextMenu OpenAbove(UIElement target, Point at, Shot? behind, IEnumerable<object?> items)
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Custom, PlacementTarget = target, PlacementRectangle = new(at.X, at.Y, 1, 1),
            CustomPopupPlacementCallback = (own, part, _) => [new(new((part.Width - own.Width) / 2, -own.Height), PopupPrimaryAxis.Horizontal)],
        };
        // At the edge of the screen the menu is moved, but its tail stays at the point.
        menu.Opened += (_, _) =>
        {
            if (menu.Template.FindName("Shape", menu) is Bubble shape) shape.Tip = shape.PointFromScreen(target.PointToScreen(at)).X;
        };
        return Open(menu, "Menu", behind, items);
    }

    /// <summary>The names in a menu with icons or a tick start at the same place.</summary>
    private static void Room(ItemsControl menu)
    {
        var items = menu.Items.OfType<MenuItem>().ToList();
        var room = items.Exists(i => i.IsChecked || i.Icon is not null);
        foreach (var i in items)
        {
            i.Tag = room ? "room" : null;
            Room(i);
        }
    }

    private static ContextMenu Open(ContextMenu menu, IEnumerable<object?> items)
    {
        foreach (var i in items) if (i is not null) menu.Items.Add(i);
        Room(menu);
#if DESKKITTY_TESTS
        Checks.Suite.Menu = menu;
#endif
        // A menu needs an active window of its own application, or a click elsewhere does not close it.
        // Activating the menu's popup itself makes WPF drop the keyboard focus and close the menu.
        var anchor = Anchor;
        anchor.Place(new(Displays.Primary.Frame.X, Displays.Primary.Frame.Y, 1, 1));
        anchor.Tag = null;
        anchor.Show();
        Native.SetForegroundWindow(anchor.Handle);
        menu.Closed += (_, _) => { if (anchor.Tag == menu) { anchor.Tag = null; anchor.Hide(); } };
        menu.IsOpen = true;
        anchor.Tag = menu;
        return menu;
    }
}

/// <summary>
/// Shows the file and folder dialogs of Windows. Without an owner they open in the top left corner
/// or behind another application, because widgets are never active windows.
/// </summary>
internal static class Picker
{
    private static WidgetWindow? owner;

    /// <summary>The open dialog, or 0.</summary>
    public static nint Dialog => owner is null ? 0
        : Native.GetWindow(owner.Handle, 6) is var h && h != owner.Handle && Native.IsWindowVisible(h) ? h : 0; // GW_ENABLEDPOPUP

    /// <summary>Returns true when something was chosen. Only one dialog is open at a time.</summary>
    public static bool Show(CommonDialog dialog)
    {
        if (owner is not null)
        {
            if (Dialog is not 0 and var open) Native.SetForegroundWindow(open);
            return false;
        }
        Displays.Cursor(out var screen);
        var area = screen.Work;
        // A dialog stays above its owner, so a topmost owner keeps it above every application.
        owner = new("DeskKitty 선택 창", null, Level.Top, true) { Transient = true };
        owner.Place(new(area.MidX, area.MidY, 1, 1));
        // Windows remembers the last position of the dialog, so it is centered after it opens.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        watch.Tick += (_, _) =>
        {
            if (Dialog is not (not 0 and var open)) return;
            watch.Stop();
            Center(open, screen);
        };
        try
        {
            owner.Show();
            Native.SetForegroundWindow(owner.Handle);
            watch.Start();
            return dialog.ShowDialog(owner) == true;
        }
        finally
        {
            watch.Stop();
            var used = owner;
            owner = null;
            used.Close();
        }
    }

    private static void Center(nint dialog, DisplayInfo screen)
    {
        if (!Native.GetWindowRect(dialog, out var r)) return;
        var (x, y, w, h) = screen.ToPixels(screen.Work);
        int wide = Math.Min(r.Right - r.Left, w), tall = Math.Min(r.Bottom - r.Top, h);
        Native.SetWindowPos(dialog, Native.HWND_TOPMOST, x + (w - wide) / 2, y + (h - tall) / 2, wide, tall, Native.SWP_NOOWNERZORDER);
        Native.SetForegroundWindow(dialog);
    }
}

/// <summary>Dark rounded background for windows with real controls.</summary>
internal sealed class Backdrop : Decorator
{
    private readonly Ground ground;
    public Backdrop() => ground = new(this);
    public double Radius { get; init; } = Ground.Round;
    public double Strength { get; set; } = 0.62;
    protected override void OnRender(DrawingContext g) => ground.Draw(g, new(0, 0, ActualWidth, ActualHeight), Radius, Strength);
#if DESKKITTY_TESTS
    public Ground Glass => ground;
#endif
}

internal sealed class IconButton : Button
{
    private readonly System.Windows.Shapes.Path shape = new()
    {
        Stroke = Paint.Brush(Paint.White, 0.86), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    };

    public IconButton(Geometry icon, string name, Action action, double size = 17)
    {
        SetResourceReference(StyleProperty, typeof(Button)); // Implicit styles skip derived types.
        Content = new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { shape } } };
        Background = Brushes.Transparent;
        Padding = new(0);
        Width = Height = 28;
        MinHeight = 28;
        Focusable = false;
        Set(icon, name);
        Click += (_, _) => action();
    }

    public void Set(Geometry icon, string name, bool filled = false)
    {
        shape.Data = icon;
        shape.Fill = filled ? shape.Stroke : null;
        shape.StrokeThickness = filled ? 0 : 1.8;
        ToolTip = name;
        AutomationProperties.SetName(this, name);
    }
}

/// <summary>A small modal dialog. Dangerous actions never have the initial focus.</summary>
internal sealed class Sheet : WidgetWindow
{
    private readonly StackPanel body = new() { Margin = new(20, 18, 20, 18) };
    private readonly TextBox? input;
    private readonly TextBlock text;
    private bool accepted, optional;
    public Button Accept { get; }
    public Button? Cancel { get; }

    private Sheet(string title, string message, string accept, string? cancel, string? value, bool danger)
        : base(title, null, Level.Top, true)
    {
        Transient = true;
        Width = 340;
        body.Children.Add(new TextBlock
        {
            Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text = new() { Text = message, FontSize = 13, Foreground = Paint.Brush(Paint.White, 0.85), TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0), LineHeight = 19 };
        body.Children.Add(text);
        if (value is not null)
        {
            input = new() { Text = value, Margin = new(0, 12, 0, 0), FontSize = 14, MaxLength = 100 };
            body.Children.Add(input);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 18, 0, 0) };
        if (cancel is not null)
        {
            Cancel = new() { Content = cancel, MinWidth = 76, Margin = new(0, 0, 8, 0) };
            Cancel.Click += (_, _) => Close();
            row.Children.Add(Cancel);
        }
        Accept = new() { Content = accept, MinWidth = 76, Background = danger ? Paint.Brush(0xffada3) : Paint.Brush(0x78d5ff, 0.32) };
        if (danger) Accept.Foreground = Paint.Brush(0x531c19);
        Accept.Click += (_, _) => Confirm();
        row.Children.Add(Accept);
        body.Children.Add(row);
        Content = new Backdrop { Radius = 16, Strength = 0.97, Child = body };
        MouseLeftButtonDown += (_, _) => DragMove();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter && input is not null) Confirm();
            else return;
            e.Handled = true;
        };
        Loaded += (_, _) =>
        {
            Native.SetForegroundWindow(Handle);
            Activate();
            if (input is not null) { input.Focus(); input.SelectAll(); }
            else ((danger || optional) && Cancel is not null ? Cancel : Accept).Focus();
        };
    }

    /// <summary>Return an error message to keep the dialog open.</summary>
    private Func<string, string?>? validate;

    private void Confirm()
    {
        if (validate?.Invoke(input?.Text.Trim() ?? "") is { } error)
        {
            text.Text = error;
            text.Foreground = Paint.Brush(0xffb6a2);
            Fit();
            return;
        }
        accepted = true;
        Close();
    }

    private Box? anchor;

    private void Fit()
    {
        var content = (UIElement)Content;
        content.Measure(new(340, 900));
        var h = Math.Ceiling(content.DesiredSize.Height);
        DisplayInfo screen;
        if (anchor is null) Displays.Cursor(out screen); else screen = Displays.For(anchor.Value);
        var area = screen.Work.Inset(12);
        var x = anchor is { } a ? a.MidX - 170 : area.MidX - 170;
        var y = anchor is { } b ? (b.Y - 12 - h >= area.Y ? b.Y - 12 - h : b.Bottom + 12) : area.MidY - h / 2;
        Place(new(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - 340)), Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - h)), 340, h));
    }

    private bool Run()
    {
        ClearValue(WidthProperty);
        Fit();
        Loaded += (_, _) => Place(Frame);
#if DESKKITTY_TESTS
        Checks.Suite.OnSheet?.Invoke(this);
#endif
        ShowDialog();
        return accepted;
    }

    public static void Notice(string title, string message) => new Sheet(title, message, "확인", null, null, false).Run();

    public static bool Confirm(string title, string message, string accept, Box? anchor = null, bool danger = true) =>
        new Sheet(title, message, accept, "취소", null, danger) { anchor = anchor }.Run();

    /// <summary>Tells something and offers to undo it. Only the button does that, not closing the dialog in any other way.</summary>
    public static bool Offer(string title, string message, string undo, string keep) =>
        new Sheet(title, message, undo, keep, null, false) { optional = true }.Run();

    public static string? Ask(string title, string message, string value, Func<string, string?> validate)
    {
        var sheet = new Sheet(title, message, "저장", "취소", value, false) { validate = validate };
        return sheet.Run() ? sheet.input!.Text.Trim() : null;
    }
}
