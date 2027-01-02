#if NETFRAMEWORK
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DeskKitty.Core;

namespace System;

/// <summary>Parts of newer versions of .NET that the one inside Windows does not have.</summary>
public static class Compat
{
    extension(Math)
    {
        public static double Clamp(double v, double least, double most) => v < least ? least : v > most ? most : v;
        public static (double Sin, double Cos) SinCos(double v) => (Math.Sin(v), Math.Cos(v));
        public static int Clamp(int v, int least, int most) => v < least ? least : v > most ? most : v;
    }

    extension(string)
    {
        public static string Join(char between, IEnumerable<string> parts) => string.Join(between.ToString(), parts);
    }

    extension(double)
    {
        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    extension(char)
    {
        public static bool IsAsciiLetterOrDigit(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
        public static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
    }

    extension(Enum)
    {
        public static T[] GetValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));
    }

    extension(File)
    {
        public static void Move(string from, string to, bool replace)
        {
            if (replace && File.Exists(to)) File.Replace(from, to, null);
            else File.Move(from, to);
        }
    }

    extension(Stopwatch)
    {
        public static TimeSpan GetElapsedTime(long from) => TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - from) / (double)Stopwatch.Frequency);
    }

    extension(Path)
    {
        public static bool IsPathFullyQualified(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length > 2 && path[1] == ':' && path[2] is '\\' or '/');
        public static string TrimEndingDirectorySeparator(string path) =>
            path.Length > (Path.GetPathRoot(path)?.Length ?? 0) ? path.TrimEnd('\\', '/') : path;
    }

    private static readonly int Own = Id();
    private static int Id() { using var me = Process.GetCurrentProcess(); return me.Id; }

    extension(Environment)
    {
        public static string ProcessPath => System.Reflection.Assembly.GetEntryAssembly()!.Location;
        public static int ProcessId => Own;
    }

    extension(Process)
    {
        public static Process? Start(string program, IEnumerable<string> arguments) =>
            Process.Start(new ProcessStartInfo(program, CommandLine.Join(arguments)) { UseShellExecute = false });
    }

    public static bool TryAdd<TKey, TValue>(this Dictionary<TKey, TValue> all, TKey key, TValue value)
    {
        if (all.ContainsKey(key)) return false;
        all.Add(key, value);
        return true;
    }

    public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;
    public static bool EndsWith(this string s, char c) => s.Length > 0 && s[^1] == c;
    public static bool Contains(this string s, char c) => s.IndexOf(c) >= 0;
    public static bool Contains(this string s, string part, StringComparison how) => s.IndexOf(part, how) >= 0;
    public static string[] Split(this string s, char c, StringSplitOptions options = StringSplitOptions.None) => s.Split([c], options);
    public static string[] Split(this string s, char c, int count) => s.Split([c], count);

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value) => (key, value) = (pair.Key, pair.Value);
    public static TValue? GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> all, TKey key) => all.TryGetValue(key, out var v) ? v : default;
    public static TValue GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> all, TKey key, TValue other) => all.TryGetValue(key, out var v) ? v : other;
    public static IEnumerable<T> Order<T>(this IEnumerable<T> all, IComparer<T>? how = null) => all.OrderBy(v => v, how);
    public static T FirstOrDefault<T>(this IEnumerable<T> all, Func<T, bool> fits, T other) => all.Where(fits).DefaultIfEmpty(other).First();
    public static IEnumerable<T> TakeLast<T>(this ICollection<T> all, int count) => all.Skip(all.Count - count);

    /// <summary>Ends a program and everything it has started.</summary>
    public static void KillAll(this Process program)
    {
        if (program.HasExited) return;
        using var end = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/PID {program.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true });
    }
}
#endif
