using System.Text;
using System.Text.RegularExpressions;

namespace Booth.Core.Music;

/// Languages Booth writes and counts words in. Urdu and Hindi are in Roman letters ("dil", "zindagi").
public enum LyricLanguage { English, Urdu, Hindi }

public static class LyricLanguageInfo
{
    public static string Title(this LyricLanguage l) => l switch
    {
        LyricLanguage.Urdu => "Urdu (Roman)",
        LyricLanguage.Hindi => "Hindi (Roman)",
        _ => "English",
    };
}

/// Counts the syllables a singer needs for a line. Language models miscount them, so Booth checks every line itself.
public static partial class Syllables
{
    public static int Count(string line, LyricLanguage language = LyricLanguage.English)
    {
        // "(oh)" is sung; "[Chorus]" isn't.
        var text = Brackets().Replace(Plain(line), " ");
        var n = 0;
        foreach (Match m in Word().Matches(text))
            n += language == LyricLanguage.English ? English(m.Value) : Roman(m.Value);
        return n;
    }

    /// Lower case, straight apostrophes, no accents ("café" and "ā" count like their plain letters).
    static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Replace('’', '\'').Replace('‘', '\'').Normalize(NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex Brackets();
    [GeneratedRegex(@"[a-z]+(?:'[a-z]+)*|\d")] private static partial Regex Word();

    // ---------- English ----------

    static int English(string word)
    {
        if (EnglishSyllables.Irregular.TryGetValue(word, out var known)) return known;
        if (word.Length == 1 && char.IsDigit(word[0])) return word == "7" ? 2 : 1;

        var cut = word.IndexOf('\'');
        if (cut > 0)
        {
            var end = word[(cut + 1)..];
            if (end == "t" && word[cut - 1] == 'n') return English(word[..(cut - 1)]) + (cut >= 2 && "dsv".Contains(word[cut - 2]) ? 1 : 0);
            var stem = word[..cut];
            var vowelEnd = "aeiouy".Contains(stem[^1]);
            return English(stem) + end switch
            {
                "s" => Hiss().IsMatch(stem) ? 1 : 0,
                "d" => stem[^1] is 't' or 'd' ? 1 : 0,
                "ll" or "ve" => vowelEnd ? 0 : 1,
                _ => 0,
            };
        }

        var n = Vowels().Matches(word).Count;
        if (SilentEnd().IsMatch(word)) n--;
        if (SilentMiddle().IsMatch(word)) n--;
        n += Split().Matches(word).Count;
        if (word.EndsWith("sm")) n++;
        return Math.Max(1, n);
    }

    [GeneratedRegex(@"[aeiouy]+")] private static partial Regex Vowels();
    /// "love", "loves", "loved", but not "little", "dances" or "wanted".
    [GeneratedRegex(@"([^aeiouylr]|[aeiouy][lr]|r[lr])e$|[^aeiouycgszxhl]es$|[aeiou]les$|[^aeiouytdl]ed$|[aeioul]led$")]
    private static partial Regex SilentEnd();
    /// The silent e inside "lonely", "careful", "something".
    [GeneratedRegex(@"[aeiouy][^aeiouy]e(ly|ful|less|ness|ment|thing|times|where|body|one)")] private static partial Regex SilentMiddle();
    /// Two vowels side by side that are sung apart: "go-ing", "li-on", "qui-et", "cre-ate".
    [GeneratedRegex(@"[aeiouy](?=ing)|(?<![tscgx])i(?=[ao])|i(?=et|um|us$)|(?<![q])u(?=al|ou|at)|e(?=ate|o[^u])")] private static partial Regex Split();
    [GeneratedRegex(@"(s|z|x|ch|sh|ce|ge|se|ze)$")] private static partial Regex Hiss();

    // ---------- Urdu and Hindi in Roman letters ----------

    /// Every written vowel sound is sung, also at the end ("me-re", "di-l", "zin-da-gi").
    static int Roman(string word)
    {
        word = word.Replace("'", "");
        var n = 0;
        for (var i = 0; i < word.Length;)
        {
            var c = word[i];
            if (c == 'y')
            {
                // A glide before a vowel ("kya", "yaad"), a vowel only when it stands alone ("my").
                var beforeVowel = i + 1 < word.Length && IsVowel(word[i + 1]);
                var afterVowel = i > 0 && IsVowel(word[i - 1]);
                if (!beforeVowel && !afterVowel) n++;
                i++;
                continue;
            }
            if (!IsVowel(c)) { i++; continue; }
            n++;
            i += Pair(word, i, sungBefore: n > 1) ? 2 : 1;
        }
        return Math.Max(1, n);
    }

    static bool IsVowel(char c) => "aeiou".Contains(c);

    /// True when the two letters at i are one sound: "aa", "ee", "oo", "ai", "au", "ei", "ou".
    static bool Pair(string w, int i, bool sungBefore)
    {
        if (i + 1 >= w.Length) return false;
        var two = w.Substring(i, 2);
        if (two is "aa" or "ee" or "oo" or "ii" or "uu" or "au" or "ou" or "ei") return true;
        if (two == "ae") return w.Length == 2;                       // "ae dil"; but "ja-e-ga"
        if (two != "ai") return false;                               // "ko-i", "hu-a", "ja-o"
        if (i + 2 == w.Length) return !sungBefore;                   // "hai"; but "tan-ha-i"
        return w[i + 2] != 'y';                                      // "main"; but "ja-i-ye"
    }
}
