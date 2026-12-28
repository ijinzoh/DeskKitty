using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DeskKitty.Core;

public sealed class JsonException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>This property is not saved, or only while it has a value.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UnsavedAttribute : Attribute
{
    public bool OnlyNull { get; set; }
}

/// <summary>
/// Reads and writes the files of DeskKitty. The usual library is larger than all of DeskKitty.
/// The files are the same as the ones that earlier versions wrote with it.
/// </summary>
public static class Json
{
    // Reading. Objects are dictionaries, arrays are lists and numbers stay text until their type is known.

    private sealed record Number(string Text);

    public static T? Read<T>(string text)
    {
        var value = Parse(text);
        try { return (T?)Make(value, typeof(T)); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException or TargetInvocationException)
        {
            throw new JsonException("A value has the wrong type.", e);
        }
    }

    public static object? Parse(string text)
    {
        var at = 0;
        var value = Value(text, ref at, 0);
        Space(text, ref at);
        return at == text.Length ? value : throw Wrong(at);
    }

    /// <summary>A number inside objects and arrays, or null when it is not there.</summary>
    public static double? Find(object? value, params object[] path)
    {
        foreach (var step in path)
            value = step is string name ? (value as Dictionary<string, object?>)?.GetValueOrDefault(name)
                : value is List<object?> list && (int)step < list.Count ? list[(int)step] : null;
        return value is Number n ? double.Parse(n.Text, NumberStyles.Float, CultureInfo.InvariantCulture) : null;
    }

    private static JsonException Wrong(int at) => new($"Unexpected text at {at}.");

    private static void Space(string s, ref int at)
    {
        while (at < s.Length && s[at] is ' ' or '\n' or '\r' or '\t') at++;
    }

    private static bool Take(string s, ref int at, char c)
    {
        Space(s, ref at);
        if (at >= s.Length || s[at] != c) return false;
        at++;
        return true;
    }

    private static object? Value(string s, ref int at, int depth)
    {
        if (depth > 64) throw Wrong(at);
        Space(s, ref at);
        if (at >= s.Length) throw Wrong(at);
        if (s[at] == '"') return Text(s, ref at);
        if (Take(s, ref at, '{'))
        {
            var all = new Dictionary<string, object?>();
            if (Take(s, ref at, '}')) return all;
            do
            {
                Space(s, ref at);
                if (at >= s.Length || s[at] != '"') throw Wrong(at);
                var name = Text(s, ref at);
                if (!Take(s, ref at, ':')) throw Wrong(at);
                all[name] = Value(s, ref at, depth + 1);
            }
            while (Take(s, ref at, ','));
            return Take(s, ref at, '}') ? all : throw Wrong(at);
        }
        if (Take(s, ref at, '['))
        {
            var all = new List<object?>();
            if (Take(s, ref at, ']')) return all;
            do all.Add(Value(s, ref at, depth + 1)); while (Take(s, ref at, ','));
            return Take(s, ref at, ']') ? all : throw Wrong(at);
        }
        var from = at;
        while (at < s.Length && (char.IsLetterOrDigit(s[at]) || s[at] is '-' or '+' or '.')) at++;
        var word = s.Substring(from, at - from);
        return word switch
        {
            "null" => null,
            "true" => true,
            "false" => false,
            _ when word.Length > 0 && (word[0] == '-' || word[0] is >= '0' and <= '9')
                && double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => new Number(word),
            _ => throw Wrong(from),
        };
    }

