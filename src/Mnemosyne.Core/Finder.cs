using System.Globalization;
using System.Text;

namespace Mnemosyne.Core;

/// <summary>Finds commands by what someone types: parts of the name, other words for the same thing, and small typing mistakes.</summary>
public static class Finder
{
    /// <summary>How well something fits what was typed. 0 means not at all.</summary>
    /// <param name="typed">What was typed. Every word of it has to fit somewhere.</param>
    /// <param name="name">The name of the command.</param>
    /// <param name="also">Other words for it, and the menu it is in.</param>
    public static int Score(string typed, string name, string also = "")
    {
        var words = Split(typed);
        if (words.Length == 0) return 0;
        string[] names = Split(name), others = Split(also);
        string whole = string.Join(' ', names), wanted = string.Join(' ', words);
        int score = whole == wanted ? 1000 : whole.StartsWith(wanted, StringComparison.Ordinal) ? 500 : 0;
        foreach (string w in words)
        {
            int best = Math.Max(Best(w, names) * 3, Best(w, others) * 2);
            if (best == 0) return 0;
            score += best;
        }
        return score * 10 - Math.Min(names.Length, 9); // of two that fit the same, the shorter name
    }

    static int Best(string typed, string[] words)
    {
        int best = 0;
        foreach (string w in words)
            best = Math.Max(best, w == typed ? 40 : w.StartsWith(typed, StringComparison.Ordinal) ? 30 : typed.Length >= 3 && w.Contains(typed, StringComparison.Ordinal) ? 12 : typed.Length >= 4 && Near(typed, w) ? 8 : 0);
        return best;
    }

    /// <summary>True when one letter is wrong, missing, too many, or swapped with the next. The end of the word may still be missing.</summary>
    static bool Near(string typed, string word)
    {
        if (typed[0] != word[0]) return false;
        int i = 0;
        while (i < typed.Length && i < word.Length && typed[i] == word[i]) i++;
        if (i == word.Length) return typed.Length == word.Length + 1;
        bool Rest(int t, int w) => w <= word.Length && word.AsSpan(w).StartsWith(typed.AsSpan(t));
        return Rest(i + 1, i + 1) || Rest(i + 1, i) || Rest(i, i + 1) || (i + 1 < typed.Length && i + 1 < word.Length && typed[i] == word[i + 1] && typed[i + 1] == word[i] && Rest(i + 2, i + 2));
    }

    /// <summary>Small letters without accents, cut at everything that is not a letter or digit.</summary>
    static string[] Split(string text)
    {
        var s = new StringBuilder();
        text = string.Concat(text.Where(c => !char.IsSurrogate(c))); // half an emoji can't be normalized
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) s.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        return s.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
