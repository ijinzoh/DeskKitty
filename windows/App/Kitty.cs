using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>Owns the widgets. One timer refreshes them and the side Dock watches the screen edge.</summary>
internal sealed partial class Kitty
{
#if DESKKITTY_TESTS
    public static bool Testing => true;
#else
    public static bool Testing => false;
#endif

    private readonly Dictionary<Piece, WidgetWindow> windows = [];
    private readonly Dictionary<Piece, TerminalView> terminals = [];
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly SystemLoad load = new();
    private readonly TodoList todos = Store.Load<TodoList>("todo.json");
    private readonly TodoList daily = Store.Load<TodoList>("today.json");
    private readonly IconJournal journal = new(Store.At("icons.json"), FolderAccess.Shared);
    private readonly LayoutEditor editor;
    private readonly SearchKey searchKey;
    private readonly PreviewKeys previewKeys;
    private TodoWindow? todoWindow, dailyWindow;
    private Tray? tray;
    private DateTime scanDue, wallDue;
    private bool stopped;

    public ClockView Clock { get; } = new();
    public WeatherTile Weather { get; } = new();
    public CalendarTile Calendar { get; } = new();
    public TodoTile Todo { get; } = new();
    public GardenTile Garden { get; } = new();
    public MonitorTile Monitor { get; } = new();
    public FocusView Focus { get; } = new();
    public ShelfView Shelf { get; } = new();
    /// <summary>The first terminal always exists. The others exist while they are open.</summary>
    public TerminalView Terminal => terminals[Piece.Terminal];
    public IReadOnlyDictionary<Piece, TerminalView> Terminals => terminals;
    public SideDock Dock { get; }
    public MainDock MainDock { get; }
    public Online Online { get; } = new();
#if DESKKITTY_TESTS
    public PreviewKeys PreviewKeys => previewKeys;
#endif
    public LayoutEditor Editor => editor;
    public TodoList Todos => todos;
    public TodoList Daily => daily;
    public IconJournal Journal => journal;

    private static Settings S => Settings.Now;

    public Kitty()
    {
        foreach (var (key, view) in new (Piece, UIElement)[]
        {
            (Piece.Clock, Clock), (Piece.Weather, Weather), (Piece.Calendar, Calendar), (Piece.Reminders, Todo),
            (Piece.Shelf, Shelf), (Piece.Garden, Garden), (Piece.Monitor, Monitor), (Piece.Focus, Focus),
            (Piece.Today, board),
        }) windows[key] = new(key.Label(), view);
        CreateTerminal(Piece.Terminal);
        editor = new(this);
        Dock = new();
        searchKey = new(OpenSearch);
        MainDock = new() { Paused = () => editor.Active, Settled = CheckDisplays, OpenKitty = OpenMenu, KittyItems = Commands, KittyMenu = MenuItems };
        previewKeys = new(MainDock.Files);

        foreach (var tile in new Tile[] { Clock, Weather, Calendar, Todo, Today, Garden, Monitor, Focus }) tile.Menu = OpenMenu;
        Weather.Clicked = OpenWeather;
        Calendar.Clicked = OpenCalendar;
        Todo.Clicked = OpenTodos;
        WireToday();
        Garden.Clicked = () => Shell.Open("https://github.com/" + S.GitHubUser);
        Monitor.Clicked = () => Shell.Open(Path.Combine(Environment.SystemDirectory, "taskmgr.exe"));
        Focus.Finished = resting => { if ((S.Focus || Focus.Called) && S.FocusSound) Chime.Play(resting); };
        MainDock.TopBar.Panel.Timer = Focus;
        MainDock.TopBar.Panel.Captured = file => tray?.Tell("화면을 저장했습니다", "사진 폴더의 스크린샷에 있습니다. 누르면 열립니다.", () => Shell.Open(file));
        WireFolders();
        Online.Changed += ShowOnline;
        tick.Tick += (_, _) => Refresh();
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            CheckDisplays();
        };
    }

    public WidgetWindow Window(Piece key) => windows[key];
#if DESKKITTY_TESTS
    public ICollection<Piece> Windows => windows.Keys;
