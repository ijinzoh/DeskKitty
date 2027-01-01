using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeskKitty.Core;

namespace DeskKitty.Tests;

internal static class Program
{
    private static void Require(
        bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string text = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (ok) return;
        Console.Error.WriteLine($"FAIL line {line}: {text}");
        Environment.Exit(1);
    }

    private static T Copy<T>(T value) => Json.Read<T>(Json.Write(value, true))!;

    private static int Main(string[] args)
    {
        if (args.Length == 1)
        {
            var live = Garden.Parse(File.ReadAllText(args[0]));
            Require(live is not null && live.Days.Values.All(d => d.Count is not null));
            Console.WriteLine($"Live graph: {live!.Days.Count} dates");
            return 0;
        }
        Saving();
        Bounds();
        Smart();
        Profiles();
        Defaults();
        Recovery();
        Focus();
        Graph();
        Forecast();
        Todos();
        TodoGroups();
        Journal();
        Output();
        Memory();
        Glass();
        Icons();
        Pins();
        Titles();
        Downloads();
        Logos();
        Dock();
        Keyboard();
        Finding();
        Previews();
        return 0;
    }

    private static void Previews()
    {
        Require(PreviewText.KindOf(@"C:\a\사진.JPG") == PreviewKind.Picture && PreviewText.KindOf("a.pdf") == PreviewKind.Pdf && PreviewText.KindOf("메모.txt") == PreviewKind.Text);
        Require(PreviewText.KindOf("a.cs") == PreviewKind.Code && PreviewText.KindOf(".gitignore") == PreviewKind.Code && PreviewText.KindOf("a.hwp") == PreviewKind.Other && PreviewText.KindOf("README") == PreviewKind.Other);
        var utf = new System.Text.UTF8Encoding(false);
        const string word = "회의 메모\r\n둘째 줄";
        Require(PreviewText.Read(utf.GetBytes(word), true) == "회의 메모\n둘째 줄");
        Require(PreviewText.Read([0xEF, 0xBB, 0xBF, .. utf.GetBytes("가")], true) == "가" && PreviewText.Read([], true) == "");
        Require(PreviewText.Read([0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes("가a")], true) == "가a");
        Require(PreviewText.Read([0xFE, 0xFF, .. System.Text.Encoding.BigEndianUnicode.GetBytes("가a")], true) == "가a");
        // Only the start was read, in the middle of a letter.
        var cut = utf.GetBytes("가나다");
        Require(PreviewText.Read([.. cut.Take(8)], false) == "가나" && PreviewText.Read([.. cut.Take(7)], false) == "가나");
        Require(PreviewText.Read([0x50, 0x4B, 3, 4, 0, 0], true) is null);
#if NETFRAMEWORK
        // Files from older Korean programs.
        var old = System.Text.Encoding.GetEncoding(949).GetBytes("한글 파일");
        Require(PreviewText.Read(old, true) == "한글 파일" && PreviewText.Read([.. old.Take(old.Length - 1)], false) == "한글 파");
#endif
        Require(PreviewText.Fit(4000, 3000, new(1000, 600)) == new Extent(800, 600) && PreviewText.Fit(40, 30, new(1000, 600)) == new Extent(40, 30));
        Console.WriteLine("PASS preview of files");
    }

    private sealed class Everything
    {
        public bool On { get; set; } = true;
        public int? Nothing { get; set; }
        [Unsaved(OnlyNull = true)] public bool? Rare { get; set; }
        [Unsaved] public string Never { get; set; } = "x";
        public string Computed => "x";
        public int[] Sizes { get; set; } = [];
        public List<Piece> Open { get; set; } = [];
        public List<string>? Items { get; set; }
        public double[] Numbers { get; set; } = [];
        public Garden Garden { get; set; } = new();
        public TodoList Todo { get; set; } = new();
        public ScreenProfiles Profiles { get; set; } = new();
    }

    private static void Saving()
    {
        DisplayInfo screen = new("화면 \"1\" \\", new(0, 0, 1280, 720), new(0, 0, 1280, 672), 1.5, true);
        var history = new PushHistory();
        history.Record(Piece.Clock, new() { [Piece.Weather] = new(0, 0, 10, 10) }, new() { [Piece.Weather] = new(0.1, 1 / 3.0, 10, 10) });
        var all = new Everything
        {
            On = false, Sizes = [1, -2], Open = [Piece.Focus, Piece.Clock], Items = ["", "줄\n바꿈\t\u0001", "<한글> & 'a' 🐈 C:\\폴더"],
            Numbers = [0, -0.5, 1 / 3.0, 0.1 + 0.2, 1e-7, 123456789.125, 1e21, double.MaxValue, double.Epsilon],
        };
        all.Garden.Days["2026-12-24"] = new(3, null);
        all.Garden.Days["2026-12-25"] = new(4, 12);
        all.Todo.Items.Add(new() { Title = "할 일", Due = new(2026, 12, 24), Done = DateTime.UtcNow, Group = all.Todo.AddGroup("학교")!.Id });
        all.Profiles.Save(new() { [Piece.Clock] = new(10.25, 20, 300, 200), [Piece.Weather] = new(400, 20, 100, 100) }, [screen], history);
        var text = Json.Write(all, true);
        Require(Json.Write(Json.Read<Everything>(text)) == Json.Write(all) && Json.Write(Json.Read<Everything>(Json.Write(all)), true) == text);
        Require(!text.Contains("Rare") && !text.Contains("Never") && !text.Contains("Computed") && text.Contains("\"Nothing\": null"));
        var back = Json.Read<Everything>(text)!;
        Require(back.Numbers.SequenceEqual(all.Numbers) && back.Items!.SequenceEqual(all.Items!) && back.Todo.Items[0].Created == all.Todo.Items[0].Created);
        Require(back.Todo.Items[0].Done!.Value.Kind == DateTimeKind.Utc && back.Garden.Days["2026-12-24"] == new GardenCell(3, null));
        Require(back.Profiles.Resolve([screen]).Same(all.Profiles.Resolve([screen])));
#if !NETFRAMEWORK
        // Earlier versions saved with the library of .NET. Both have to understand each other.
        var library = new System.Text.Json.JsonSerializerOptions
        {
            IgnoreReadOnlyProperties = true, WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
            {
                Modifiers =
                {
                    type =>
                    {
                        foreach (var p in type.Properties)
                            if (p.AttributeProvider?.GetCustomAttributes(typeof(UnsavedAttribute), true) is [UnsavedAttribute mark])
                                p.ShouldSerialize = (_, value) => mark.OnlyNull && value is not null;
                    },
                },
            },
        };
        var old = System.Text.Json.JsonSerializer.Serialize(all, library);
        Require(Json.Write(Json.Read<Everything>(old), true) == text);
        Require(System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<Everything>(text, library), library) == old);
        var strict = System.Text.Json.JsonSerializer.Serialize(all); // Letters as \u numbers.
        Require(Json.Read<Everything>(strict)!.Items!.SequenceEqual(all.Items!));
#endif
        // A damaged file is noticed, so that it is kept instead of overwritten.
        foreach (var bad in new[] { "", " ", "{", "{\"On\":tru}", "{\"On\":1}", "{\"On\":null}", "{\"Sizes\":[1,]}", "{\"Sizes\":[1.5]}", "{\"Open\":[\"Clock\"]}",
            "{} x", "[]", "{\"Items\":\"a", "{\"Items\":[1]}", "{\"Garden\":{\"Fetched\":\"soon\"}}", "{\"Profiles\":{\"Layouts\":{\"a\":{\"Nobody\":null}}}}", "{'On':true}", "\0\0\0\0", new string('[', 5000) })
        {
            var noticed = false;
            try { Json.Read<Everything>(bad); } catch (JsonException) { noticed = true; }
            Require(noticed, bad.Length > 60 ? "deep" : bad);
        }
        for (var cut = 0; cut < text.Length; cut++)
            try { Json.Read<Everything>(text.Substring(0, cut)); Require(false, $"cut {cut}"); } catch (JsonException) { }
        var other = Json.Read<Everything>("{\"Unknown\":{\"a\":[true,false,null,-1.5e3]},\"Sizes\":[7]}")!;
        Require(other.On && other.Sizes is [7] && other.Items is null);

