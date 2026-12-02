using System.Text;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

/// <summary>
/// C# mirror of PostgreSQL <c>"catalog".normalize_arabic(text)</c> so cache keys,
/// filter normalization, and SQL search normalization remain strictly consistent.
/// </summary>
internal static class ArabicTextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        StringBuilder builder = new(input.Length);
        bool pendingSpace = false;

        foreach (char raw in input)
        {
            if (IsStrippedArabicMark(raw))
            {
                continue;
            }

            if (char.IsWhiteSpace(raw))
            {
                if (builder.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            char mapped = raw switch
            {
                '\u0622' or '\u0623' or '\u0625' or '\u0671' => '\u0627', // آ أ إ ٱ -> ا
                '\u0629' => '\u0647', // ة -> ه
                '\u0649' => '\u064A', // ى -> ي
                _ => char.ToLowerInvariant(raw)
            };

            builder.Append(mapped);
        }

        return builder.ToString();
    }

    public static string EscapeLikePattern(string normalizedText)
    {
        if (string.IsNullOrEmpty(normalizedText))
        {
            return string.Empty;
        }

        StringBuilder builder = new(normalizedText.Length + 4);
        builder.Append('%');
        foreach (char c in normalizedText)
        {
            if (c is '\\' or '%' or '_')
            {
                builder.Append('\\');
            }

            builder.Append(c);
        }

        builder.Append('%');
        return builder.ToString();
    }

    private static bool IsStrippedArabicMark(char c) =>
        c == '\u0640' // Tatweel / Kashida
        || c == '\u0670' // Superscript Alef
        || (c >= '\u0610' && c <= '\u061A')
        || (c >= '\u064B' && c <= '\u065F')
        || (c >= '\u06D6' && c <= '\u06ED');
}
