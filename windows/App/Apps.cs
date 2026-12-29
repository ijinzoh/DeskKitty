using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DeskKitty.Core;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>Finds open windows, the applications they belong to and the installed applications.</summary>
internal static class Apps
{
    public const string Folder = @"shell:AppsFolder\";
    /// <summary>The taskbar and the Start menu name File Explorer by this instead of by its program.</summary>
    private const string ExplorerName = "Microsoft.Windows.Explorer";
    public static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    private static readonly Dictionary<nint, (uint Process, DockTarget App)> Known = [];
    private static readonly Dictionary<string, DockTarget> Targets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    // Windows

    /// <summary>The windows a taskbar would list, front to back.</summary>
    public static List<(nint Window, DockTarget App)> Open()
    {
        var found = new List<(nint, DockTarget)>();
        foreach (var h in Desk.Order())
            if (Listed(h) && Owner(h) is { } app) found.Add((h, app));
        foreach (var h in Known.Keys.Where(h => !Native.IsWindow(h)).ToList()) Known.Remove(h);
        return found;
    }

    private static bool Listed(nint h)
    {
        if (!Native.IsWindowVisible(h)) return false;
        const long appWindow = 0x40000;
        var style = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        if ((style & appWindow) == 0 && ((style & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0 || Native.GetWindow(h, 4) != 0)) return false;
        if (Native.GetWindowTextLengthW(h) == 0) return false;
        return !Cloaked(h);
    }

    /// <summary>Suspended Store apps and windows on other virtual desktops exist without being seen.</summary>
    public static bool Cloaked(nint h) => Native.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0;

    /// <summary>Whether a program is a part of Windows. When it does not tell, it is.</summary>
    public static bool OfWindows(uint id)
    {
        var process = Native.OpenProcess(0x1000, false, id);
        if (process == 0) return true;
        try
        {
            var text = new StringBuilder(1024);
            var length = (uint)text.Capacity;
            return !Native.QueryFullProcessImageNameW(process, 0, text, ref length)
                || text.ToString().StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase);
        }
        finally { Native.CloseHandle(process); }
    }

    private static DockTarget? Owner(nint h)
    {
        Native.GetWindowThreadProcessId(h, out var id);
        if (id == 0 || id == Environment.ProcessId) return null;
        if (Known.TryGetValue(h, out var known) && known.Process == id) return known.App;
        string? path = null, package = null;
        var process = Native.OpenProcess(0x1000, false, id); // Limited information also works for administrator programs.
        if (process == 0) return null;
        try
        {
            var text = new StringBuilder(1024);
            var length = (uint)text.Capacity;
            if (Native.QueryFullProcessImageNameW(process, 0, text, ref length)) path = text.ToString();
            length = (uint)text.Capacity;
            if (Native.GetApplicationUserModelId(process, ref length, text) == 0) package = text.ToString();
        }
        finally { Native.CloseHandle(process); }
        if (path is null) return null;
        // One system process draws the frames of all older Store apps.
        var frame = Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
        var iid = typeof(Native.IPropertyStore).GUID;
        if (Native.SHGetPropertyStoreForWindow(h, ref iid, out var store) == 0 && Identity(store) is { } own && own != ExplorerName) package = own;
        else if (frame) return null;
        if (path.Equals(Explorer, StringComparison.OrdinalIgnoreCase) && Class(h) != "CabinetWClass") return null;
        var app = new DockTarget(package, path);
        Known[h] = (id, app);
        return app;
    }