        Require(CommandLine.Join(["a", "", "b c", "say \"hi\"", @"C:\a b\", @"C:\a\", "\\\"", "줄\n바꿈"])
            == "a \"\" \"b c\" \"say \\\"hi\\\"\" \"C:\\a b\\\\\" C:\\a\\ \"\\\\\\\"\" \"줄\n바꿈\"");
        var folder = Path.Combine(Path.GetTempPath(), "DeskKitty-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "a", "b"));
            foreach (var f in new[] { "1.lnk", "2.txt", "a/3.lnk", "a/b/4.lnk" }) File.WriteAllText(Path.Combine(folder, f), "");
            Require(FolderTree.Files(folder, "*.lnk", 1).Select(Path.GetFileName).SequenceEqual(["1.lnk", "3.lnk"]) && FolderTree.Files(folder, "*", 9).Count() == 4);
            Require(!FolderTree.Files(Path.Combine(folder, "none"), "*", 9).Any());
        }
        finally { Directory.Delete(folder, true); }
        Console.WriteLine("PASS saved files, also those of earlier versions");
    }

    private static readonly Box[] Screens =
    [
        new(0, 0, 1280, 672), new(-1920, -180, 1920, 1032), new(1470, 0, 1080, 1840),
        new(0, 956, 2560, 1392), new(0, 0, 1024, 720), new(0, 0, 800, 500),
    ];

    private static void Dock()
    {
        DockSlot icon = new(DockLayout.Icon, true), rule = new(1, false);
        DockSlot[] slots = [icon, rule, icon, icon, icon, icon, rule, icon, new(178, false)];
        const double left = 200;
        var total = DockLayout.Total(slots);
        var rest = DockLayout.Place(slots, left, null, 1);
        Require(rest[0].X == left && Math.Abs(rest[^1].X + rest[^1].W - left - total) < 1e-9);
        for (var i = 0; i < slots.Length; i++) Require(rest[i].W == slots[i].Width);
        var still = DockLayout.Place(slots, left, 400, 0);
        for (var i = 0; i < slots.Length; i++) Require(Math.Abs(still[i].X - rest[i].X) < 1e-9 && still[i].W == rest[i].W);
        for (var p = left; p <= left + total; p += 0.5)
        {
            var placed = DockLayout.Place(slots, left, p, 1);
            Require(placed[0].X >= left - DockLayout.Spread && placed[^1].X + placed[^1].W <= left + total + DockLayout.Spread);
            for (var i = 0; i < slots.Length; i++)
            {
                Require(slots[i].Grows ? placed[i].W >= DockLayout.Icon && placed[i].W <= DockLayout.Icon + DockLayout.Swell : placed[i].W == slots[i].Width);
                if (i > 0) Require(Math.Abs(placed[i].X - placed[i - 1].X - placed[i - 1].W - DockLayout.Gap) < 1e-9);
                // The icon under the pointer at rest is also the one under it when it has grown.
                if (p >= rest[i].X && p <= rest[i].X + rest[i].W) Require(p >= placed[i].X - 1e-9 && p <= placed[i].X + placed[i].W + 1e-9);
            }
        }
        Require(Math.Abs(DockLayout.Place(slots, left, rest[3].X + DockLayout.Icon / 2, 1)[3].W - DockLayout.Icon - DockLayout.Swell) < 1e-9);

        DockTarget notepad = new("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", null), old = new(null, @"C:\Windows\notepad.exe");
        Require(notepad.Runs(new("microsoft.windowsnotepad_8wekyb3d8bbwe!app", @"C:\Program Files\WindowsApps\Notepad.exe")) && !notepad.Runs(old) && !old.Runs(notepad));
        Require(old.Runs(new(null, @"c:\windows\NOTEPAD.EXE")) && !new DockTarget(null, null).Runs(new(null, null)));
        Require(DockTarget.Started("--processStart Discord.exe") == "Discord.exe" && DockTarget.Started("--processStart \"My App.exe\" --a") == "My App.exe" && DockTarget.Started("--x") is null);
        DockTarget discord = new(null, @"C:\Users\a\AppData\Local\Discord\Update.exe", "Discord.exe");
        Require(discord.Runs(new(null, @"C:\Users\a\AppData\Local\Discord\app-1.0.9\Discord.exe")) && !discord.Runs(new(null, @"C:\Other\Discord.exe")));
        Console.WriteLine("PASS Dock layout and recognising applications");
    }

    private static void Bounds()
    {
        var stored = new Box(-1900, -120, 600, 320);
        Require(DisplayLayout.Region(stored, []) == -1);
        Require(DisplayLayout.Region(stored, [Screens[0]]) == 0);
        Require(DisplayLayout.Region(stored, Screens) == 1);
        Require(DisplayLayout.Region(new(1430, 700, 180, 90), Screens) == 2);
        foreach (var area in Screens)
        {
            foreach (var key in Pieces.All)
                foreach (var proposal in new[] { stored, new(1430, 200, 180, 90), new Box(6000, -3000, 4800, 3600) })
                    foreach (var horizontal in new[] { true, false })
                    {
                        var shelf = horizontal ? new Extent(606, 96) : new Extent(240, 460);
                        var r = DisplayLayout.Bounded(key, proposal, area, shelf, horizontal);
                        Require(area.Contains(r) && r.Valid);
                        if (key == Piece.Clock) Require(Math.Abs(r.H - r.W * 216 / 418) <= 1);
                    }
            var occupied = new Box(area.X + 12, area.Y + 12, 285, 148);
            var moved = DisplayLayout.Vacant(occupied, area, [occupied]);
            Require(moved is { } m && area.Contains(m) && !occupied.Intersects(m));
        }
        Console.WriteLine("PASS widget bounds on 6 screens, overlap and disconnected display");
    }

    private static void Smart()
    {
        var area = new Box(0, 0, 1920, 1032);
        var origin = new Arrangement
        {
            [Piece.Clock] = new(32, 24, 580, 300),
            [Piece.Calendar] = new(30, 340, 305, 60),
            [Piece.Weather] = new(357, 338, 141, 62),
            [Piece.Reminders] = new(31, 414, 288, 130),
        };
        var start = origin[Piece.Clock];
        var large = new Box(32, 24, 774, 400);
        var pushed = SmartLayout.Push(Piece.Clock, large, origin, area);
        Require(pushed is not null);
        foreach (var key in new[] { Piece.Calendar, Piece.Weather, Piece.Reminders })
            Require(pushed![key] == origin[key].Offset(0, 100));
        var memory = new PushHistory();
        memory.Record(Piece.Clock, origin, pushed!);
        memory = Copy(memory);
        Require(memory.Resting(Piece.Clock, pushed!).Same(origin));
        Require(SmartLayout.Push(Piece.Clock, start, memory.Resting(Piece.Clock, pushed!), area)!.Same(origin));

        // The same cascade must work upwards, because the axis differs from the macOS version.
        var above = new Arrangement { [Piece.Clock] = new(32, 700, 580, 300), [Piece.Focus] = new(40, 600, 264, 84) };
        var up = SmartLayout.Push(Piece.Clock, new(32, 640, 580, 300), above, area);
        Require(up![Piece.Focus] == new Box(40, 540, 264, 84));

        var huge = new Box(32, 24, 1753, 906);
        var limited = SmartLayout.Fit(Piece.Clock, start, huge, origin, area,
            r => DisplayLayout.Bounded(Piece.Clock, r, area, new(1, 1), false))!;
        Require(limited[Piece.Clock].H > large.H && limited[Piece.Clock].H < huge.H);
        Require(limited[Piece.Reminders].Bottom <= area.Bottom - 8);
        Box[] peer = [new(32, 340, 305, 60)];
        Require(SmartLayout.Snap(start.Offset(3, 0), peer, null, false) == start);
        // Dragging the bottom right corner to 18 units above a neighbour settles on the 16 unit gap.
        Require(SmartLayout.Snap(new(32, 24, 250, 298), peer, 1, false) == new Box(32, 24, 250, 300));
        Require(SmartLayout.Snap(new(60, 418, 200, 100), peer, 2, false).Y == 416);
        Console.WriteLine("PASS cascade in both directions, exact reversal, snapping and taskbar boundary");
    }

    private static DisplayInfo Screen(string id, double x, double y, double w, double h, bool inside = false, double scale = 1) =>
        new(id, new(x, y, w, h), new(x, y, w, h - 48), scale, inside);

    private static void Profiles()
    {
        var left = Screen("A", 0, 0, 1920, 1080);
        var right = Screen("B", 1920, -80, 1920, 1080);
        var laptop = Screen("internal", 0, 0, 1440, 900, true, 2);
        var small = Screen("B", -1280, 60, 1280, 800);
        var solo = new Arrangement { [Piece.Clock] = new(32, 24, 478, 247) };
        var both = new Arrangement { [Piece.Clock] = new(32, 54, 478, 247), [Piece.Terminal] = new(1952, 54, 371, 289) };
        var store = new ScreenProfiles();
        store.Save(solo, [laptop], new());
        store.Save(both, [left, right], new());
        store = Copy(store);
        Require(store.Resolve([laptop]).Same(solo));
        Require(store.Resolve([right, left]).Same(both));
        Require(store.Resolve([left, right, laptop]).Same(both));
        Require(store.Resolve([small, left])[Piece.Terminal] == new Box(-1248, 194, 371, 289));
        Require(store.Resolve([left]).Count == 0);
        store.Save([], [laptop], new());
        Require(store.Resolve([laptop]).Count == 0 && store.Resolve([left, right]).Same(both));

        var twins = DisplayInfo.Distinct([Screen("X", 1920, 0, 1920, 1080), Screen("X", 0, 0, 1920, 1080)]);
        Require(twins[0].Id == "X-1" && twins[1].Id == "X-0");
        // A 200% laptop panel left of a 100% monitor. Layout frames stay apart and pixels round trip.
        var hidpi = new DisplayInfo("H", new(-2880, 0, 1440, 900), new(-2880, 0, 1440, 852), 2, true);
        Require(hidpi.ToPixels(new(-2780, 50, 100, 80)) == (-2680, 100, 200, 160));
        Require(hidpi.ToLayout(-2680, 100) == new Vec(-2780, 50));
        Console.WriteLine("PASS display identity, reconnect, resolution change, reset and mixed scaling");
    }

    private static void Defaults()
    {
        // Galaxy Book3 at 150%, the 2880 x 1800 models at 200%, common laptops and monitors.
        (string, Box)[] areas =
        [
            ("1920x1080 150%", new(0, 0, 1280, 672)), ("2880x1800 200%", new(0, 0, 1440, 852)),
            ("2880x1800 175%", new(0, 0, 1645, 980)), ("1920x1080 125%", new(0, 0, 1536, 816)),
            ("1920x1080 100%", new(0, 0, 1920, 1032)), ("2560x1440 100%", new(-2560, 0, 2560, 1392)),
            ("1920x1200 150%", new(0, 0, 1280, 752)),
        ];
        var first = new HashSet<Piece>(Pieces.Kinds);
        first.Remove(Piece.Garden);
        first.Remove(Piece.Terminal);
        foreach (var (name, area) in areas)
            foreach (var corner in new[] { true, false })
                foreach (var place in Enum.GetValues<ShelfPlace>())
                    foreach (var visible in new[] { first, [.. Pieces.Kinds] })
                    {
                        var options = new LayoutOptions { Corner = corner, Shelf = place, Folders = 3, Visible = visible };
                        var all = DefaultLayout.Fill([], options, area);
                        Require(all.Count == Pieces.Kinds.Length);
                        foreach (var key in visible) Require(area.Contains(all[key]));
                        var overlaps =
                            from a in visible from b in visible where a < b && all[a].Intersects(all[b]) select $"{a}/{b}";
                        var list = string.Join(" ", overlaps);
                        // The first launch must always be clean. Everything at once may not fit a small screen.
                        if (visible == first && corner && place == ShelfPlace.BottomRight)
                        {
                            if (list.Length > 0) Console.Error.WriteLine($"{name}: {list}");
                            Require(list.Length == 0);
                            Require(visible.All(k => all[k].X >= area.X + 100));
                        }
                        else if (list.Length > 0 && area.W >= 1900) Require(false, $"{name} {corner} {place}: {list}");
                    }
        // Hiding one card leaves every other widget where it was.
        foreach (var (name, area) in areas)
            foreach (var hidden in new[] { Piece.Weather, Piece.Calendar, Piece.Reminders })
            {
                var all = DefaultLayout.Fill([], new() { Visible = first }, area);
                var rest = first.Where(k => k != hidden).ToHashSet();
                var less = DefaultLayout.Fill([], new() { Visible = rest }, area);
                foreach (var key in rest) Require(less[key] == all[key], $"{name}: hiding {hidden} moved {key} from {all[key]} to {less[key]}");
            }
        var screen = new Box(0, 0, 1920, 1032);
        var saved = new Arrangement { [Piece.Clock] = new(1200, 24, 481, 249), [Piece.Weather] = new(400, 500, 300, 200) };
        var next = DefaultLayout.Fill(saved, new(), screen);
        Require(next[Piece.Clock] == saved[Piece.Clock] && next[Piece.Weather] == saved[Piece.Weather]);
        Require(next.All(a => next.All(b => a.Key == b.Key || !a.Value.Intersects(b.Value))));
        // Additional terminals never move another widget and stay on the screen.
        foreach (var (name, area) in areas)
        {
            var one = DefaultLayout.Fill([], new(), area);
            var four = DefaultLayout.Fill([], new() { Visible = [.. Pieces.All] }, area);
            Require(one.Count == Pieces.Kinds.Length && four.Count == Pieces.All.Length && one.All(p => four[p.Key] == p.Value));
            var spots = Pieces.Terminals.Select(k => four[k]).ToList();
            Require(spots.All(area.Contains) && spots.Distinct().Count() == 4, $"{name}: {string.Join(" ", spots)}");
        }
        var corner1 = new Box(1920 - 8 - 380, 1032 - 8 - 178, 380, 178);
        Require(DefaultLayout.NextTerminal(corner1, screen, [screen], false) == corner1.Offset(-28, -28));
        var low = corner1 with { X = 300, Y = 1020 - 178 };
        Require(DefaultLayout.NextTerminal(low, screen, [screen], false) == low.Offset(28, -28));
        Require(new[] { "Terminal", "Terminal2", "Terminal3", "Terminal4" }.SequenceEqual(Pieces.Terminals.Select(k => k.ToString())));
        Require((int)Piece.Terminal == 7 && (int)Piece.Terminal2 == 10 && Piece.Terminal4.Label() == "터미널 4");
        Console.WriteLine("PASS default arrangement on 7 screens, saved widgets stay in place");
    }

    private static void Recovery()
    {
        var small = new Box(0, 0, 1280, 672);
        var visible = new HashSet<Piece>(Pieces.All);
        var wanted = DefaultLayout.Fill([], new() { Folders = 2 }, new(0, 0, 1920, 1032));
        var shown = DefaultLayout.Recover(wanted, visible, (_, _) => small, new(252, 96), true);
        Require(shown.Values.All(small.Contains) && shown.Count == wanted.Count);
        var overlap = new Arrangement { [Piece.Weather] = new(100, 100, 142, 72), [Piece.Focus] = new(120, 120, 264, 84) };
        Require(DefaultLayout.Recover(overlap, visible, (_, _) => small, new(252, 96), true).Same(overlap));
        Console.WriteLine("PASS smaller screen recovery and intentional overlaps");
    }

    private static void Focus()
    {
        var t = new DateTime(2026, 1, 1);
        DateTime At(double s) => t.AddSeconds(s);
        var s = new FocusSession();
        Require(s.Clock == "25:00" && s.Label == "Focus" && s.Action == "시작");
        s.Toggle(t);
        Require(!s.Advance(At(60.4)));
        Require(s.Clock == "24:00" && s.Action == "일시 정지");
        s.Toggle(At(61));
        s.Advance(At(900));
        Require(s.Clock == "23:59" && s.Action == "계속");
        s.Toggle(At(900));
        Require(s.Advance(At(900 + 1439)));
        Require(s.Label == "Break" && s.Running && s.Clock == "05:00" && s.Round == 1);
        s.Advance(At(900 + 1439 + 300));
        Require(s.Label == "Focus" && !s.Running && s.Round == 2 && s.Clock == "25:00");
        s.Toggle(t);
        s.Advance(At(1600));
        Require(s.Label == "Break" && s.Clock == "03:20");
        s.Restart();
        Require(s.Clock == "05:00" && !s.Running);
        s = new();
        s.Toggle(t);
        s.Advance(At(40000));
        Require(s.Label == "Focus" && s.Round == 2 && !s.Running);
        s = new();
        for (var i = 0; i < 7; i++) s.Skip(t);
        Require(s.Label == "Long Break" && s.Clock == "15:00" && s.Round == 4 && !s.Running);
        s.Skip(t);
        Require(s.Label == "Focus" && s.Round == 1);
        s.Toggle(t);
        s.Skip(At(5));
        Require(s.Label == "Break" && s.Running && s.Clock == "05:00");
        s.Skip(At(6));
        Require(s.Label == "Focus" && !s.Running);
        Console.WriteLine("PASS focus periods, pause, automatic break, wake, skip and long break");
    }

    private static void Graph()
    {
        var start = new DateTime(2024, 1, 1);
        var html = string.Concat(Enumerable.Range(0, 365).Select(i =>
            $"<td data-date=\"{Garden.Key(start.AddDays(i))}\" id=\"d{i}\" data-level=\"2\"></td>"
            + $"<tool-tip for=\"d{i}\">{(i == 0 ? "No" : "1,234")} contributions</tool-tip>"));
        var g = Garden.Parse(html);
        Require(g?.Days.Count == 365 && g.Days["2024-01-01"].Count == 0 && g.Days["2024-01-02"].Count == 1234);
        Require(Garden.Parse("Unavailable") is null);
        var reordered = html.Replace("<td data-date=\"", "<div data-level='3' data-date=\"")
            .Replace(" data-level=\"2\"></td>", "></div>")
            .Replace("1,234 contributions", "<b>1</b>&nbsp;contribution");
        var v = Garden.Parse(reordered);
        Require(v?.Days["2024-02-29"] == new GardenCell(3, 1));
        var direct = reordered.Replace("data-level='3'", "data-count=17 data-level='4'");
        Require(Garden.Parse(direct)?.Days["2024-01-01"].Count == 17);
        Require(Garden.Parse(html.Replace("tool-tip", "other"))?.Days["2024-01-02"].Count is null);
        Require(Garden.Parse(html.Replace("2024-02-29", "2024-02-30")) is null);
        Require(Garden.Parse(html + html) is null && Garden.Parse(html[..(html.Length / 2)]) is null);
        Require(Garden.Parse(new string(' ', 4_000_001)) is null);
        Require(Copy(g!).Days.Count == 365);
        Require(Garden.ValidLogin("octo-cat1") && !Garden.ValidLogin("-a") && !Garden.ValidLogin("a--b")
            && !Garden.ValidLogin("한글") && !Garden.ValidLogin("a/b") && !Garden.ValidLogin(new string('a', 40)));
        Console.WriteLine("PASS graph variants, counts, duplicate, invalid and truncated responses");
    }

    private static void Forecast()
    {
        const string ok = """{"current":{"temperature_2m":-3.4,"weather_code":71,"is_day":0},"daily":{"temperature_2m_max":[1.2],"temperature_2m_min":[-8.9]}}""";
        var c = Conditions.Parse(ok);
        Require(c == new Conditions(-3.4, 71, false, 1.2, -8.9) && c.Style.Name == "눈");
        foreach (var bad in new[] { "", "{}", "[]", ok.Replace("[1.2]", "[]"), ok.Replace("-3.4", "null"), ok.Replace("71", "\"x\"") })
            Require(Conditions.Parse(bad) is null);
        Require(City.Find("서울")!.Forecast.Contains("latitude=37.57&longitude=126.98") && City.Find("") is null);
        Console.WriteLine("PASS forecast parsing and malformed responses");
    }

    private static void Todos()
    {
        var today = new DateTime(2026, 12, 24);
        var list = new TodoList();
        Require(list.Add(" \r\n ") is null);
        var a = list.Add("장보기\r\n목록")!;
        var b = list.Add("치과 예약", today.AddDays(3).AddHours(5))!;
        var c = list.Add("보고서", today)!;
        a.Created = today.AddHours(1);
        Require(a.Title == "장보기 목록" && b.Due == today.AddDays(3));
        Require(list.Open.SequenceEqual([c, b, a]));
        c.Done = today;
        list = Copy(list);
        Require(list.Open.Count == 2 && list.Finished.Single().Title == "보고서" && list.Open[0].Due == today.AddDays(3));
        Require(TodoList.DueText(today, today) == "오늘" && TodoList.DueText(today.AddDays(-2), today) == "2일 지남");
        Require(TodoList.DueText(new(2027, 1, 3), today) == "2027. 1. 3.");
        // Several days: what lists show before, during and after them.
        var trip = new Dates(new(2027, 1, 15), new(2027, 1, 17));
        string At(int month, int day) => trip.Text(new(2027, month, day));
        Require(trip.Count == 3 && trip.Text(today) == "2027. 1. 15.~17." && At(1, 2) == "1월 15~17일");
        Require(At(1, 15) == "17일까지" && At(1, 16) == "내일까지" && At(1, 17) == "오늘까지" && At(1, 19) == "2일 지남");
        Require(!trip.Late(new(2027, 1, 17)) && trip.Late(new(2027, 1, 18)) && trip.Full() == "1월 15일 (금) ~ 1월 17일 (일)");
        var newYear = new Dates(new(2026, 12, 30), new(2027, 1, 2));
        Require(newYear.Text(today) == "12월 30일~1월 2일" && newYear.Text(new(2026, 12, 30)) == "1월 2일까지");
        Require(new Dates(new(2027, 1, 30), new(2027, 2, 2)).Text(today) == "2027. 1. 30.~2. 2.");
        Require(new Dates(today.AddHours(9), today.AddDays(-4)) == new Dates(today) && new Dates(today).Text(today) == "오늘");
        var item = list.Add("여행")!;
        item.When = trip;
        list = Copy(list);
        item = list.Items[^1];
        Require(item.When == trip && item.Due == trip.First && item.Until == trip.Last && list.Open[1] == item);
        item.When = new(today);
        Require(item.Due == today && item.Until is null);
        item.When = null;
        Require(item.When is null && item.Due is null && item.Until is null);
        // The calendar starts on a Sunday and holds every day of any month, also in leap years.
        for (var month = new DateTime(2024, 1, 1); month.Year < 2032; month = month.AddMonths(1))
        {
            var start = TodoList.MonthStart(month.AddDays(20));
            Require(start.DayOfWeek == DayOfWeek.Sunday && start <= month && start > month.AddDays(-7) && start.AddDays(TodoList.MonthDays) >= month.AddMonths(1));
        }
        Require(TodoList.MonthStart(today) == new DateTime(2026, 11, 29) && TodoList.MonthStart(new(2026, 2, 28)) == new DateTime(2026, 2, 1));
        Require(TodoList.Limit(0, 900) == 0 && TodoList.Limit(1, 900) == 0 && TodoList.Limit(3, 900) == 3);
        Require(TodoList.Limit(5, 100) == 3 && TodoList.Limit(6, 178) == 7);
        Console.WriteLine("PASS to-do order, due dates, saving and preview limits");
    }

    private static void TodoGroups()
    {
        var today = new DateTime(2026, 12, 24);
        // Lists saved before categories existed, and damaged ones.
        foreach (var json in new[] { "{\"Items\":[{\"Title\":\"장보기\"}]}", "{\"Items\":[{\"Title\":\"장보기\"}],\"Groups\":null}" })
        {
            var old = Json.Read<TodoList>(json)!;
            Require(!old.Grouped && old.Open.Single().Title == "장보기" && old.Today(old.Items[0].Created).Single().Group is null);
        }
        var list = new TodoList();
        Require(list.Today(today).Count == 0);
        var loose = list.Add("분류 없는 일")!;
        var study = list.AddGroup("  학교\n공부 ")!;
        var dive = list.AddGroup("다이빙")!;
        Require(list.GroupProblem("다이빙") is not null && list.GroupProblem("다이빙", dive) is null && list.GroupProblem(" ") is not null);
        Require(list.NextColor() == TodoList.Palette[2].Color);
        Require(study.Name == "학교 공부" && study.Color != dive.Color && list.AddGroup("다이빙") is null && list.AddGroup(" ") is null);
        Require(TodoList.GroupName(new string('가', 50)).Length == TodoList.GroupNameLength);
        var first = list.Add("과제 제출", null, study)!;
        var second = list.Add("일지 제출", null, study)!;
        var third = list.Add("발표", today, study)!;
        foreach (var each in list.Items) each.Created = today.AddHours(9);
        var sections = list.Today(today);
        Require(sections.Select(s => s.Group).SequenceEqual([study, dive, null]) && sections[1].Items.Count == 0 && sections[2].Items.Single() == loose);
        Require(sections[0].Items.SequenceEqual([first, second, third]));
        // Everything stays on the day it was written, and the next day starts empty.
        first.Done = today.AddHours(23.9);
        Require(list.Today(today)[0].Items.SequenceEqual([first, second, third]) && list.FinishedBefore(today).Count == 0);
        Require(list.Today(today.AddDays(1)).All(s => s.Items.Count == 0) && list.FinishedBefore(today.AddDays(1)).Single() == first);
        Require(list.On(today.AddDays(1), today.AddDays(1)).Count == 0 && list.On(today, today).Count == 2);
        Require(list.On(today, today.AddDays(1))[0].Items.SequenceEqual([first, second, third]) && list.Days.SequenceEqual([today]));
        // Items move to any day. On a later day they wait until it is today.
        TodoList.Move(second, today.AddDays(2).AddHours(5), today.AddDays(1.5));
        Require(second.Created == today.AddDays(2) && list.Today(today.AddDays(1)).All(s => s.Items.Count == 0));
        Require(list.On(today.AddDays(2), today.AddDays(1)).Single().Items.Single() == second && list.Today(today.AddDays(2))[0].Items.Single() == second);
        second.Created = today.AddHours(9);
        TodoList.Move(second, today.AddHours(20), today.AddDays(1.5));
        Require(second.Created == today.AddHours(9));
        TodoList.Move(second, today.AddDays(1), today.AddDays(1.5));
        TodoList.Move(first, today.AddDays(-2), today.AddDays(1.5));
        Require(list.On(today.AddDays(1), today.AddDays(1)).Single().Items.Single() == second && first.Done == today.AddHours(23.9));
        Require(list.On(today.AddDays(-2), today.AddDays(1)).Single().Items.Single() == first && list.Days.Count == 3);
        first.Created = second.Created = today.AddHours(9);
        Require(list.Open.Count == 3);
        list.MoveGroup(study, 1);
        list.MoveGroup(study, 1);
        Require(list.Groups.SequenceEqual([dive, study]));
        list = Copy(list);
        study = list.Groups[1];
        Require(study.Name == "학교 공부" && list.Today(today)[1].Items.Count == 3 && list.GroupOf(list.Items[1]) == study);
        list.RemoveGroup(study);
        Require(list.Items.Count == 4 && list.Today(today)[^1] is { Group: null, Items.Count: 4 });
        list.Items[0].Group = Guid.NewGuid();
        Require(list.Today(today)[^1].Items.Count == 4);
        for (var i = 0; i < 6; i++) list.AddGroup($"{i}");
        Require(list.Groups.Select(g => g.Color).Distinct().Count() == 7);
        Console.WriteLine("PASS to-do categories, the end of the day and older files");
    }

    private static void Keyboard()
    {
        static string Typed(string text) => string.Concat(Hangul.Letters(text).Select(l => l.Letter));
        Require(Typed("카카오톡 A1") == "ㅋㅏㅋㅏㅇㅗㅌㅗㄱ a1" && Typed("과없의ㄳ") == "ㄱㅗㅏㅇㅓㅂㅅㅇㅡㅣㄱㅅ");
        Require(Hangul.Letters("값a").Select(l => l.From).SequenceEqual([0, 0, 0, 0, 1]));
        // Every syllable comes back from its letters.
        foreach (var word in new[] { "카카오톡", "과제", "없었다", "의자", "읽기", "값싼", "앉아", "까치", "쬐다", "워드", "웹툰", "한글", "각", "ㅋㅋ" })
            Require(Hangul.Compose(Typed(word)) == word, word);
        for (var c = '가'; c <= '힣'; c++) Require(Hangul.Compose(Typed(c.ToString())) == c.ToString(), c.ToString());

        Require(Hangul.Switched("zkzkdh") == "카카오" && Hangul.Switched("zkzkdhxhr") == "카카오톡" && Hangul.Switched("ZKZKDH") == "카카오");
        Require(Hangul.Switched("rhkwp") == "과제" && Hangul.Switched("RKcl") == "까치" && Hangul.Switched("rhkwp 1") == "과제 1");
        Require(Hangul.Switched("촏") == "che" && Hangul.Switched("초개ㅡㄷ") == "chrome" && Hangul.Switched("ㅈㅐㄱㅇ") == "word");
        foreach (var word in new[] { "report", "chrome", "123", "", "카카오 talk", "s" }) Require(Hangul.Switched(word) is null, word);
        Require(Hangul.Toward("카카오", "x") == "x로" && Hangul.Toward("정", "x") == "x으로" && Hangul.Toward("한글", "x") == "x로" && Hangul.Toward("chrome", "x") == "x로");
        Console.WriteLine("PASS Hangul letters and the other keyboard");
    }

    private static void Finding()
    {
        static Hit? In(string text, string name) => new Query(text).In(name);
        // Every step of typing 카카오톡 finds it.
        foreach (var step in new[] { "ㅋ", "카", "캌", "카카", "카캉", "카카오", "카카옽", "카카오토", "카카오톡", " 카카오톡 " }) Require(In(step, "카카오톡") is { Rank: 0 }, step);
        foreach (var step in new[] { "ㅏ", "아", "카톡", "카카오톡1", "오톢" }) Require(In(step, "카카오톡") is null, step);
        Require(In("과제", "운영체제_과제3.pdf") is { Rank: 1, Parts: [(5, 2)] } && In("chrome", "Google Chrome") is { Rank: 1, Parts: [(7, 6)] });
        Require(In("제", "운영체제") is { Rank: 2, Parts: [(3, 1)] } && In("code", "VisualStudioCode") is { Rank: 1 } && In("hot", "photo") is { Rank: 2 });
        Require(In("과제 운영", "운영체제_과제3.pdf") is { Rank: 1, Parts: [(5, 2), (0, 2)] } && In("과제 없음", "운영체제_과제3.pdf") is null);
        Require(new Query("  ").Empty && In("", "a") is null);

        string[] names = ["카카오톡", "Google Chrome", "Zoom", "메모장"];
        List<string> Pick(string text, out bool switched) => [.. new Query(text).Pick(names, n => n, out switched).Select(p => p.Item)];
        Require(Pick("zkzkdh", out var other).SequenceEqual(["카카오톡"]) && other && Pick("z", out other).SequenceEqual(["Zoom"]) && !other);
        Require(Pick("초개ㅡㄷ", out other).SequenceEqual(["Google Chrome"]) && other && Pick("없는것", out other).Count == 0 && !other);

        var sql = new Query("it's 100%").Sql([@"C:\Users\a", @"D:\"], 5);
        Require(sql.StartsWith("SELECT TOP 5 ") && sql.Contains("(SCOPE='file:C:/Users/a' OR SCOPE='file:D:/')") && sql.Contains("LIKE '%it''s%'") && sql.Contains("LIKE '%100_%'"), sql);
        sql = new Query("rhkwp").Sql([@"C:\"], 5);
        Require(sql.Contains("'%rhkwp%'") && sql.Contains("'%과제%'") && sql.Contains("'%" + "과제".Normalize(System.Text.NormalizationForm.FormD) + "%'"), sql);
        Require(new Query("과젱").Sql([@"C:\"], 5).Contains("'%과제%'") && new Query("과제ㅇ").Sql([@"C:\"], 5).Contains("'%과제%'"));

        (string, string)[] known = [(@"C:\Users\a", "홈"), (@"C:\Users\a\Documents", "문서"), ("", "없음")];
        Require(FoundFile.Place(@"C:\Users\a\Documents\운영체제\과제2.docx", known) == "문서 › 운영체제" && FoundFile.Place(@"C:\Users\a\x.txt", known) == "홈");
        Require(FoundFile.Place(@"C:\Users\a\Documents\1\2\3\x.txt", known) == "문서 › … › 3" && FoundFile.Place(@"D:\영화\x.mp4", known) == "D: › 영화" && FoundFile.Place(@"D:\x.mp4", known) == "D:");
        Require(FoundFile.Place(@"C:\Users\ab\x.txt", known) == "C: › Users › ab");
        Require(FoundFile.Shown(@"C:\a\과제.pdf", 0) && FoundFile.Shown(@"C:\a\숨김", FileAttributes.Hidden | FileAttributes.Directory));
        Require(!FoundFile.Shown(@"C:\a\앱.lnk", 0) && !FoundFile.Shown(@"C:\a\.git\x", 0) && !FoundFile.Shown(@"C:\a\AppData\x", 0) && !FoundFile.Shown(@"C:\a\desktop.ini", FileAttributes.System | FileAttributes.Hidden));

        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "하나", "둘", "셋"));
            File.WriteAllText(Path.Combine(root, "하나", "둘", "셋", "깊은 과제.txt"), "");
            File.WriteAllText(Path.Combine(root, "과제".Normalize(System.Text.NormalizationForm.FormD) + ".txt"), "");
            List<string> Walk(int depth, int most) => [.. FoundFile.Walk([root, root, Path.Combine(root, "없음")], depth, most, default).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal)];
            Require(Walk(9, 99).SequenceEqual(["과제.txt", "깊은 과제.txt", "둘", "셋", "하나"]) && Walk(1, 99).SequenceEqual(["과제.txt", "둘", "하나"]) && Walk(9, 1).Count <= 2);
            Require(FoundFile.Walk([root], 9, 99, new(true)).Count == 0);
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS search in names, the question to the index and folders without it");
    }

    private sealed class FakeFolders : IFolderAccess
    {
        public readonly Dictionary<string, (string Id, bool Hidden)> Map = [];
        public bool Refuse;
        public string? Identity(string path) => Map.TryGetValue(path, out var v) ? v.Id : null;
        public bool IsHidden(string path) => Map[path].Hidden;
        public bool SetHidden(string path, string identity, bool hidden)
        {
            if (Refuse || Identity(path) != identity) return false;
            Map[path] = (identity, hidden);
            return true;
        }
        public IEnumerable<string> Folders(string root) => Map.Keys;
    }

    private static void Journal()
    {
        var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            string At(string name) => Path.Combine(Path.GetFullPath(root), name);
            var file = At("journal/icons.json");
            var disk = new FakeFolders();
            disk.Map[At("work")] = ("1", false);
            disk.Map[At("private")] = ("2", true);
            new IconJournal(file, disk).Sync([At("work"), At("private"), At("missing")], root);
            Require(disk.Map[At("work")].Hidden);

            // Restart after a crash. The folder was renamed and another one took its name.
            disk.Map[At("renamed")] = disk.Map[At("work")];
            disk.Map[At("work")] = ("3", true);
            var next = new IconJournal(file, disk);
            Require(next.Saved.Count == 1);
            next.Sync([], root);
            Require(!disk.Map[At("renamed")].Hidden && disk.Map[At("work")].Hidden && disk.Map[At("private")].Hidden);
            Require(next.Saved.Count == 0);

            disk.Refuse = true;
            next.Sync([At("renamed")], root);
            Require(next.Saved.Count == 0 && !disk.Map[At("renamed")].Hidden);
            disk.Refuse = false;
            next.Sync([Path.Combine(root, "nested", "renamed")], root);
            Require(next.Saved.Count == 0);

            // Another program keeps the file while a folder is shown again, as when a virus scanner looks at an update.
            next.Sync([At("renamed")], root);
            Require(next.Saved.Count == 1 && disk.Map[At("renamed")].Hidden);
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) next.Sync([], root);
            Require(!disk.Map[At("renamed")].Hidden);
            var updated = new IconJournal(file, disk);
            Require(updated.Saved.Count == 1);
            updated.Sync([At("renamed")], root);
            Require(disk.Map[At("renamed")].Hidden && !updated.Failed);
            updated.Sync([], root);
            Require(!disk.Map[At("renamed")].Hidden && updated.Saved.Count == 0);
            // It could not be written down, so nothing is hidden, but the next time works.
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) updated.Sync([At("renamed")], root);
            Require(!disk.Map[At("renamed")].Hidden && !updated.Failed);
            updated.Sync([At("renamed")], root);
            Require(disk.Map[At("renamed")].Hidden);
            updated.Sync([], root);

            File.WriteAllText(file, "bad JSON");
            var broken = new IconJournal(file, disk);
            broken.Sync([At("renamed")], root);
            Require(broken.Failed && !disk.Map[At("renamed")].Hidden && File.ReadAllText(file) == "bad JSON");
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS unclean restart, rename, replacement, user-hidden folder and journal failure");
    }

    private static void Output()
    {
        const string marker = "__DK_test__";
        var source = "첫 줄\r\n\x1b[32m초록\x1b[0m 끝 __DK_almost\r\n" + marker + "C:\\작업 폴더\r\n";
        for (var size = 1; size < source.Length; size++)
        {
            var o = new ShellOutput(marker);
            var text = "";
            for (var i = 0; i < source.Length; i += size) text += o.Feed(source.Substring(i, Math.Min(size, source.Length - i)));
            text += o.Finish();
            Require(text == "첫 줄\n초록 끝 __DK_almost\n" && o.Directory == "C:\\작업 폴더");
        }
        var plain = new ShellOutput(marker);
        Require(plain.Feed("abc__DK_") + plain.Finish() == "abc__DK_" && plain.Directory is null);
        var big = new ShellOutput(marker, 100);
        var sum = big.Feed(new string('x', 90)) + big.Feed(new string('y', 90)) + big.Feed("more") + big.Feed(marker + "D:\\");
        Require(sum.Contains("생략") && !sum.Contains("more") && big.Directory == "D:\\");
        Console.WriteLine("PASS split output, escape codes, working directory and output limit");
    }

    private static void Pins()
    {
        // The last two bytes of an item are its end.
        byte[] first = [4, 0, 7, 8, 0, 0], second = [3, 0, 9, 5, 0, 1, 2, 3, 0, 0];
        byte[] list = [0, 6, 0, 0, 0, .. first, 0, 10, 0, 0, 0, .. second, 255];
        Require(TaskbarPins.Entries(list) is [var a, var b] && a.SequenceEqual(first) && b.SequenceEqual(second));
        Require(TaskbarPins.Entries([255]) is []);
        for (var cut = 0; cut < list.Length; cut++) Require(TaskbarPins.Entries([.. list.Take(cut)]) is null);
        Require(TaskbarPins.Entries([1, .. list]) is null); // Another version of Windows may use another list.
        Require(TaskbarPins.Entries([0, 6, 0, 0, 0, 9, 0, 7, 8, 0, 0, 255]) is null && TaskbarPins.Entries([0, 255, 255, 255, 255, 1, 255]) is null);
        Console.WriteLine("PASS applications of the taskbar");
    }

    private static void Titles()
    {
        Require(WindowTitle.Short("네이버 메일 - Chrome", "Chrome") == "네이버 메일");
        Require(WindowTitle.Short("Mail - Inbox - Google Chrome", "Chrome") == "Mail - Inbox" && WindowTitle.Short("Mail - Chrome", "Google Chrome") == "Mail");
        Require(WindowTitle.Short("Mail - Microsoft\u200b Edge", "Microsoft Edge") == "Mail");
        Require(WindowTitle.Short("a - b", "Chrome") == "a - b" && WindowTitle.Short("Chrome", "Chrome") == "Chrome" && WindowTitle.Short(" - Chrome", "Chrome") == "- Chrome");
        Require(WindowTitle.Short("", "메모장") == "메모장" && WindowTitle.Short("Mail - x", "") == "Mail - x");
        Console.WriteLine("PASS titles of windows");
    }

    private static void Logos()
    {
        string[] files = ["Logo.png", "Logo.scale-100.png", "Logo.scale-400.png", "Logo.targetsize-48.png", "Logo.targetsize-256_altform-unplated.png",
            "Logo.targetsize-256_altform-lightunplated.png", "Logo.targetsize-256_altform-unplated_contrast-black.png", "Logo.targetsize-16_altform-unplated.png", "LogoWide.scale-400.png"];
        Require(StoreLogo.Best(@"Assets\Logo.png", files) == "Logo.targetsize-256_altform-unplated.png");
        Require(StoreLogo.Best("Logo.png", files.Where(f => !f.Contains("256"))) == "Logo.scale-400.png"); // Larger than the smallest one for the taskbar.
        Require(StoreLogo.Best("Logo.png", [@"contrast-white\Logo.scale-400.png", @"scale-200\Logo.png", "Logo.png"]) == @"scale-200\Logo.png");
        Require(StoreLogo.Best("Logo.png", ["Other.png", "LogoWide.png", "Logo.jpg"]) is null && StoreLogo.Best("logo.PNG", ["Logo.png"]) == "Logo.png");
        Console.WriteLine("PASS logos of Store apps");
    }

    private static void Downloads()
    {
        var now = new DateTime(2026, 12, 28, 15, 0, 0);
        Require(RecentFile.Age(now.AddSeconds(-20), now) == "방금" && RecentFile.Age(now.AddMinutes(5), now) == "방금");
        Require(RecentFile.Age(now.AddMinutes(-20), now) == "20분 전" && RecentFile.Age(now.AddMinutes(-59.9), now) == "59분 전");
        Require(RecentFile.Age(new(2026, 12, 28, 10, 12, 0), now) == "오늘 오전 10:12" && RecentFile.Age(new(2026, 12, 27, 0, 1, 0), now) == "어제");
        Require(RecentFile.Age(new(2026, 12, 3), now) == "12월 3일" && RecentFile.Age(new(2025, 12, 28), now) == "2025년 12월 28일");
        Require(RecentFile.Amount(0) == "0KB" && RecentFile.Amount(1) == "1KB" && RecentFile.Amount(48 * 1024) == "48KB");
        Require(RecentFile.Amount(1258291) == "1.2MB" && RecentFile.Amount(250L << 20) == "250MB" && RecentFile.Amount(3L << 30) == "3GB");
        var folder = Path.Combine(Path.GetTempPath(), "DeskKitty-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            string[] names = ["a.pdf", "b.jpg", "c.crdownload", "d.tmp", ".hidden", "e.zip"];
            for (var i = 0; i < names.Length; i++)
            {
                var path = Path.Combine(folder, names[i]);
                File.WriteAllText(path, "x");
                File.SetCreationTime(path, DateTime.Now.AddHours(-i - 1));
                File.SetLastWriteTime(path, DateTime.Now.AddHours(-i - 1));
            }
            Require(RecentFiles.In(folder, 5).Select(f => f.Name).SequenceEqual(["a.pdf", "b.jpg", "e.zip"]) && RecentFiles.In(folder, 1).Count == 1);
            Directory.CreateDirectory(Path.Combine(folder, "photos"));
            Require(RecentFiles.In(folder, 5) is [{ Folder: true, Name: "photos" }, ..] list && list[0].Details(DateTime.Now) == "방금 · 폴더");
        }
        finally { Directory.Delete(folder, true); }
        Require(RecentFiles.In(folder, 5).Count == 0);
        Console.WriteLine("PASS newest downloads");
    }

    private static void Glass()
    {
        const int w = 300, h = 200;
        var green = new byte[w * h * 4];
        for (var i = 0; i < green.Length; i += 4) (green[i + 1], green[i + 3]) = (200, 255);
        var behind = Scenery.From(green, w, h, 0, 0, 1, 8);
        Require(behind.Soft[(100 * w + 150) * 4 + 1] == 200); // A blur leaves a plain color as it is.
        var look = GlassLook.Menu;
        var image = Liquid.Draw(behind, w, h, 0, 0, 1, new(50, 40, 200, 100), 15, 150, 9, look);
        (int B, int G, int R, int A) At(int x, int y) => (image[(y * w + x) * 4], image[(y * w + x) * 4 + 1], image[(y * w + x) * 4 + 2], image[(y * w + x) * 4 + 3]);
        Require(At(150, 90) is { A: 255 } middle && middle.G > middle.R && middle.R > 255 * look.White - 60);
        Require(At(150, 145).A == 255 && At(100, 145).A < 80 && At(5, 5).A == 0 && At(51, 41).A < 80); // The tail, beside it, far away and a corner.
        for (var i = 0; i < image.Length; i += 4) Require(Math.Max(image[i], Math.Max(image[i + 1], image[i + 2])) <= image[i + 3]); // Colors include the opacity.
        // Half open glass is as bright as closed glass once it lies on the same background, and closed at its edge.
        int[] Laid(double through)
        {
            var glass = Liquid.Draw(behind, w, h, 0, 0, 1, new(50, 40, 200, 100), 15, null, 9, GlassLook.Drop with { Color = 1, Through = through });
            Require(glass[(90 * w + 150) * 4 + 3] < 255 == through > 0 && glass[(90 * w + 52) * 4 + 3] > 240);
            for (var i = 0; i < glass.Length; i += 4) Require(Math.Max(glass[i], Math.Max(glass[i + 1], glass[i + 2])) <= glass[i + 3]);
            var o = (90 * w + 150) * 4;
            return [.. new[] { 0, 1, 2 }.Select(c => glass[o + c] + green[o + c] * (255 - glass[o + 3]) / 255)];
        }
        Require(Laid(0.6).Zip(Laid(0), (a, b) => Math.Abs(a - b)).Max() <= 2);
        // Clear glass is only darkened where white text needs it.
        Require(GlassLook.Cover(0.3, 1) == 0.08 && GlassLook.Cover(1, 1) is > 0.33 and <= 0.36 && GlassLook.Cover(1, 1.6) < 0.7);
        Require(new[] { 0, 0.2, 0.3, 0.5, 0.75 }.All(v => GlassLook.Panel(v).White == 0.41) && new[] { 0.7, 0.8, 0.9, 1 }.All(v => GlassLook.Panel(v).Seen(v) < 0.61));
        // With a contrast theme, white text reaches 4.5 : 1 on every place that is large enough to see.
        static double Contrast(double v) => 1.05 / (Math.Pow((v + 0.055) / 1.055, 2.4) + 0.05);
        for (var v = 0.05; v <= 1; v += 0.05)
        {
            Require(Contrast(v * (1 - GlassLook.FirmCover(v))) >= 4.5 || v < 0.1);
            Require(Contrast(GlassLook.Panel(v).Firmer(v).Seen(v)) >= 4.5 && GlassLook.Panel(v).Firmer(v).White >= GlassLook.Panel(v).White);
        }
        Require(GlassLook.FirmCover(0.3) == 0 && GlassLook.Panel(0.3).Firmer(0.3) == GlassLook.Panel(0.3));
        var spots = new byte[w * h * 4];
        foreach (var (x, y, side) in new[] { (40, 40, 1), (200, 100, 30) })
            for (var i = 0; i < side * side * 4; i++) spots[((y + i / 4 / side) * w + x + i / 4 % side) * 4 + i % 4] = 255;
        var night = new Scenery(spots, spots, w, h, 100, 0, 1);
        Require(night.Peak(100, 0, 300, 200, 12) > 0.99 && night.Peak(100, 0, 150, 90, 12) < 0.01 && night.Peak(5000, 5000, 10, 10, 12) == 0);
        var card = Liquid.Draw(new(green, green, w, h, 0, 0, 1), w, h, 0, 0, 1, new(50, 40, 200, 100), 20, null, 9, GlassLook.Card);
        Require(card[(90 * w + 150) * 4 + 1] == 0 && Math.Abs(card[(90 * w + 150) * 4 + 3] - 20) <= 1 && card[(90 * w + 55) * 4 + 3] == 255);
        // The parts of a bar fit together.
        var body = new Box(20, 40, 260, 80);
        var whole = Liquid.Draw(behind, w, h, 0, 0, 1, body, 24, null, 9, GlassLook.Bar);
        var part = Liquid.Draw(behind, 100, h, 200, 0, 1, new(-180, 40, 260, 80), 24, null, 9, GlassLook.Bar);
        for (var y = 0; y < h; y++)
            Require(whole.Skip((y * w + 200) * 4).Take(400).SequenceEqual(part.Skip(y * 400).Take(400)));
        Require(Liquid.Draw(null, 60, 40, 0, 0, 1, new(10, 10, 40, 20), 10, null, 9, look).Length == 60 * 40 * 4);
        Console.WriteLine("PASS glass");
    }

    private static void Icons()
    {
        // A window like the one of Windows 11: a light box with black around it, two icons, and the second is under the pointer.
        const int w = 114, h = 74;
        var all = new byte[w * h * 4];
        void Fill(int x, int y, int wide, int high, byte b, byte g, byte r)
        {
            for (var j = y; j < y + high; j++) for (var i = x; i < x + wide; i++) (all[(j * w + i) * 4], all[(j * w + i) * 4 + 1], all[(j * w + i) * 4 + 2]) = (b, g, r);
        }
        Require(TrayIcons.Read(all, w, h, 1) is null);
        Fill(13, 13, 88, 48, 249, 249, 249);
        Fill(13, 13, 3, 1, 90, 90, 90); // A round corner is no icon.
        Require(TrayIcons.Read(all, w, h, 1) is null);
        Fill(29, 29, 16, 16, 20, 20, 20); // A black one with a hole.
        Fill(34, 34, 6, 6, 249, 249, 249);
        Fill(59, 19, 36, 36, 236, 236, 236);
        Fill(69, 29, 16, 16, 0, 90, 220); // A colored one with white inside.
        Fill(74, 34, 6, 6, 255, 255, 255);
        var icons = TrayIcons.Read(all, w, h, 1)!;
        Require(icons is { X: 13, Y: 13, W: 88, H: 48, Columns: 2, Rows: 1 } && icons.Place(1, 0) == (44, 4) && icons.Has(0, 0) && icons.Has(1, 0));
        (int, int, int, int) At(int x, int y) { var i = ((y - 13) * 88 + x - 13) * 4; return (icons.Bits[i], icons.Bits[i + 1], icons.Bits[i + 2], icons.Bits[i + 3]); }
        Require(At(31, 31) == (255, 255, 255, 255) && At(36, 36).Item4 == 0 && At(13, 13).Item4 == 0 && At(61, 21).Item4 == 0);
        Require(At(71, 31) == (0, 90, 220, 255) && At(76, 36) == (255, 255, 255, 255));
        for (var i = 0; i < icons.Bits.Length; i += 4) Require(Math.Max(icons.Bits[i], Math.Max(icons.Bits[i + 1], icons.Bits[i + 2])) <= icons.Bits[i + 3]);
        Console.WriteLine("PASS hidden icons");
    }

    private static void Memory()
    {
        const ulong gb = 1073741824;
        Require(new MemoryLoad(16 * gb, 8 * gb, 10 * gb, 20 * gb, false).Pressure == Pressure.Normal);
        Require(new MemoryLoad(16 * gb, gb, 10 * gb, 20 * gb, false).Pressure == Pressure.Warning);
        Require(new MemoryLoad(16 * gb, 8 * gb, 10 * gb, 20 * gb, true).Pressure == Pressure.Critical);
        Require(new MemoryLoad(0, 0, 0, 0, null).Pressure == Pressure.Unavailable);
        Require(new MemoryLoad(16 * gb, 8 * gb, 10 * gb, 20 * gb, null).Details.Contains("8.0 / 16.0 GB"));
        Console.WriteLine("PASS memory status");
    }
}
