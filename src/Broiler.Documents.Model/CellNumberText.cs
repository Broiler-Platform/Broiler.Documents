using System;
using System.Globalization;

namespace Broiler.Documents.Model;

/// <summary>Reads a number typed as text, with the separators of a culture.</summary>
/// <remarks>
/// .NET ignores where a group separator stands: the invariant culture reads "1,5" as 15. Here the
/// separators have to stand where they group digits, so "1,5" is no invariant number and is left to
/// the culture that writes its decimals that way.
/// </remarks>
internal static class CellNumberText
{
    private const NumberStyles Styles = NumberStyles.Float | NumberStyles.AllowThousands;

    public static bool TryParse(string text, CultureInfo culture, out double value)
    {
        if (double.TryParse(text, Styles, culture, out value) && GroupsAreWellFormed(text, culture.NumberFormat))
            return true;

        value = 0;
        return false;
    }

    /// <summary>Reads with <paramref name="first"/>, then with <paramref name="second"/>.</summary>
    public static bool TryParse(string text, CultureInfo first, CultureInfo second, out double value) =>
        TryParse(text, first, out value) || TryParse(text, second, out value);

    public static bool IsInteger(string text, CultureInfo culture) =>
        long.TryParse(text, NumberStyles.Integer | NumberStyles.AllowThousands, culture, out _) &&
        GroupsAreWellFormed(text, culture.NumberFormat);

    /// <summary>
    /// Whether the text is digits and commas that no culture tried so far reads as a number. .NET's
    /// date parser would make a day and a month of it.
    /// </summary>
    public static bool IsMisgroupedNumber(string text) =>
        text.Contains(',') &&
        double.TryParse(text, Styles, CultureInfo.InvariantCulture, out _) &&
        !GroupsAreWellFormed(text, CultureInfo.InvariantCulture.NumberFormat);

    /// <summary>
    /// The first group has one to three digits and does not start with a zero, the last one has three,
    /// and those between have two (as India groups) or three.
    /// </summary>
    private static bool GroupsAreWellFormed(string text, NumberFormatInfo format)
    {
        string separator = format.NumberGroupSeparator;
        if (separator.Length == 0)
            return true;

        ReadOnlySpan<char> number = text.AsSpan().Trim();
        int start = number.IndexOfAnyInRange('0', '9');
        if (start < 0)
            return true;
        number = number[start..];

        int end = number.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        if (end < 0)
            end = number.IndexOfAny('e', 'E');
        if (end >= 0)
            number = number[..end];

        int at = number.IndexOf(separator, StringComparison.Ordinal);
        if (at < 0)
            return true;
        if (at is < 1 or > 3 || number[0] == '0')
            return false;

        while (true)
        {
            number = number[(at + separator.Length)..];
            at = number.IndexOf(separator, StringComparison.Ordinal);
            if (at < 0)
                return DigitCount(number) == 3;
            if (at is not (2 or 3))
                return false;
        }
    }

    private static int DigitCount(ReadOnlySpan<char> text)
    {
        int count = 0;
        while (count < text.Length && char.IsAsciiDigit(text[count]))
            count++;
        return count;
    }
}
