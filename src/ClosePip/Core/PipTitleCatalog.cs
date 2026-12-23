using System.Globalization;
using System.Text;

namespace ClosePip.Core;

/// <summary>Matches a window title against the embedded localized PiP titles.</summary>
public static class PipTitleCatalog
{
    private static readonly HashSet<string> NormalizedTitles = BuildCatalog();

    public static int Count => NormalizedTitles.Count;

    public static bool ContainsTitle(string? title)
    {
        var normalized = NormalizeTitle(title);
        return normalized.Length > 0 && NormalizedTitles.Contains(normalized);
    }

    /// <summary>
    /// Case-folds, removes invisible formatting characters, converts dash-like
    /// characters to spaces, and collapses whitespace.
    /// </summary>
    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return string.Empty;

        var buffer = new StringBuilder(title.Length);
        foreach (var ch in title)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.Format) continue;

            if (char.IsWhiteSpace(ch) || IsDash(ch))
            {
                buffer.Append(' ');
            }
            else
            {
                buffer.Append(ch);
            }
        }

        var normalized = buffer.ToString().ToLowerInvariant();
        var collapsed = new StringBuilder(normalized.Length);
        var previousWasSpace = true;
        foreach (var ch in normalized)
        {
            if (ch == ' ')
            {
                if (!previousWasSpace) collapsed.Append(' ');
                previousWasSpace = true;
            }
            else
            {
                collapsed.Append(ch);
                previousWasSpace = false;
            }
        }

        return collapsed.ToString().Trim();
    }

    private static bool IsDash(char ch) =>
        ch is '-' or '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2015' or '\u2212';

    private static HashSet<string> BuildCatalog()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in GeneratedPipTitles.RawTitles)
        {
            var normalized = NormalizeTitle(raw);
            if (normalized.Length > 0) set.Add(normalized);
        }

        return set;
    }
}
