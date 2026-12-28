using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace DeskKitty.Core;

/// <summary>Where a name has the words that were typed.</summary>
/// <param name="Rank">0 at the start of the name, 1 at the start of a word in it, 2 elsewhere.</param>
public sealed record Hit(int Rank, List<(int From, int Length)> Parts);

/// <summary>What was typed into the search window.</summary>
public sealed class Query
{
    private readonly List<(string Word, List<char> Letters)> words;
    public string Text { get; }
    /// <summary>The same keys after the 한/영 key. It counts only when the text itself finds nothing.</summary>
    public Query? Other { get; }

    public Query(string text) : this(text, true) { }

    private Query(string text, bool switches)
    {
        Text = text.Trim().Normalize();
        words = [.. Text.Split([' '], StringSplitOptions.RemoveEmptyEntries).Select(w => (w, Hangul.Letters(w).Select(l => l.Letter).ToList()))];
        if (switches && Hangul.Switched(Text) is { } other) Other = new(other, false);
    }

    public bool Empty => words.Count == 0;

    /// <summary>
    /// Finds every word in a name. Hangul is compared by its letters, because 카캉 is on the way to 카카오.
    /// </summary>
    public Hit? In(string name)
    {
        if (Empty) return null;
        var letters = Hangul.Letters(name);
        var rank = 0;
        var parts = new List<(int, int)>();
        foreach (var (_, word) in words)
        {
            var (best, at) = (3, 0);
            for (var i = 0; i + word.Count <= letters.Count && best > 0; i++)
            {
                if (i > 0 && letters[i - 1].From == letters[i].From) continue; // Not in the middle of a syllable.
                var same = 0;
                while (same < word.Count && letters[i + same].Letter == word[same]) same++;
                if (same < word.Count) continue;
                var here = Start(name, letters[i].From);
                if (here < best) (best, at) = (here, i);
            }
            if (best == 3) return null;
            rank = Math.Max(rank, best);
            var from = letters[at].From;
            parts.Add((from, letters[at + word.Count - 1].From - from + 1));
        }
        return new(rank, parts);
    }

    private static int Start(string name, int i)
    {
        if (i == 0) return 0;
        char before = name[i - 1], here = name[i];
        return !char.IsLetterOrDigit(before) || (char.IsLower(before) && char.IsUpper(here)) || Hangul.Is(before) != Hangul.Is(here)
            || char.IsDigit(before) != char.IsDigit(here) ? 1 : 2;
    }

    /// <summary>What has this text in its name. When nothing has it, what has the text of the other keyboard.</summary>
    public List<(T Item, Hit Hit)> Pick<T>(IReadOnlyCollection<T> all, Func<T, string> name, out bool switched)
    {
        List<(T, Hit)> With(Query q) => [.. all.Select(a => (a, q.In(name(a)))).Where(p => p.Item2 is not null).Select(p => (p.a, p.Item2!))];
        var found = With(this);
        switched = false;
        if (found.Count > 0 || Other is null) return found;
        found = With(Other);
        switched = found.Count > 0;
        return found;
    }

    /// <summary>A question to the index of Windows that finds a little more than this. <see cref="Pick"/> does the rest.</summary>
    public string Sql(IEnumerable<string> folders, int most)
    {
        static string Quoted(string text) => "'" + text.Replace("'", "''") + "'";
        var names = new[] { this, Other }.OfType<Query>().Select(q => "(" + string.Join(" AND ", q.words.Select(w =>
            "(" + string.Join(" OR ", Forms(w.Word).Select(f => "System.FileName LIKE " + Quoted("%" + f.Replace('%', '_').Replace('[', '_') + "%"))) + ")")) + ")");
        return $"SELECT TOP {most} System.ItemPathDisplay, System.DateModified, System.FileAttributes FROM SystemIndex WHERE ("
            + string.Join(" OR ", folders.Select(f => "SCOPE=" + Quoted("file:" + f.Replace('\\', '/')))) + ") AND (" + string.Join(" OR ", names) + ") ORDER BY System.DateModified DESC";
    }

    /// <summary>The word, the word before the syllable that is still being typed, and both as a Mac writes them in the names of files.</summary>
    private static IEnumerable<string> Forms(string word)
    {
        List<string> forms = [word];
        var end = word[^1];
        if (end is >= '가' and <= '힣' && (end - '가') % 28 > 0) forms.Add(word[..^1] + (char)(end - (end - '가') % 28));
        else if (word.Length > 1 && end is >= 'ㄱ' and <= 'ㅣ') forms.Add(word[..^1]);
        return forms.Concat(forms.Select(f => f.Normalize(NormalizationForm.FormD))).Distinct(StringComparer.Ordinal);
    }
}

/// <summary>A file or folder that the search window can show.</summary>
public sealed record FoundFile(string Path, DateTime When, bool Folder)
{
    /// <summary>A Mac writes 가 as two characters in the names of files.</summary>
    public string Name { get; } = System.IO.Path.GetFileName(Path).Normalize();

    /// <summary>Whether somebody would look for it. Shortcuts are found as applications.</summary>
    public static bool Shown(string path, FileAttributes kind)
    {
        if ((kind & FileAttributes.System) != 0) return false;
        // A folder can be hidden because it is in the storage widget.
        if ((kind & FileAttributes.Hidden) != 0 && (kind & FileAttributes.Directory) == 0) return false;
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return false;
        return !path.Split('\\', '/').Any(p => p.StartsWith(".", StringComparison.Ordinal) || p.StartsWith("~$", StringComparison.Ordinal)
            || p.Equals("AppData", StringComparison.OrdinalIgnoreCase) || p.Equals("node_modules", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Where it is, in the words of a person.</summary>
    /// <param name="known">Folders with their names. The deepest one counts.</param>
    public static string Place(string path, IEnumerable<(string Folder, string Name)> known)
    {
        static string Trim(string p) => p.TrimEnd('\\', '/');
        var folder = Trim(path[..Math.Max(0, path.LastIndexOfAny(['\\', '/']))]);
        var (root, name) = known.Where(k => k.Folder.Length > 0 && (folder + "\\").StartsWith(Trim(k.Folder) + "\\", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(k => k.Folder.Length).FirstOrDefault();
        var inside = (root is null ? folder : folder[Trim(root).Length..]).Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        List<string> parts = [.. name is null ? [] : new[] { name }, .. inside];
        if (parts.Count > 3) parts = [parts[0], "…", parts[^1]];
        return string.Join(" › ", parts).Normalize();
    }

    /// <summary>Reads folders one by one, for a PC without the index. The nearest files come first.</summary>
    public static List<FoundFile> Walk(IEnumerable<string> folders, int depth, int most, CancellationToken stop)
    {
        var found = new List<FoundFile>();
        var next = new Queue<(string Folder, int Depth)>(folders.Distinct(StringComparer.OrdinalIgnoreCase).Select(f => (f, 0)));
        while (next.Count > 0 && found.Count < most && !stop.IsCancellationRequested)
        {
            var (folder, level) = next.Dequeue();
            try
            {
                foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if (!Shown("\\" + item.Name, item.Attributes)) continue;
                    var inside = (item.Attributes & FileAttributes.Directory) != 0;
                    found.Add(new(item.FullName, item.LastWriteTime, inside));
                    // A link can lead back to where it is.
                    if (inside && level < depth && (item.Attributes & FileAttributes.ReparsePoint) == 0) next.Enqueue((item.FullName, level + 1));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }
}
