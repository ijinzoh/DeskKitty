using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>Everything the app stores lives in one folder under the user's local app data.</summary>
internal static class Store
{
    public static string Folder { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskKitty");

    public static void UseFolder(string folder) => Folder = folder;
    public static string At(string name) => Path.Combine(Folder, name);

    public static T Load<T>(string name) where T : class, new()
    {
        var path = At(name);
        try
        {
            if (File.Exists(path)) return Json.Read<T>(File.ReadAllText(path)) ?? new();
        }
        catch (JsonException)
        {
            // Keep the unreadable file for recovery instead of overwriting it.
            try { File.Move(path, path + ".broken", true); } catch (IOException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new();
    }

    public static bool Save<T>(string name, T value)
    {
        try
        {
            AtomicFile.Write(At(name), Json.Write(value, true));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Delete(string name)
    {
        try { File.Delete(At(name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class PinnedFolder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Path { get; set; } = "";
    /// <summary>Volume and file ID. Null on network drives that do not provide one.</summary>
    public string? Identity { get; set; }
}

internal sealed class Settings
{
    public bool Clock { get; set; } = true;
    public bool Weather { get; set; } = true;
    public bool Calendar { get; set; } = true;
    public bool Todo { get; set; } = true;
    public bool Today { get; set; }
    /// <summary>The first preview had one switch for these three. Read once, never written again.</summary>
    [Unsaved(OnlyNull = true)]
    public bool? Cards { get; set; }
    public bool Garden { get; set; }
    public bool Monitor { get; set; } = true;
    public bool Terminal { get; set; }
    /// <summary>The open terminals. They stay open while the widget is switched off.</summary>
    public List<Piece> TerminalWindows { get; set; } = [Piece.Terminal];
    public bool Focus { get; set; } = true;
    public bool Shelf { get; set; } = true;
    public bool Dock { get; set; } = true;
    /// <summary>The side Dock also opens over a window that fills the screen. In games it would come whenever the pointer is at the left edge.</summary>
    public bool SideDockFullScreen { get; set; }
    /// <summary>The Dock at the bottom that takes the place of the taskbar. Off until the user turns it on.</summary>
    public bool BottomDock { get; set; }
    public bool DockAutoHide { get; set; }
    /// <summary>A maximized window gets the whole height and the Dock goes away, as with the green button on a Mac.</summary>
    public bool DockYield { get; set; } = true;
    /// <summary>The pointer that stays at the lower edge also brings the Dock over a window that fills the screen, as on a Mac.</summary>
    public bool DockFullScreen { get; set; } = true;
    public bool DockGrow { get; set; } = true;
    public bool DockTaskbar { get; set; }
    public bool DockDownloads { get; set; }
    /// <summary>The downloads were put in the Dock once. Up to preview 20 they were off, and few people found them.</summary>
    public bool OfferedDownloads { get; set; }
    /// <summary>The clock, network and sound in the corner of the screen.</summary>
    public bool DockClock { get; set; }
    /// <summary>The bar at the top of the screen with the application in front, the status and the clock. For the Dock in the place of the taskbar.</summary>
    public bool TopBar { get; set; } = true;
    /// <summary>A maximized window also gets the place of the top bar, which comes when the pointer stays at the upper edge.</summary>
    public bool TopBarYield { get; set; } = true;
    /// <summary>The same bar while the taskbar is shown. Off until the user turns it on, because the taskbar has most of it.</summary>
    public bool TopBarAlone { get; set; }
    /// <summary>The Dock has a Recycle Bin, so the one on the desktop is put away.</summary>
    public bool HideBin { get; set; } = true;
    public int DockSize { get; set; } = 100;
    /// <summary>The search window that opens with Alt + Space.</summary>
    public bool Search { get; set; } = true;
    /// <summary>The space bar shows what is in a selected file.</summary>
    public bool Preview { get; set; } = true;
    /// <summary>Null until the user changes the applications.</summary>
    public List<string>? DockItems { get; set; }

    public bool Corner { get; set; } = true;
    public int ClockPercent { get; set; } = 115;
    public int Glass { get; set; } = 65;
    public int[] CardSize { get; set; } = [0, 0, 2];
    public ShelfPlace ShelfPlace { get; set; }
    public bool HideOriginals { get; set; }
    /// <summary>Whether to hide them was asked when the first folder came from the desktop.</summary>
    public bool AskedOriginals { get; set; }
    public int TodoMode { get; set; } = TodoList.Automatic;
    public bool FocusSound { get; set; } = true;
    public bool FreePlacement { get; set; }
    public bool Welcomed { get; set; }

    // Opt-in network settings. Neither service is contacted on first launch.
    public string GitHubUser { get; set; } = "";
    public string City { get; set; } = "";
    public string TerminalHome { get; set; } = "";
    public List<string>? DockApps { get; set; }
    public List<PinnedFolder> Folders { get; set; } = [];
    public ScreenProfiles Profiles { get; set; } = new();

    public static Settings Now { get; private set; } = new();
    public static void Load()
    {
        var first = !File.Exists(Store.At("settings.json"));
        Now = Store.Load<Settings>("settings.json");
        // Only a new installation starts with the Dock. An update never takes the taskbar of someone away.
        if (first) (Now.BottomDock, Now.Dock) = (true, false);
        if (!Now.OfferedDownloads) Now.DockDownloads = Now.OfferedDownloads = true;
        if (Now.Cards == false) Now.Weather = Now.Calendar = Now.Todo = false;
        Now.Cards = null;
        if (Now.CardSize is not { Length: 3 }) Now.CardSize = [0, 0, 2];
        if (!Core.Garden.ValidLogin(Now.GitHubUser)) Now.GitHubUser = "";
        Now.Folders ??= [];
        Now.Profiles ??= new();
        Now.TerminalWindows = [.. Pieces.Terminals.Where(k => Now.TerminalWindows?.Contains(k) == true)];
        if (Now.TerminalWindows.Count == 0) Now.TerminalWindows = [Piece.Terminal];
        Now.ClockPercent = Math.Clamp(Now.ClockPercent, 40, 250);
        Now.DockSize = Math.Clamp(Now.DockSize, 60, 100);
        Now.Glass = Math.Clamp(Now.Glass, 5, 100);
        Now.TodoMode = Math.Clamp(Now.TodoMode, 0, TodoList.Automatic);
    }

    public static void Save() => Store.Save("settings.json", Now);

    public Extent Card(int i) => CardSizes.Options[i][Math.Clamp(CardSize[i], 0, 2)];

    public bool Shows(Piece piece) => piece switch
    {
        Piece.Clock => Clock,
        Piece.Weather => Weather,
        Piece.Calendar => Calendar,
        Piece.Reminders => Todo,
        Piece.Today => Today,
        Piece.Garden => Garden,
        Piece.Monitor => Monitor,
        Piece.Terminal or Piece.Terminal2 or Piece.Terminal3 or Piece.Terminal4 => Terminal && TerminalWindows.Contains(piece),
        Piece.Focus => Focus,
        _ => Shelf,
    };

    /// <summary>All terminals share one switch.</summary>
    public void Show(Piece piece, bool on)
    {
        switch (piece)
        {
            case Piece.Clock: Clock = on; break;
            case Piece.Weather: Weather = on; break;
            case Piece.Calendar: Calendar = on; break;
            case Piece.Reminders: Todo = on; break;
            case Piece.Today: Today = on; break;
            case Piece.Garden: Garden = on; break;
            case Piece.Monitor: Monitor = on; break;
            case Piece.Focus: Focus = on; break;
            case Piece.Shelf: Shelf = on; break;
            default: Terminal = on; break;
        }
    }
}
