using System.Globalization;
using System.Text;

namespace Decorex.Api.Shared;

/// <summary>
/// Accent-insensitive Vietnamese/Latin text normalizer for catalog & locality search.
/// Converts "Thành phố Hồ Chí Minh" -> "thanh pho ho chi minh" and "Bó Hoa Hướng Dương" -> "bo hoa huong duong".
/// </summary>
public static class TextNormalizer
{
    public static string NormalizeSearch(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var trimmed = input.Trim().Replace('đ', 'd').Replace('Đ', 'D');
        var decomposed = trimmed.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