    /// <summary>The identity of a Store app. Other programs may set any text, which nothing can be started with.</summary>
    private static string? Identity(Native.IPropertyStore store)
    {
        try
        {
            var key = new Native.PROPERTYKEY { Id = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
            if (store.GetValue(ref key, out var value) != 0) return null;
            var text = value.vt == 31 ? Marshal.PtrToStringUni(value.pointer) : null;
            Native.PropVariantClear(ref value);
            return text == ExplorerName || text?.Contains('!') == true ? text : null;
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    public static string Class(nint h)
    {
        var name = new StringBuilder(128);
        Native.GetClassNameW(h, name, name.Capacity);
        return name.ToString();
    }

    public static string Title(nint h)
    {
        var text = new StringBuilder(256);
        Native.GetWindowTextW(h, text, text.Capacity);
        return text.ToString();
    }

    public static void Show(nint h)
    {
        if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
        if (!Native.SetForegroundWindow(h)) Native.SwitchToThisWindow(h, true);
    }

    // Items that can be kept in the Dock: a program, a shortcut or an entry of the applications folder.

    public static DockTarget Target(string item)
    {
        if (Targets.TryGetValue(item, out var known)) return known;
        DockTarget target;
        if (item.StartsWith(Folder, StringComparison.OrdinalIgnoreCase))
            target = item[Folder.Length..] == ExplorerName ? new(null, Explorer) : new(item.Contains('!') ? item[Folder.Length..] : null, null);
        else if (item.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) target = Shortcut(item);
        else target = new(null, item);
        return Targets[item] = target;
    }

    private static DockTarget Shortcut(string path)
    {
        var iid = typeof(Native.IPropertyStore).GUID;
        if (Native.SHGetPropertyStoreFromParsingName(path, 0, 0, ref iid, out var store) == 0 && Identity(store) is { } package)
            return package == ExplorerName ? new(null, Explorer) : new(package, null);
        var link = (Native.IShellLinkW)new Native.ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            StringBuilder exe = new(1024), arguments = new(2048);
            link.GetPath(exe, exe.Capacity, 0, 0);
            link.GetArguments(arguments, arguments.Capacity);
            return new(null, exe.Length > 0 ? exe.ToString() : null, DockTarget.Started(arguments.ToString()));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return new(null, null); }
        finally { Marshal.ReleaseComObject(link); }
    }

    /// <summary>Whether two items start the same application.</summary>
    public static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) || Target(a).Runs(Target(b));

    public static bool Exists(string item)
    {
        if (!item.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) return File.Exists(item);
        return Names.ContainsKey(item) || Label(item) is not null;
    }

    /// <summary>The name Windows shows for an item, or null when there is no such item.</summary>
    private static string? Label(string item)
    {
        var iid = typeof(Native.IShellItem).GUID;
        if (Native.SHCreateItemFromParsingName(item, 0, ref iid, out Native.IShellItem shown) != 0) return null;
        try { return shown.GetDisplayName(0, out var name) == 0 ? name : null; }
        finally { Marshal.ReleaseComObject(shown); }
    }

    public static string Name(string item)
    {
        if (Names.TryGetValue(item, out var known)) return known;
        string? name = null;
        if (item.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) name = Label(item);
        else if (item.Equals(Explorer, StringComparison.OrdinalIgnoreCase)) name = "파일 탐색기";
        else if (item.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try { name = FileVersionInfo.GetVersionInfo(item).FileDescription?.Trim(); }
            catch (IOException) { }
        }
        if (name is not { Length: > 0 }) name = Path.GetFileNameWithoutExtension(item);
        return Names[item] = name;
    }

    /// <summary>The logo a Store app has for the taskbar, or null for other programs.</summary>
    public static string? Logo(string item)
    {
        if (Target(item).Package is not { } package) return null;
        var iid = typeof(Native.IPropertyStore).GUID;
        if (Native.SHGetPropertyStoreFromParsingName(Folder + package, 0, 0, ref iid, out var store) != 0) return null;
        try
        {
            string? Text(string id, uint number)
            {
                var key = new Native.PROPERTYKEY { Id = new(id), Pid = number };
                if (store.GetValue(ref key, out var value) != 0) return null;
                var text = value.vt == 31 ? Marshal.PtrToStringUni(value.pointer) : null;
                Native.PropVariantClear(ref value);
                return text;
            }
            // Where the app is installed, and its small logo.
            if (Text("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 15) is not { Length: > 0 } home || Text("86D40B4D-9069-443C-819A-2A54090DCCEC", 2) is not { Length: > 0 } logo) return null;
            if (Path.GetDirectoryName(Path.GetFullPath(Path.Combine(home, logo))) is not { } folder || !Directory.Exists(folder)) return null;
            var files = FolderTree.Files(folder, "*", 2);
            return StoreLogo.Best(logo, files.Select(f => f.Substring(folder.Length).TrimStart('\\'))) is { } best ? Path.Combine(folder, best) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>What starts an application that is already open.</summary>
    public static string Item(DockTarget app) => app.Package is { } package ? Folder + package : app.Path!;

    /// <summary>
    /// What to keep in the Dock for an application. Updates can move a program to another folder,
    /// so its shortcut in the Start menu is better than its path.
    /// </summary>
    public static string Lasting(string item)
    {
        var target = Target(item);
        if (target.Package is { } package) return Folder + package;
        if (target.Path is null) return item;
        if (target.Path.Equals(Explorer, StringComparison.OrdinalIgnoreCase)) return Explorer;
        var links = Links().Where(l => Target(l).Runs(target)).ToList();
        var name = Path.GetFileNameWithoutExtension(item);
        return links.FirstOrDefault(l => Path.GetFileNameWithoutExtension(l).Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? (item.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? links.FirstOrDefault() : null) ?? item;
    }

    /// <summary>
    /// A shortcut on the desktop is often deleted once its application is in the Dock, so the Dock keeps a copy.
    /// Copies stay when the application leaves the Dock. They are tiny, and a name always means the same shortcut.
    /// </summary>
    public static string Own(string item)
    {
        if (!Loose(item)) return item;
        try
        {
            for (var i = 1; ; i++)
            {
                var folder = Path.Combine(Store.Folder, "Dock", i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var copy = Path.Combine(folder, Path.GetFileName(item));
                if (File.Exists(copy))
                {
                    if (File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(item))) return copy;
                    continue;
                }
                Directory.CreateDirectory(folder);
                File.Copy(item, copy);
                return copy;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return item; }
    }

    /// <summary>A shortcut on the desktop of this user or of everyone. A program itself cannot be copied.</summary>
    private static bool Loose(string item) =>
        !item.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) && !item.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && new[] { Shell.Desktop, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) }
            .Any(d => d.Length > 0 && item.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Links() =>
        new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Programs")).Where(Directory.Exists)
            .SelectMany(f => FolderTree.Files(f, "*.lnk", 16))
            .Where(f => !f.Contains("uninstall", StringComparison.OrdinalIgnoreCase) && !f.Contains("제거", StringComparison.Ordinal));

    /// <summary>Everything the Start menu lists, including Store apps.</summary>
    public static List<(string Name, string Item)> Installed()
    {
        var links = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var link in Links()) links.TryAdd(Path.GetFileNameWithoutExtension(link), link);
        var found = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (dynamic item in shell.NameSpace(Folder.TrimEnd('\\')).Items())
            {
                string name = item.Name, path = item.Path;
                // A shortcut tells which program it starts, which is needed to recognise its windows.
                found.TryAdd(name, !path.Contains('!') && links.TryGetValue(name, out var link) ? link : Folder + path);
            }
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            foreach (var (name, link) in links) found.TryAdd(name, link);
        }
        return [.. found.Select(p => (p.Key, p.Value)).OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>What the taskbar keeps, in the same order. Without anything there, a few programs that come with Windows.</summary>
    public static List<string> Standard()
    {
        var items = new List<string>();
        void Add(string item)
        {
            if (item.Length == 0 || !Exists(item)) return;
            var target = Target(item);
            if (!items.Any(i => i.Equals(item, StringComparison.OrdinalIgnoreCase) || Target(i).Runs(target))) items.Add(item);
        }
        foreach (var pin in Pinned()) Add(pin);
        if (items.Count > 0) return items;

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string Store(string package, string otherwise = "") =>
            Exists(Folder + package) ? Folder + package : otherwise;
        Add(Explorer);
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"));
        Add(Store("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", Path.Combine(windows, "notepad.exe")));
        Add(Store("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", Path.Combine(windows, @"System32\calc.exe")));
        Add(Store("Microsoft.Windows.Photos_8wekyb3d8bbwe!App"));
        Add(Store("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"));
        Add(Store("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"));
        Add(Store("windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"));
        return items;
    }

    /// <summary>The applications of the taskbar from left to right.</summary>
    public static List<string> Pinned()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
        if (key?.GetValue("Favorites") is byte[] list && TaskbarPins.Entries(list) is { } entries)
            return [.. entries.Select(Pin).OfType<string>()];
        // Shortcuts are also in a folder, but without their order and without Store apps.
        var kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        return Directory.Exists(kept) ? [.. Directory.EnumerateFiles(kept, "*.lnk").Order().Select(Lasting)] : [];
    }

    private static string? Pin(byte[] entry)
    {
        // The path of a shortcut or the identity of a Store app.
        if (Native.SHGetNameFromIDList(entry, 0x80028000, out var name) != 0 || name is not { Length: > 0 }) return null;
        if (Path.IsPathFullyQualified(name)) return File.Exists(name) ? Lasting(name) : null;
        return Folder + name[(name.LastIndexOf('\\') + 1)..];
    }
}