#endif
    public Extent ShelfSize => DefaultLayout.ShelfSize(S.ShelfPlace, Shelf.Entries.Count);
    public Arrangement Frames => new(windows.Select(p => new KeyValuePair<Piece, Box>(p.Key, terminals.TryGetValue(p.Key, out var t) ? t.Compact : p.Value.Frame)));

    public LayoutOptions Options => new()
    {
        Corner = S.Corner, ClockPercent = S.ClockPercent, Weather = S.Card(0), Calendar = S.Card(1), Reminders = S.Card(2),
        Shelf = S.ShelfPlace, Folders = Shelf.Entries.Count, Visible = [.. Pieces.All.Where(S.Shows)],
    };

    public void Start()
    {
        tray = new(OpenTray);
        // One cat is enough.
        void OneCat() { if (!stopped) tray?.Show(!MainDock.TopBar.On); }
        MainDock.TopBar.Switched = OneCat;
        Desk.Start();
        load.Sample();
        journal.Sync([], Shell.Desktop); // Undo hiding left by an unclean exit before applying settings.
        Apply();
        OneCat();
        tick.Start();
        SystemEvents.DisplaySettingsChanged += DisplaysMoved;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        AutoStart.Repair();
        if (S.Welcomed) return;
        S.Welcomed = true;
        Settings.Save();
        if (!S.BottomDock) tray.Welcome();
        else Later(() =>
        {
            if (Sheet.Offer("작업 표시줄 자리에 Dock을 놓았습니다",
                "앱은 아래의 Dock에, 와이파이와 소리, 배터리, 시계는 화면 맨 위에 있습니다. Dock 왼쪽 끝의 창문 모양을 누르면 시작 메뉴가, 화면 맨 위의 고양이를 누르면 DeskKitty 메뉴가 열립니다.\n\n"
                + "나중에 되돌리려면 Dock의 세로선을 우클릭하고 ‘Dock 끄기’를 누르세요.",
                "작업 표시줄로 되돌리기", "Dock 쓰기")) Change(() => S.BottomDock = false);
        });
    }

    public void Stop()
    {
        if (stopped) return;
        stopped = true;
        tick.Stop();
        editor.Revert();
        MainDock.Stop(); // First, because nothing else may keep the taskbar away.
        searchKey.Stop();
        previewKeys.Stop();
        foreach (var terminal in terminals.Values) terminal.Stop();
        journal.Sync([], Shell.Desktop);
        SystemEvents.DisplaySettingsChanged -= DisplaysMoved;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        Desk.Stop();
        tray?.Dispose();
    }

    // SystemEvents may arrive on another thread.
    private void DisplaysMoved(object? sender, EventArgs e) => Later(settle.Start);
    private void PowerChanged(object? sender, PowerModeChangedEventArgs e) => Later(settle.Start);
    private void PreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => Later(() =>
    {
        tray?.Recolor();
        if (Contrast.Look()) Walls.Moved();
        wallDue = default;
        settle.Start();
    });

    private static void Later(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    public void CheckDisplays()
    {
        if (!Displays.Refresh()) return;
        Dock.Hide();
        if (editor.Active) editor.End(false);
        editor.SelectDisplays();
        Apply();
    }

    private void Refresh()
    {
        previewKeys.Check();
        CheckDisplays();
        var now = DateTime.Now;
        Clock.Show(now, true);
        if (Calendar.Day != now.Date)
        {
            Calendar.Day = now.Date;
            Garden.Today = now.Date;
            foreach (var tile in new Tile[] { Calendar, Garden, Todo }) tile.InvalidateVisual();
            ShowDay(now.Date);
            todoWindow?.Reload();
            dailyWindow?.Reload();
        }
        ShowLoad();
        if (now >= scanDue && !editor.Active)
        {
            scanDue = now.AddSeconds(8);
            RefreshFolders(false);
        }
        Online.Refresh();
        Desk.Sync();
        if (now >= wallDue)
        {
            wallDue = now.AddSeconds(5);
            Walls.Look();
        }
    }

    private void ShowLoad()
    {
        if (!S.Monitor) return;
        load.Sample();
        Monitor.Load = load;
        Monitor.ToolTip = load.Memory is { } m ? m.Details + "\n\n클릭하면 작업 관리자를 엽니다." : null;
        Monitor.InvalidateVisual();
    }

    private void ShowOnline()
    {
        Weather.Weather = Online.Weather;
        Weather.ToolTip = Online.Weather is null ? null : Online.WeatherTip;
        Weather.InvalidateVisual();
        Garden.Garden = Online.Garden;
        Garden.Stale = Online.GardenStale;
        Garden.Account = S.GitHubUser;
        Garden.ToolTip = S.GitHubUser.Length == 0 ? null
            : $"@{S.GitHubUser} · " + (Online.Garden is { } g ? $"{g.Fetched:M월 d일 HH:mm} 업데이트" : "연결 중");
        Garden.InvalidateVisual();
    }

    /// <summary>Move one widget. Layout code only knows about boxes.</summary>
    public void Put(Piece key, Box box)
    {
        if (terminals.TryGetValue(key, out var terminal)) terminal.Place(box);
        else if (windows.TryGetValue(key, out var window)) window.Place(box); // A closed terminal has no window.
    }

    public void Apply()
    {
        if (editor.Active) return;
        LoadFolders();
        Clock.Opaque = S.Glass / 100.0;
        Clock.Show(DateTime.Now, false);
        Todo.List = todos;
        Todo.Mode = S.TodoMode;
        Todo.InvalidateVisual();
        Today.List = daily;
        board.Update();
        Shelf.Horizontal = DefaultLayout.Horizontal(S.ShelfPlace);
        Shelf.InvalidateVisual();
        SyncIcons();
        CreateTerminals();
        foreach (var (key, box) in editor.Resolve()) Put(key, box);
        ShowWidgets();
        Dock.Enable(S.Dock);
        MainDock.Apply();
        searchKey.Apply(S.Search);
        previewKeys.Apply(S.Preview);
        Desk.Sync();
    }

    public void CreateTerminals()
    {
        foreach (var key in Pieces.Terminals) if (S.Shows(key) && !terminals.ContainsKey(key)) CreateTerminal(key);
    }

    /// <summary>Show what is switched on and hide the rest. The places are not touched.</summary>
    public void ShowWidgets()
    {
        foreach (var (key, terminal) in terminals)
        {
            if (!S.Shows(key)) terminal.Collapse();
            terminal.SetPeers(S.TerminalWindows.Count > 1, TerminalsFull);
        }
        foreach (var (key, window) in windows) window.SetVisible(S.Shows(key));
        ShowLoad();
        ShowOnline();
        Online.Refresh();
    }

    private void Change(Action edit)
    {
        edit();
        Settings.Save();
        Apply();
    }

    // Terminals

    public static bool TerminalsFull => S.TerminalWindows.Count == Pieces.Terminals.Length;

    private void CreateTerminal(Piece key)
    {
        var view = new TerminalView(key.Label(), OpenMenu) { Adding = () => AddTerminal(key), Closing = () => CloseTerminal(key) };
        terminals[key] = view;
        windows[key] = view.Window;
    }

    /// <summary>Every window has its own folder, output and command. Switching the widget off keeps them all.</summary>
    public void AddTerminal(Piece? beside = null)
    {
        if (editor.Active) return;
        if (!S.Terminal)
        {
            Change(() => S.Terminal = true);
            return;
        }
        if (TerminalsFull) return;
        var key = Pieces.Terminals.First(k => !S.TerminalWindows.Contains(k));
        var source = beside ?? S.TerminalWindows[0];
        terminals[source].Collapse();
        editor.AddTerminal(key, source, () => S.TerminalWindows = [.. S.TerminalWindows, key]);
        Apply();
        terminals[key].Focus(true);
    }

    public void CloseTerminal(Piece key)
    {
        bool Can() => !editor.Active && S.TerminalWindows.Count > 1 && S.Shows(key);
        if (!Can()) return;
        if (!MayClose(key) || !Can()) return;
        editor.CloseTerminal(key, () => S.TerminalWindows = [.. S.TerminalWindows.Where(k => k != key)]);
        EndTerminal(key);
        Apply();
    }

    /// <summary>Ask before a running command is stopped.</summary>
    public bool MayClose(Piece key) => !terminals[key].Busy
        || Sheet.Confirm("실행 중인 명령이 있습니다", "이 터미널을 닫으면 명령을 중지합니다.", "중지하고 닫기", terminals[key].Window.Frame);

    public void EndTerminal(Piece key)
    {
        if (!terminals.TryGetValue(key, out var view)) return;
        view.Stop();
        terminals.Remove(key);
        windows.Remove(key);
        view.Window.Discard();
        if (key == Piece.Terminal) CreateTerminal(key); // The first one always exists.
    }

    // Cards

    private void OpenWeather()
    {
        if (City.Find(S.City) is null) Menus.Open([Menus.Title("날씨 지역"), .. Cities()]);
        else if (!(Shell.HasProtocol("bingweather") && Shell.Open("bingweather:"))) Shell.Open("https://open-meteo.com/");
    }

    private static void OpenCalendar()
    {
        if (Shell.HasProtocol("outlookcal") && Shell.Open("outlookcal:")) return;
        Shell.Open("ms-actioncenter:"); // The notification center includes the Windows calendar.
    }

    private void SaveTodos()
    {
        Store.Save("todo.json", todos);
        Todo.InvalidateVisual();
    }

    private void SaveToday()
    {
        Store.Save("today.json", daily);
        board.Update();
    }

    public void OpenTodos()
    {
        todoWindow ??= new(todos, false, SaveTodos, item =>
        {
            Transfer(item, todos, daily);
            item.Created = DateTime.Now; // It belongs to the day it joins the to-do list.
            SaveToday(); // The destination first, so that nothing is lost if saving is interrupted.
            SaveTodos();
            dailyWindow?.Reload();
        }, () => S.Today);
        todoWindow.Open(windows[Piece.Reminders].Frame);
    }

    public void OpenToday()
    {
        dailyWindow ??= new(daily, true, SaveToday, item =>
        {
            Transfer(item, daily, todos);
            SaveTodos();
            SaveToday();
            todoWindow?.Reload();
        }, () => S.Todo) { Returned = () => ShowDay(DateTime.Today) };
        dailyWindow.ShowDay(Today.Shown);
        dailyWindow.Open(windows[Piece.Today].Frame);
    }

    private static void Transfer(TodoItem item, TodoList from, TodoList to)
    {
        from.Items.Remove(item);
        item.Group = null;
        to.Items.Add(item);
    }

#if DESKKITTY_TESTS
    public TodoWindow? TodoWindow => todoWindow;
    public Tray? Tray => tray;
    public TodoWindow? DailyWindow => dailyWindow;
#endif

    // Menu

    public void OpenMenu() => Menus.OpenGlass(MenuItems());

    /// <summary>For the cat in the taskbar.</summary>
    public void OpenTray() => Menus.OpenTray(MenuItems());

    public IEnumerable<object?> MenuItems()
    {
        var visible = Pieces.All.Where(S.Shows).ToList();
        yield return Menus.Status("DeskKitty  ·  " + (editor.Active ? "배치 편집 중" : visible.Count == 0 ? "위젯 꺼짐" : $"위젯 {visible.Count}개"),
            editor.Active ? 0x0a84ff : visible.Count == 0 ? 0x8e8e93 : 0x34c759);
        yield return Menus.Line();
        foreach (var item in Commands()) yield return item;
    }

    /// <summary>The same three lines as on the Mac. The menu of the Windows button has them in a group.</summary>
    private IEnumerable<object?> Commands()
    {
        var visible = Pieces.All.Where(S.Shows).ToList();
        if (editor.Active)
        {
            yield return Menus.Item("편집 완료", () => editor.End(true), icon: Icon.Check);
            yield return Menus.Item("편집 취소", () => editor.End(false), icon: Icon.Cross);
            yield return Menus.Item("기본 배치 미리보기", editor.ResetPreview, icon: Icon.Widgets);
            yield return Menus.Group("앞으로 가져오기", Icon.Layers, visible.Select(k => (object)Menus.Item(k.Label(), () => editor.BringForward(k))));
            yield break;
        }
        yield return Menus.Item("위젯 편집…", editor.Begin, icon: Icon.Widgets);
        yield return Menus.Group("위젯 관리", Icon.Sliders, [
            .. Toggles(), Menus.Line(),
            Menus.Group("위젯 설정", Icon.Gear, OptionItems()),
            Menus.Group("크기와 배치", Icon.Expand, LayoutItems()),
            Menus.Group("보관함 관리", Icon.Folder, FolderItems()),
        ]);
        yield return Menus.Group("더 보기", Icon.Dots, MoreItems());
    }

    /// <summary>What is not a widget. Widgets are added and removed in the editor.</summary>
    private IEnumerable<object> Toggles()
    {
        MenuItem Toggle(string name, bool on, Action<bool> set) => Menus.Item(name, () => Change(() => set(!on)), on);
        yield return Menus.Item("Dock (작업 표시줄 대신)", ToggleDock, S.BottomDock);
        yield return Toggle("상단 바", MainDock.BarOn, v => MainDock.BarOn = v);
        yield return Toggle("왼쪽 보조 Dock", S.Dock, v => S.Dock = v);
        searchKey.Apply(S.Search); // The application that had the keys may be gone.
        yield return Toggle($"검색 ({(S.Search ? searchKey.Name ?? "단축키를 다른 앱이 쓰는 중" : "Alt + Space")})", S.Search, v => S.Search = v);
        yield return Toggle("파일 미리보기 (스페이스바)", S.Preview, v => S.Preview = v);
    }

    private void OpenSearch() => SearchWindow.Toggle(searchKey.Name);

    private void ToggleDock()
    {
        if (!S.BottomDock && !Sheet.Confirm("작업 표시줄 대신 Dock을 쓸까요?",
            "화면 아래의 작업 표시줄을 숨기고 그 자리에 Dock을 놓습니다. Dock을 끄거나 DeskKitty를 종료하면 작업 표시줄이 돌아옵니다.\n\n"
            + "작업 표시줄의 ∧ 안에 있는 앱은 Dock에 나오지 않습니다. 필요하면 Dock을 우클릭하고 ‘Windows 작업 표시줄 보이기’를 켜세요.",
            "Dock 켜기", danger: false)) return;
        Change(() => S.BottomDock = !S.BottomDock);
    }

    private IEnumerable<object> Cities()
    {
        void Pick(string name) => Change(() =>
        {
            S.City = name;
            Online.ResetWeather();
        });
        yield return Menus.Item("연결 안 함", () => Pick(""), S.City.Length == 0);
        foreach (var c in City.All) yield return Menus.Item(c.Name, () => Pick(c.Name), S.City == c.Name);
    }

    private IEnumerable<object> OptionItems()
    {
        yield return Menus.Group("날씨 지역", Cities());
        yield return Menus.Item(S.GitHubUser.Length == 0 ? "GitHub 사용자 이름…" : $"GitHub · @{S.GitHubUser}…", () => ChooseGitHub());
        yield return Menus.Group("일정 미리보기", TodoList.Modes.Select((name, i) => (object)Menus.Item(name, () => Change(() => S.TodoMode = i), S.TodoMode == i)));
        if (S.Today) yield return Menus.Item("To do list 분류 추가…", () =>
        {
            OpenToday();
            dailyWindow!.NewGroup();
        });
        yield return Menus.Item("포모도로 알림음", () =>
        {
            Change(() => S.FocusSound = !S.FocusSound);
            if (S.FocusSound) Chime.Play(true);
        }, S.FocusSound);
        yield return Menus.Line();
        yield return Menus.Item("새 터미널 창", () => AddTerminal(), enabled: !S.Terminal || !TerminalsFull);
        yield return Menus.Item("터미널 시작 폴더 선택…", () =>
        {
            var picker = new FolderDialog { Title = "터미널 시작 폴더", InitialDirectory = TerminalView.StartFolder };
            if (!Picker.Show(picker)) return;
            Change(() => S.TerminalHome = picker.FolderName);
            foreach (var terminal in terminals.Values) terminal.UseStartFolder();
        });
        yield return Menus.Item("터미널 시작 폴더를 홈으로", () =>
        {
            Change(() => S.TerminalHome = "");
            foreach (var terminal in terminals.Values) terminal.UseStartFolder();
        });
        yield return Menus.Line();
        if (S.BottomDock) yield return Menus.Group("Dock", MainDock.Options());
        yield return Menus.Item("보조 Dock에 앱 추가…", Dock.Choose);
        yield return Menus.Item("보조 Dock 기본값 복원", () => Dock.Keep(null));
        yield return Menus.Item("전체 화면에서도 보조 Dock 열기", () => Change(() => S.SideDockFullScreen = !S.SideDockFullScreen), S.SideDockFullScreen);
    }

    private IEnumerable<object> LayoutItems()
    {
        yield return Menus.Item("스마트 배치", () => editor.SetSmart(true), LayoutEditor.Smart);
        yield return Menus.Item("자유 배치", () => editor.SetSmart(false), !LayoutEditor.Smart);
        yield return Menus.Line();
        yield return Menus.Item("오른쪽 위에 모아 놓기", () => SetCorner(true), S.Corner);
        yield return Menus.Item("가운데에 놓기", () => SetCorner(false), !S.Corner);
        yield return Menus.Group("시계 크기", new[] { 60, 75, 88, 100, 115, 130, 150, 180 }.Select(n => (object)Menus.Item($"{n}%", () => Change(() =>
        {
            editor.Preset(Piece.Clock, new(Math.Ceiling(4.18 * n), Math.Ceiling(2.16 * n)));
            S.ClockPercent = n;
        }), S.ClockPercent == n)));
        string[] names = ["날씨", "달력", "일정"], sizes = ["작게", "중간", "크게"];
        yield return Menus.Group("위젯별 크기", names.Select((name, i) => (object)Menus.Group(name, CardSizes.Options[i].Select((size, n) =>
            (object)Menus.Item($"{sizes[n]}   {size.W} × {size.H}", () => Change(() =>
            {
                editor.Preset((Piece)(i + 1), size);
                S.CardSize[i] = n;
            }), S.CardSize[i] == n)))));
        yield return Menus.Group("시계 배경 불투명도", new[] { 10, 25, 40, 50, 65, 80, 100 }.Select(n => (object)Menus.Item($"{n}%", () => Change(() => S.Glass = n), S.Glass == n)));
        yield return Menus.Line();
        yield return Menus.Item("기본 위치로 되돌리기", () =>
        {
            editor.ResetAll();
            Apply();
        });
    }

    private void SetCorner(bool corner) => Change(() =>
    {
        S.Corner = corner;
        editor.ResetAll();
    });

    private IEnumerable<object> MoreItems()
    {
        if (S.Garden) yield return Menus.Item("GitHub 잔디 새로고침", () => Online.Refresh(true), icon: Icon.Refresh);
        yield return Menus.Item("날씨 제공 · Open-Meteo", () => Shell.Open("https://open-meteo.com/"), icon: Icon.CloudShape);
        yield return Menus.Item("새 버전 확인…", () => Shell.Open("https://github.com/ijinzoh/DeskKitty/releases"), icon: Icon.Get);
        yield return Menus.Line();
        yield return Menus.Item("버그 기록…", () =>
        {
            try { Shell.Open(BugNotes.Create()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Sheet.Notice("기록을 만들지 못했습니다", e.Message); }
        }, icon: Icon.Pencil);
        yield return Menus.Item("저장 폴더 열기", () => Shell.Open(Store.Folder), icon: Icon.Folder);
        yield return Menus.Line();
        yield return Menus.Item("Windows 시작 시 실행", () => AutoStart.On = !AutoStart.On, AutoStart.On);
        yield return Menus.Item("DeskKitty 종료", () => Application.Current.Shutdown(), icon: Icon.Power);
        yield return Menus.Line();
        yield return Menus.Title("버전 " + Program.Version);
    }

    /// <param name="then">Runs after a name was entered, in place of showing the widget here.</param>
    public void ChooseGitHub(Action? then = null)
    {
        var name = Sheet.Ask("GitHub 잔디", "공개 기여 기록을 불러올 사용자 이름만 입력하세요. 비워 두면 연결을 해제합니다.", S.GitHubUser,
            v => v.Length == 0 || Core.Garden.ValidLogin(v) ? null : "영문, 숫자, 하이픈만 사용해 주세요. 사용자 이름은 최대 39자입니다.");
        if (name is null) return;
        if (then is not null)
        {
            if (name.Length == 0) return;
            Online.SelectAccount(name);
            then();
            return;
        }
        Change(() =>
        {
            if (name != S.GitHubUser) Online.SelectAccount(name);
            S.Garden = name.Length > 0;
        });
    }
}
