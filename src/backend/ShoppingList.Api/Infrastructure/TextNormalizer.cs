using System.Globalization;
using System.Text;

namespace ShoppingList.Api.Infrastructure;

public static class TextNormalizer
{
    /// <summary>Same algorithm as the client (src/frontend/src/lib/text.ts): NFD, strip marks, lower case, collapse whitespace.</summary>
    public static string NormalizeName(string name)
    {
        var decomposed = name.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastSpace = false;
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace && sb.Length > 0) sb.Append(' ');
                lastSpace = true;
                continue;
            }
            sb.Append(char.ToLowerInvariant(ch));
            lastSpace = false;
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Strips control characters and trims; returns null when empty.</summary>
    public static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value) if (!char.IsControl(ch) || ch == '\n') sb.Append(ch);
        var s = sb.ToString().Trim();
        return s.Length > maxLength ? s[..maxLength] : s;
    }
}
