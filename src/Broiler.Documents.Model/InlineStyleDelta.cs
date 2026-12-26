using Broiler.Graphics.Color;

namespace Broiler.Documents.Model;

/// <summary>
/// A partial change to an <see cref="InlineStyle"/>. Nullable toggle/color
/// attributes are left unchanged when <see langword="null"/>; the string/size
/// attributes use an explicit <c>Set*</c> flag so that "set to default"
/// (<see langword="null"/>) is distinct from "leave unchanged".
/// </summary>
public readonly record struct InlineStyleDelta
{
    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Underline { get; init; }

    public bool? Strikethrough { get; init; }

    public TextCapitalization? Capitalization { get; init; }
    public bool? Hidden { get; init; }
    public bool SetLanguage { get; init; }
    public string? Language { get; init; }
    public bool SetBaselineShift { get; init; }
    public BaselineShift? BaselineShift { get; init; }
    public bool SetCharacterStyle { get; init; }
    public string? CharacterStyle { get; init; }

    public BColor? Foreground { get; init; }

    public BColor? Background { get; init; }

    public bool SetFontFamily { get; init; }

    public string? FontFamily { get; init; }

    /// <summary>True when <see cref="EastAsianFontFamily"/> is applied, even when it is null.</summary>
    public bool SetEastAsianFontFamily { get; init; }

    /// <summary>The run's East Asian family (<see cref="InlineStyle.EastAsianFontFamily"/>).</summary>
    public string? EastAsianFontFamily { get; init; }

    public bool SetFontSize { get; init; }

    public float? FontSize { get; init; }

    public bool SetLink { get; init; }

    public string? LinkHref { get; init; }

    /// <summary>
    /// Applies this delta over <paramref name="style"/>. An
    /// <see cref="InlineStyle.Image"/> is content rather than formatting and is
    /// never touched here — clearing formatting over a picture must not delete
    /// the picture.
    /// </summary>
    public InlineStyle Apply(InlineStyle style) => style with
    {
        Bold = Bold ?? style.Bold,
        Italic = Italic ?? style.Italic,
        Underline = Underline ?? style.Underline,
        Strikethrough = Strikethrough ?? style.Strikethrough,
        Capitalization = Capitalization ?? style.Capitalization,
        Hidden = Hidden ?? style.Hidden,
        Language = SetLanguage ? Language : style.Language,
        Shift = SetBaselineShift ? BaselineShift : style.Shift,
        CharacterStyle = SetCharacterStyle ? CharacterStyle : style.CharacterStyle,
        Foreground = Foreground ?? style.Foreground,
        Background = Background ?? style.Background,
        FontFamily = SetFontFamily ? FontFamily : style.FontFamily,
        EastAsianFontFamily = SetEastAsianFontFamily ? EastAsianFontFamily : style.EastAsianFontFamily,
        FontSize = SetFontSize ? FontSize : style.FontSize,
        LinkHref = SetLink ? LinkHref : style.LinkHref,
    };

    public static InlineStyleDelta ToggleBold(bool on) => new() { Bold = on };

    public static InlineStyleDelta ToggleItalic(bool on) => new() { Italic = on };

    public static InlineStyleDelta ToggleUnderline(bool on) => new() { Underline = on };

    public static InlineStyleDelta ToggleStrikethrough(bool on) => new() { Strikethrough = on };

    public static InlineStyleDelta WithCapitalization(TextCapitalization capitalization) =>
        new() { Capitalization = capitalization };

    public static InlineStyleDelta WithHidden(bool hidden) => new() { Hidden = hidden };
    public static InlineStyleDelta WithLanguage(string? language) => new() { SetLanguage = true, Language = language };
    public static InlineStyleDelta WithBaselineShift(BaselineShift? shift) => new() { SetBaselineShift = true, BaselineShift = shift };
    public static InlineStyleDelta WithCharacterStyle(string? name) => new() { SetCharacterStyle = true, CharacterStyle = name };

    public static InlineStyleDelta WithForeground(BColor color) => new() { Foreground = color };

    public static InlineStyleDelta WithBackground(BColor color) => new() { Background = color };

    public static InlineStyleDelta WithFontFamily(string? family) => new() { SetFontFamily = true, FontFamily = family };

    /// <summary>Sets the family East Asian characters are drawn in; null draws them in the run's font.</summary>
    public static InlineStyleDelta WithEastAsianFontFamily(string? family) =>
        new() { SetEastAsianFontFamily = true, EastAsianFontFamily = family };

    public static InlineStyleDelta WithFontSize(float? size) => new() { SetFontSize = true, FontSize = size };

    public static InlineStyleDelta WithLink(string? href) => new() { SetLink = true, LinkHref = href };

    /// <summary>Resets every inline attribute to its default (clear formatting).</summary>
    public static InlineStyleDelta Clear => new()
    {
        Bold = false,
        Italic = false,
        Underline = false,
        Strikethrough = false,
        Capitalization = TextCapitalization.None,
        Hidden = false,
        SetLanguage = true,
        SetBaselineShift = true,
        SetCharacterStyle = true,
        Foreground = BColor.Empty,
        Background = BColor.Empty,
        SetFontFamily = true,
        FontFamily = null,
        SetEastAsianFontFamily = true,
        EastAsianFontFamily = null,
        SetFontSize = true,
        FontSize = null,
        SetLink = true,
        LinkHref = null,
    };
}
