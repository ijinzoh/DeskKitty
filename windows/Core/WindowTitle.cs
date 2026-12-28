using System;

namespace DeskKitty.Core;

public static class WindowTitle
{
    /// <summary>
    /// A title without the name of its application at the end, because the icon already shows which one it is.
    /// "Mail - Google Chrome" of Chrome becomes "Mail".
    /// </summary>
    public static string Short(string title, string app)
    {
        title = title.Replace("\u200b", "").Trim(); // Edge has an invisible space in its name.
        app = app.Trim();
        if (title.Length == 0) return app;
        if (app.Length == 0) return title;
        var cut = -1;
        foreach (var dash in new[] { " - ", " – ", " — " }) cut = Math.Max(cut, title.LastIndexOf(dash, StringComparison.Ordinal));
        if (cut <= 0) return title;
        var end = title[(cut + 3)..].Trim();
        var named = end.Equals(app, StringComparison.OrdinalIgnoreCase)
            || end.EndsWith(" " + app, StringComparison.OrdinalIgnoreCase) || app.EndsWith(" " + end, StringComparison.OrdinalIgnoreCase);
        return named && title[..cut].Trim() is { Length: > 0 } rest ? rest : title;
    }
}
