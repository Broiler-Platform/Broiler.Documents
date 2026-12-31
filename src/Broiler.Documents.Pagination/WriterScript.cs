using System;
using System.Globalization;

namespace Broiler.Documents.Pagination;

/// <summary>
/// Which of a run's fonts Writer draws each character of a paragraph in:
/// the East Asian one (<see cref="Broiler.Documents.Model.InlineStyle.EastAsianFontFamily"/>)
/// or the run's own.
/// </summary>
/// <remarks>
/// <para>
/// Writer splits a paragraph's text into script portions
/// (<c>SwScriptInfo::InitScriptInfo</c>) by the class i18npool gives each
/// character (<c>BreakIteratorImpl::getScriptClass</c>): Asian for the CJK
/// blocks, weak for spaces, a few marks and the symbols and punctuation that
/// belong to no script, and Latin or complex for everything else, ASCII
/// punctuation and digits included. A weak character belongs to the portion
/// before it; weak characters that open a paragraph take the script of the
/// application's language, which is Latin.
/// </para>
/// <para>
/// Only the Asian/other split matters here, since the layout keeps no
/// separate complex-script font.
/// </para>
/// </remarks>
internal static class WriterScript
{
    private enum Class
    {
        Weak,
        Asian,
        Other,
    }

    /// <summary>
    /// For each UTF-16 position of <paramref name="text"/>, whether Writer
    /// draws it as East Asian text.
    /// </summary>
    public static bool[] EastAsianPositions(string text)
    {
        var asian = new bool[text.Length];
        bool current = false;
        for (int i = 0; i < text.Length;)
        {
            int length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            int codepoint = length == 2 ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            Class kind = Classify(codepoint);
            if (kind != Class.Weak)
                current = kind == Class.Asian;
            for (int j = 0; j < length; j++)
                asian[i + j] = current;
            i += length;
        }

        return asian;
    }

    /// <summary>True when <paramref name="text"/> holds a character of an Asian block.</summary>
    public static bool HasAsian(ReadOnlySpan<char> text)
    {
        foreach (char character in text)
        {
            // Every Asian block but the supplementary ideographs is past U+10FF,
            // and those are written as surrogates, which are too.
            if (character >= 0x1100 && (char.IsSurrogate(character) || Classify(character) == Class.Asian))
                return true;
        }
        return false;
    }

    private static Class Classify(int codepoint)
    {
        // Spaces, the two field marks and a few modifier letters and
        // superscript digits are weak by name; Number Forms is weak as a block.
        if (codepoint is 0x01 or 0x02 or 0x20 or 0xA0 or 0xB2 or 0xB3 or 0xB9 or 0x2C7 or 0x2CA or 0x2CB or 0x2D9 ||
            codepoint is >= 0x2150 and <= 0x218F)
            return Class.Weak;
        if (IsAsianBlock(codepoint))
            return Class.Asian;
        // Basic Latin to Spacing Modifier Letters are Latin as blocks, so
        // ASCII punctuation and digits are not weak.
        if (codepoint < 0x300)
            return Class.Other;

        // Outside the blocks i18npool names, a character's script decides,
        // and one of the common or inherited script (punctuation, symbols,
        // combining marks) is weak. Its general category stands in for that.
        return CharUnicodeInfo.GetUnicodeCategory(codepoint) switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber or
                UnicodeCategory.DecimalDigitNumber => Class.Other,
            UnicodeCategory.PrivateUse => Class.Other,
            _ => Class.Weak,
        };
    }

    /// <summary>
    /// The blocks i18npool classes as Asian (its <c>scriptList</c>: Hangul Jamo,
    /// CJK Radicals Supplement to Hangul Syllables in ICU's block order, CJK
    /// Strokes, the compatibility ideographs and forms, half- and full-width
    /// forms, and the supplementary ideographs), and the blocks added since
    /// whose script it classes as Asian.
    /// </summary>
    private static bool IsAsianBlock(int codepoint) => codepoint switch
    {
        >= 0x1100 and <= 0x11FF => true,     // Hangul Jamo
        >= 0x2E80 and <= 0x2FDF => true,     // CJK Radicals Supplement, Kangxi Radicals
        >= 0x2FF0 and <= 0x4DBF => true,     // Ideographic Description to CJK Extension A
        >= 0x4E00 and <= 0x9FFF => true,     // CJK Unified Ideographs
        >= 0xA000 and <= 0xA4CF => true,     // Yi Syllables, Yi Radicals
        >= 0xA960 and <= 0xA97F => true,     // Hangul Jamo Extended-A
        >= 0xAC00 and <= 0xD7FF => true,     // Hangul Syllables, Hangul Jamo Extended-B
        >= 0xF900 and <= 0xFAFF => true,     // CJK Compatibility Ideographs
        >= 0xFE30 and <= 0xFE4F => true,     // CJK Compatibility Forms
        >= 0xFF00 and <= 0xFFEF => true,     // Halfwidth and Fullwidth Forms
        >= 0x1B000 and <= 0x1B16F => true,   // Kana Supplement, Kana Extended-A, Small Kana Extension
        >= 0x20000 and <= 0x2FA1F => true,   // CJK Extensions B to F, Compatibility Ideographs Supplement
        >= 0x30000 and <= 0x323AF => true,   // CJK Extensions G and H
        _ => false,
    };
}
