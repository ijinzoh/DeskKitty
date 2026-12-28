using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The open windows of an application above its icon, for one with several of them. It takes the place of
/// the name while the pointer is on the icon, and a click goes to a window.
/// </summary>
internal sealed class DockWindows() : DockList("열린 창", "Dock 창 목록")
{
    private const double Row = 30, Indent = 12, Narrow = 158, Broad = 308, Letters = 13.5;
    /// <summary>More of them are in the menu of the icon.</summary>
    private const int Most = 16;
    public static double Tallest => Tall(Most * Row);
    private List<(nint Window, string Title)> list = [];

    /// <summary>A window was chosen.</summary>
    public required Action<nint> Choose { get; init; }
    /// <summary>A right click on the list.</summary>
    public required Action Ask { get; init; }
    public IReadOnlyList<(nint Window, string Title)> Titles => list;

    public void Show(DisplayInfo on, string app, IEnumerable<nint> windows, double x, double rest, double edge, Func<Shot?> shot)
    {
        var next = windows.Take(Most).Select(h => (h, WindowTitle.Short(Apps.Title(h), app))).ToList();
        if (!next.SequenceEqual(list))
        {
            list = next;
            AutomationProperties.SetHelpText(this, string.Join(", ", list.Select(r => r.Title)));
            InvalidateVisual();
        }
        Show(on, x, rest, edge, shot);
    }

    protected override int Rows => list.Count;
    protected override Size Room => new(Math.Clamp(list.Max(r => DeskKitty.Paint.Text(r.Title, Letters, FontWeights.Normal, Brushes.Black).Width) + 2 * Indent + 2, Narrow, Broad), list.Count * Row);
    protected override (double, double) Line(int i) => (i * Row, Row);
    protected override void Pick(int i) => Choose(list[i].Window);

    protected override void Paint(DrawingContext g, int i, Rect r, bool chosen) =>
        g.Label(list[i].Title, r.X + Indent, r.Y + Row / 2 - 0.5, Letters, FontWeights.Normal, chosen ? DeskKitty.Paint.White : Bubble.Ink, max: Math.Max(20, r.Width - 2 * Indent));

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Ask();
    }
}
