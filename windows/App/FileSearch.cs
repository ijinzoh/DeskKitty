using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// Files and folders by name, for one search window. It asks the index that Windows keeps anyway.
/// The index learns of new files late, so it also reads the names in the folders people use, once.
/// </summary>
internal sealed class FileSearch(CancellationToken closed)
{
    private const int Most = 200;
    /// <summary>The folders of this user with their names. Many people move them to another drive.</summary>
    public static readonly (string Folder, string Name)[] Known =
    [
        (Shell.Desktop, "바탕 화면"), (Shell.Downloads, "다운로드"),
        (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "문서"),
        (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "사진"),
        (Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "음악"),
        (Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "동영상"),
        (Shell.Home, "홈"),
    ];
    private List<FoundFile>? walked;
    private bool worked, deep;

    /// <summary>The index does not answer.</summary>
    public bool Alone { get; private set; }

    /// <summary>Everything with the words in its name, not in order. Not for the thread of the windows.</summary>
    public List<FoundFile> Find(Query query)
    {
        List<FoundFile> found = [];
        if (!Alone)
        {
            try
            {
                found = Ask(query);
                worked = true;
            }
            catch (Exception e) when (e is OleDbException or InvalidOperationException or COMException)
            {
                Alone = !worked; // The service is off. Otherwise it is only busy, and the next letter asks again.
            }
        }
        // Without the index it looks deeper.
        if (walked is null || (Alone && !deep))
        {
            deep = Alone;
            walked = FoundFile.Walk(Known.Take(3).Select(k => k.Folder).Where(Directory.Exists), deep ? 6 : 1, deep ? 20_000 : 4_000, closed);
        }
        var known = new HashSet<string>(found.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        found.AddRange(query.Pick(walked, f => f.Name, out _).Select(p => p.Item).Where(f => !known.Contains(f.Path)));
        return found;
    }

#if DESKKITTY_TESTS
    /// <summary>What the index alone answers.</summary>
    public static List<FoundFile> Indexed(string text) => Ask(new(text));
#endif

    private static List<FoundFile> Ask(Query query)
    {
        var found = new List<FoundFile>();
        using var index = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows'");
        index.Open();
        using var ask = new OleDbCommand(query.Sql(Places(), Most), index) { CommandTimeout = 5 };
        using var rows = ask.ExecuteReader(CommandBehavior.SingleResult);
        while (rows.Read())
        {
            if (rows[0] is not string path || !Path.IsPathFullyQualified(path)) continue;
            var kind = (FileAttributes)(rows[2] is DBNull ? 0 : Convert.ToInt64(rows[2]));
            var when = rows[1] is DateTime utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime() : default;
            if (FoundFile.Shown(path, kind)) found.Add(new(path, when, (kind & FileAttributes.Directory) != 0));
        }
        return found;
    }

    /// <summary>The folder of the user and the other drives of the PC. Windows itself is not searched.</summary>
    private static IEnumerable<string> Places()
    {
        var home = Shell.Home.TrimEnd('\\') + "\\";
        var system = Path.GetPathRoot(Environment.SystemDirectory);
        return new[] { home }
            .Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && !d.Name.Equals(system, StringComparison.OrdinalIgnoreCase)).Select(d => d.Name))
            .Concat(Known.Select(k => k.Folder).Where(f => f.Length > 0 && !(f + "\\").StartsWith(home, StringComparison.OrdinalIgnoreCase)));
    }
}