    private static string Text(string s, ref int at)
    {
        var text = new StringBuilder();
        for (at++; at < s.Length; at++)
        {
            var c = s[at];
            if (c == '"')
            {
                at++;
                return text.ToString();
            }
            if (c < ' ') throw Wrong(at);
            if (c != '\\')
            {
                text.Append(c);
                continue;
            }
            if (++at >= s.Length) break;
            switch (s[at])
            {
                case 'n': text.Append('\n'); break;
                case 'r': text.Append('\r'); break;
                case 't': text.Append('\t'); break;
                case 'b': text.Append('\b'); break;
                case 'f': text.Append('\f'); break;
                case '"' or '\\' or '/': text.Append(s[at]); break;
                case 'u' when at + 4 < s.Length && int.TryParse(s.Substring(at + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                    text.Append((char)code);
                    at += 4;
                    break;
                default: throw Wrong(at);
            }
        }
        throw Wrong(at);
    }

    // Types

    private static PropertyInfo[] Properties(Type type) => [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetMethod is { IsPublic: true } && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0
            && p.GetCustomAttribute<UnsavedAttribute>() is null or { OnlyNull: true })];

    private static object? Make(object? value, Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return value is null ? null : Make(value, inner);
        if (value is null) return type.IsValueType ? throw new FormatException() : null;
        if (type == typeof(string)) return (string)value;
        if (type == typeof(bool)) return (bool)value;
        if (type == typeof(Guid)) return Guid.ParseExact((string)value, "D");
        if (type == typeof(DateTime)) return DateTime.Parse((string)value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (type == typeof(double)) return double.Parse(((Number)value).Text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (type == typeof(int)) return int.Parse(((Number)value).Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (type == typeof(long)) return long.Parse(((Number)value).Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (type.IsEnum) return Enum.ToObject(type, (int)Make(value, typeof(int))!);
        if (type.IsArray)
        {
            var from = (List<object?>)value;
            var to = Array.CreateInstance(type.GetElementType()!, from.Count);
            for (var i = 0; i < from.Count; i++) to.SetValue(Make(from[i], type.GetElementType()!), i);
            return to;
        }
        if (typeof(IDictionary).IsAssignableFrom(type))
        {
            var kinds = Generic(type, typeof(Dictionary<,>));
            var to = (IDictionary)Activator.CreateInstance(type)!;
            foreach (var pair in (Dictionary<string, object?>)value)
                to[kinds[0].IsEnum ? Enum.Parse(kinds[0], pair.Key) : pair.Key] = Make(pair.Value, kinds[1]);
            return to;
        }
        if (typeof(IList).IsAssignableFrom(type))
        {
            var kind = Generic(type, typeof(List<>))[0];
            var to = (IList)Activator.CreateInstance(type)!;
            foreach (var one in (List<object?>)value) to.Add(Make(one, kind));
            return to;
        }
        var parts = (Dictionary<string, object?>)value;
        var properties = Properties(type);
        // Records are made with all of their values. Other types start with the values of a new one.
        var maker = type.GetConstructors().Where(c => c.GetParameters() is { Length: > 0 } all && Array.TrueForAll(all, a => Array.Exists(properties, p => p.Name == a.Name)))
            .OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        if (maker is null || (!type.IsValueType && type.GetConstructor(Type.EmptyTypes) is not null))
        {
            var made = Activator.CreateInstance(type);
            foreach (var p in properties) if (parts.TryGetValue(p.Name, out var part)) p.SetValue(made, Make(part, p.PropertyType));
            return made;
        }
        return maker.Invoke([.. maker.GetParameters().Select(a => parts.TryGetValue(a.Name!, out var part) ? Make(part, a.ParameterType)
            : a.ParameterType.IsValueType ? Activator.CreateInstance(a.ParameterType) : null)]);
    }

    private static Type[] Generic(Type? type, Type of)
    {
        while (type is not null && !(type.IsGenericType && type.GetGenericTypeDefinition() == of)) type = type.BaseType;
        return type?.GetGenericArguments() ?? throw new ArgumentException("This type cannot be saved.");
    }

    // Writing

    public static string Write(object? value, bool lines = false)
    {
        var text = new StringBuilder();
        Write(text, value, lines ? 0 : -1);
        return text.ToString();
    }

    private static void Write(StringBuilder to, object? value, int depth)
    {
        switch (value)
        {
            case null: to.Append("null"); break;
            case bool b: to.Append(b ? "true" : "false"); break;
            case string s: Quote(to, s); break;
            case Guid id: Quote(to, id.ToString("D")); break;
            case DateTime d: Quote(to, d.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture)); break;
            case double d: to.Append(Exact(d)); break;
            case int or long: to.Append(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)); break;
            case Enum: to.Append(Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); break;
            case IDictionary all:
                List<(string, object?)> pairs = [];
                foreach (DictionaryEntry pair in all) pairs.Add((pair.Key.ToString()!, pair.Value));
                Members(to, pairs, depth);
                break;
            case IEnumerable all:
                var first = true;
                to.Append('[');
                foreach (var one in all)
                {
                    if (!first) to.Append(',');
                    first = false;
                    Line(to, depth, 1);
                    Write(to, one, depth < 0 ? -1 : depth + 1);
                }
                if (!first) Line(to, depth, 0);
                to.Append(']');
                break;
            default:
                Members(to, [.. Properties(value.GetType()).Select(p => (p.Name, Value: p.GetValue(value), Skip: p.GetCustomAttribute<UnsavedAttribute>() is not null))
                    .Where(p => p.Value is not null || !p.Skip).Select(p => (p.Name, p.Value))], depth);
                break;
        }
    }

    private static void Members(StringBuilder to, List<(string Name, object? Value)> all, int depth)
    {
        to.Append('{');
        for (var i = 0; i < all.Count; i++)
        {
            if (i > 0) to.Append(',');
            Line(to, depth, 1);
            Quote(to, all[i].Name);
            to.Append(depth < 0 ? ":" : ": ");
            Write(to, all[i].Value, depth < 0 ? -1 : depth + 1);
        }
        if (all.Count > 0) Line(to, depth, 0);
        to.Append('}');
    }

    private static void Line(StringBuilder to, int depth, int more)
    {
        if (depth >= 0) to.Append("\r\n").Append(' ', 2 * (depth + more));
    }

    /// <summary>The shortest text that is read as the same number.</summary>
    private static string Exact(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException("This number cannot be saved.");
        foreach (var digits in new[] { "G15", "G16" })
            if (value.ToString(digits, CultureInfo.InvariantCulture) is var text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var same) && same == value) return text;
        return value.ToString("G17", CultureInfo.InvariantCulture);
    }

    private static void Quote(StringBuilder to, string s)
    {
        to.Append('"');
        foreach (var c in s)
            if (c is '"' or '\\') to.Append('\\').Append(c);
            else if (c < ' ') to.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else to.Append(c);
        to.Append('"');
    }
}
