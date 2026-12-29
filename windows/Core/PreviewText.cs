using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeskKitty.Core;

public enum PreviewKind { Other, Picture, Pdf, Text, Code }

/// <summary>What the preview of a file can show, and the text at the start of a file.</summary>
public static class PreviewText
{
    private static readonly Dictionary<string, PreviewKind> Kinds = Known();

    private static Dictionary<string, PreviewKind> Known()
    {
        var all = new Dictionary<string, PreviewKind>(StringComparer.OrdinalIgnoreCase);
        void Add(PreviewKind kind, string endings) { foreach (var e in endings.Split(' ')) all["." + e] = kind; }
        Add(PreviewKind.Picture, "jpg jpeg jpe jfif png gif bmp dib tif tiff ico webp heic heif avif jxr wdp");
        Add(PreviewKind.Pdf, "pdf");
        Add(PreviewKind.Text, "txt text md markdown log csv tsv srt smi vtt rst nfo");
        Add(PreviewKind.Code, "json xml yml yaml toml ini cfg conf config env properties html htm css scss less svg js mjs cjs jsx ts tsx vue java kt kts py ipynb r c h cpp cc hpp cs csproj sln "
            + "xaml go rs rb php swift m sql sh bash zsh bat cmd ps1 psm1 lua pl dart scala tex bib gradle cmake gitignore gitattributes editorconfig diff patch v sv vhd asm s");
        return all;
    }

    public static PreviewKind KindOf(string path) => Kinds.TryGetValue(Path.GetExtension(path), out var kind) ? kind : PreviewKind.Other;

    /// <summary>The text in the bytes, or null when they are something else. Older Korean files are not in UTF-8.</summary>
    /// <param name="whole">The file has nothing after the bytes. Otherwise the last letter can be cut.</param>
    public static string? Read(byte[] bytes, bool whole)
    {
        string? text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) text = Encoding.Unicode.GetString(bytes, 2, (bytes.Length - 2) / 2 * 2);
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) text = Encoding.BigEndianUnicode.GetString(bytes, 2, (bytes.Length - 2) / 2 * 2);
        else if (Array.IndexOf(bytes, (byte)0) >= 0) return null;
        else
        {
            var from = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            text = Strict(new UTF8Encoding(false, true), bytes, from, whole ? 0 : 3) ?? Strict(Korean, bytes, from, whole ? 0 : 1);
        }
        return text?.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static Encoding? Korean
    {
        get
        {
            try { return Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException) { return null; }
        }
    }

    /// <param name="cut">How many bytes of a letter can be left at the end.</param>
    private static string? Strict(Encoding? how, byte[] bytes, int from, int cut)
    {
        for (var less = 0; how is not null && less <= cut && from + less <= bytes.Length; less++)
        {
            try { return how.GetString(bytes, from, bytes.Length - from - less); }
            catch (DecoderFallbackException) { }
        }
        return null;
    }

    /// <summary>The size of a picture in a room. It never becomes larger than it is.</summary>
    public static Extent Fit(double w, double h, Extent room)
    {
        var k = Math.Min(1, Math.Min(room.W / w, room.H / h));
        return new(w * k, h * k);
    }
}
