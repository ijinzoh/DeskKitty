using System.Collections.Generic;
using System.Text;

namespace DeskKitty.Core;

/// <summary>Takes Hangul apart into the letters that are typed for it, and knows where they are on a Korean keyboard.</summary>
public static class Hangul
{
    private const string First = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private const string Vowels = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    private const string Last = "\0ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
    private const string Pairs = "ㅘㅗㅏ ㅙㅗㅐ ㅚㅗㅣ ㅝㅜㅓ ㅞㅜㅔ ㅟㅜㅣ ㅢㅡㅣ ㄳㄱㅅ ㄵㄴㅈ ㄶㄴㅎ ㄺㄹㄱ ㄻㄹㅁ ㄼㄹㅂ ㄽㄹㅅ ㄾㄹㅌ ㄿㄹㅍ ㅀㄹㅎ ㅄㅂㅅ";
    /// <summary>The Hangul letter on every key from A to Z, and the ones with Shift that are different.</summary>
    private const string Keys = "ㅁㅠㅊㅇㄷㄹㅎㅗㅑㅓㅏㅣㅡㅜㅐㅔㅂㄱㄴㅅㅕㅍㅈㅌㅛㅋ", Shifted = "ㅃㅉㄸㄲㅆㅒㅖ", ShiftKeys = "qwertop";

    private static bool Whole(char c) => c is >= '가' and <= '힣';
    private static bool Letter(char c) => c is >= 'ㄱ' and <= 'ㅣ';
    public static bool Is(char c) => Whole(c) || Letter(c);

    /// <summary>The letters of a text in the order they are typed, each with the place of its character. Latin letters become small.</summary>
    public static List<(char Letter, int From)> Letters(string text)
    {
        var all = new List<(char, int)>(text.Length * 2);
        for (var i = 0; i < text.Length; i++)
        {
            void Add(char c)
            {
                var pair = Letter(c) ? Pairs.IndexOf(c) : -1;
                // Only the first of three letters is a pair.
                if (pair >= 0 && pair % 4 == 0)
                {
                    all.Add((Pairs[pair + 1], i));
                    all.Add((Pairs[pair + 2], i));
                }
                else all.Add((c, i));
            }
            if (!Whole(text[i]))
            {
                Add(char.ToLowerInvariant(text[i]));
                continue;
            }
            var code = text[i] - '가';
            Add(First[code / 588]);
            Add(Vowels[code % 588 / 28]);
            if (code % 28 > 0) Add(Last[code % 28]);
        }
        return all;
    }

    private static char? Pair(char a, char b)
    {
        for (var i = 0; i < Pairs.Length; i += 4) if (Pairs[i + 1] == a && Pairs[i + 2] == b) return Pairs[i];
        return null;
    }

    /// <summary>Puts single letters together, as a Korean keyboard does.</summary>
    public static string Compose(string letters)
    {
        var text = new StringBuilder();
        bool Vowel(int i) => i < letters.Length && Vowels.IndexOf(letters[i]) >= 0;
        bool Ends(int i) => i < letters.Length && Last.IndexOf(letters[i]) > 0 && !Vowel(i + 1);
        for (var i = 0; i < letters.Length;)
        {
            if (First.IndexOf(letters[i]) < 0 || !Vowel(i + 1))
            {
                text.Append(letters[i++]);
                continue;
            }
            var (first, vowel, last) = (letters[i], letters[i + 1], '\0');
            i += 2;
            if (Vowel(i) && Pair(vowel, letters[i]) is { } both)
            {
                vowel = both;
                i++;
            }
            if (Ends(i))
            {
                last = letters[i++];
                if (Ends(i) && Pair(last, letters[i]) is { } two)
                {
                    last = two;
                    i++;
                }
            }
            text.Append((char)('가' + (First.IndexOf(first) * 21 + Vowels.IndexOf(vowel)) * 28 + Last.IndexOf(last)));
        }
        return text.ToString();
    }

    /// <summary>What the same keys write after the 한/영 key, or null when that cannot be a word.</summary>
    public static string? Switched(string text)
    {
        var (hangul, latin) = (false, false);
        foreach (var c in text)
        {
            hangul |= Is(c);
            latin |= c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
        }
        if (hangul == latin) return null; // Nothing to change, or both were meant.
        var keys = new StringBuilder();
        if (hangul)
        {
            foreach (var (c, _) in Letters(text))
            {
                int key = Keys.IndexOf(c), shifted = Shifted.IndexOf(c);
                keys.Append(key >= 0 ? (char)('a' + key) : shifted >= 0 ? ShiftKeys[shifted] : c);
            }
            return keys.Length > 1 ? keys.ToString() : null;
        }
        foreach (var c in text)
        {
            var shifted = c is >= 'A' and <= 'Z' ? ShiftKeys.IndexOf(char.ToLowerInvariant(c)) : -1;
            keys.Append(shifted >= 0 ? Shifted[shifted] : c is >= 'a' and <= 'z' ? Keys[c - 'a'] : c is >= 'A' and <= 'Z' ? Keys[c - 'A'] : c);
        }
        var word = Compose(keys.ToString());
        // English words leave single letters behind. Only the last one can still be on its way.
        for (var i = 0; i < word.Length - 1; i++) if (Letter(word[i])) return null;
        return word.Length > 0 && Whole(word[0]) ? word : null;
    }

    /// <summary>The word with 로 or 으로.</summary>
    public static string Toward(string word, string quoted) =>
        quoted + (word.Length > 0 && Whole(word[^1]) && (word[^1] - '가') % 28 is not (0 or 8) ? "으로" : "로");
}
