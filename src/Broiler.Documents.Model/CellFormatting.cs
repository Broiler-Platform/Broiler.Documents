using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.Graphics.Color;

namespace Broiler.Documents.Model;

/// <summary>
/// The logical data type inferred from or applied to a table cell value.
/// </summary>
public enum CellDataType
{
    Empty,
    Text,
    Boolean,
    Integer,
    Decimal,
    Percentage,
    Currency,
    Date,
    Time,
    DateTime,
    Scientific,
    Error
}

/// <summary>
/// Represents the formatted visual presentation of a cell value, including optional text color.
/// </summary>
public readonly record struct FormattedCellResult(
    string Text,
    BColor? Color = null,
    CellDataType InferredType = CellDataType.Text)
{
    public override string ToString() => Text;
    public static implicit operator string(FormattedCellResult res) => res.Text;
}

/// <summary>
/// Predefined standard spreadsheet format strings.
/// </summary>
public static class CellFormatPresets
{
    public const string General = "General";
    public const string Integer = "#,##0";
    public const string Decimal2 = "#,##0.00";
    public const string Currency = "$#,##0.00;($#,##0.00);\"-\"";
    public const string Percentage = "0.0%";
    public const string Scientific = "0.00E+00";
    public const string ShortDate = "yyyy-mm-dd";
    public const string LongDate = "dddd, mmmm dd, yyyy";
    public const string Time = "hh:mm:ss";
    public const string DateTime = "yyyy-mm-dd hh:mm:ss";
}

/// <summary>
/// Utilities for converting between .NET <see cref="DateTime"/> and spreadsheet Julian/serial date numbers.
/// </summary>
public static class CellDateSerial
{
    // Excel 1900 date system base: 1899-12-30 (day 1 is 1900-01-01, day 60 is Lotus leap-year bug 1900-02-29)
    private static readonly DateTime Base1900 = new(1899, 12, 30);
    private static readonly DateTime Base1904 = new(1904, 1, 1);

    /// <summary>
    /// Converts a spreadsheet serial number into a <see cref="DateTime"/>.
    /// </summary>
    public static DateTime FromSerial(double serial, bool use1904 = false)
    {
        if (double.IsNaN(serial) || double.IsInfinity(serial))
            return DateTime.MinValue;

        DateTime baseDate = use1904 ? Base1904 : Base1900;

        if (!use1904 && serial < 60)
        {
            // Lotus 1-2-3 leap year bug adjustment for dates before March 1, 1900
            baseDate = new DateTime(1899, 12, 31);
        }

        try
        {
            return baseDate.AddDays(serial);
        }
        catch
        {
            return serial < 0 ? DateTime.MinValue : DateTime.MaxValue;
        }
    }

    /// <summary>
    /// Converts a <see cref="DateTime"/> into a spreadsheet serial number.
    /// </summary>
    public static double ToSerial(DateTime dateTime, bool use1904 = false)
    {
        DateTime baseDate = use1904 ? Base1904 : Base1900;
        double days = (dateTime - baseDate).TotalDays;

        if (!use1904 && dateTime < new DateTime(1900, 3, 1))
        {
            days -= 1.0;
        }

        return days;
    }

    /// <summary>
    /// Converts a spreadsheet serial number into a <see cref="DateOnly"/>.
    /// </summary>
    public static DateOnly ToDateOnly(double serial, bool use1904 = false) =>
        DateOnly.FromDateTime(FromSerial(serial, use1904));

    /// <summary>
    /// Converts a spreadsheet serial number fraction into a <see cref="TimeOnly"/>.
    /// </summary>
    public static TimeOnly ToTimeOnly(double serial) =>
        TimeOnly.FromDateTime(FromSerial(serial));
}

/// <summary>
/// Type inference, coercion, and parsing for spreadsheet and table cell values.
/// </summary>
public static class CellCoercion
{
    private static readonly Regex ScientificRegex = new(@"^-?[0-9]+(?:\.[0-9]+)?[eE][+-]?[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex IsoDateTimeRegex = new(@"^\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}(?::\d{2})?$", RegexOptions.Compiled);
    private static readonly Regex IsoDateRegex = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex CommonDateRegex = new(@"^\d{1,2}[./-]\d{1,2}[./-]\d{4}$", RegexOptions.Compiled);
    private static readonly Regex TimeRegex = new(@"^\d{1,2}:\d{2}(?::\d{2})?(?:\s*(?:AM|PM|am|pm))?$", RegexOptions.Compiled);

    /// <summary>
    /// Infers the logical <see cref="CellDataType"/> from raw string text.
    /// </summary>
    public static CellDataType InferType(string? raw, CultureInfo? culture = null) =>
        InferDataType(raw, culture);

    public static CellDataType InferDataType(string? raw, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return CellDataType.Empty;

        string trimmed = raw.Trim();

        if (trimmed.StartsWith('#') && FormulaErrorExtensions.TryParse(trimmed, out _))
            return CellDataType.Error;

        if (string.Equals(trimmed, "TRUE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "FALSE", StringComparison.OrdinalIgnoreCase))
            return CellDataType.Boolean;

        culture ??= CultureInfo.InvariantCulture;

        if (trimmed.EndsWith('%'))
        {
            string numPart = trimmed[..^1].Trim();
            if (CellNumberText.TryParse(numPart, culture, CultureInfo.InvariantCulture, out _))
                return CellDataType.Percentage;
        }

        string currSymbol = culture.NumberFormat.CurrencySymbol;
        if (trimmed.StartsWith(currSymbol, StringComparison.Ordinal) || trimmed.EndsWith(currSymbol, StringComparison.Ordinal) ||
            trimmed.StartsWith('$') || trimmed.StartsWith('€') || trimmed.StartsWith('£') || trimmed.StartsWith('¥'))
        {
            string clean = trimmed.Replace(currSymbol, "").Replace("$", "").Replace("€", "").Replace("£", "").Replace("¥", "").Trim();
            if (CellNumberText.TryParse(clean, culture, CultureInfo.InvariantCulture, out _))
                return CellDataType.Currency;
        }

        if (ScientificRegex.IsMatch(trimmed))
            return CellDataType.Scientific;

        if (IsoDateTimeRegex.IsMatch(trimmed))
            return CellDataType.DateTime;

        if (IsoDateRegex.IsMatch(trimmed) || CommonDateRegex.IsMatch(trimmed))
            return CellDataType.Date;

        if (TimeRegex.IsMatch(trimmed))
            return CellDataType.Time;

        if (CellNumberText.IsInteger(trimmed, culture) ||
            CellNumberText.IsInteger(trimmed, CultureInfo.InvariantCulture))
            return CellDataType.Integer;

        if (CellNumberText.TryParse(trimmed, culture, CultureInfo.InvariantCulture, out _))
            return CellDataType.Decimal;

        return CellDataType.Text;
    }

    /// <summary>
    /// Attempts to coerce any value (number, boolean, date, percentage string, etc.) into a double.
    /// </summary>
    public static bool TryCoerceToDouble(object? value, out double result, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.InvariantCulture;
        result = 0;

        switch (value)
        {
            case null:
                result = 0;
                return true;
            case CellValue cv:
                return cv.AsDouble(out result);
            case double d:
                result = d;
                return !double.IsNaN(d) && !double.IsInfinity(d);
            case float f:
                result = f;
                return !float.IsNaN(f) && !float.IsInfinity(f);
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case decimal dec:
                result = (double)dec;
                return true;
            case short s:
                result = s;
                return true;
            case byte b:
                result = b;
                return true;
            case bool bo:
                result = bo ? 1.0 : 0.0;
                return true;
            case DateTime dt:
                result = CellDateSerial.ToSerial(dt);
                return true;
            case DateOnly dOnly:
                result = CellDateSerial.ToSerial(dOnly.ToDateTime(TimeOnly.MinValue));
                return true;
            case TimeOnly tOnly:
                result = tOnly.ToTimeSpan().TotalDays;
                return true;
            case string str:
            {
                string trimmed = str.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    result = 0;
                    return true;
                }

                if (trimmed.EndsWith('%'))
                {
                    string pct = trimmed[..^1].Trim();
                    if (CellNumberText.TryParse(pct, culture, CultureInfo.InvariantCulture, out double pVal))
                    {
                        result = pVal / 100.0;
                        return true;
                    }
                }

                string curr = culture.NumberFormat.CurrencySymbol;
                if (trimmed.StartsWith(curr) || trimmed.EndsWith(curr) ||
                    trimmed.StartsWith('$') || trimmed.StartsWith('€') || trimmed.StartsWith('£') || trimmed.StartsWith('¥'))
                {
                    string clean = trimmed.Replace(curr, "").Replace("$", "").Replace("€", "").Replace("£", "").Replace("¥", "").Trim();
                    if (CellNumberText.TryParse(clean, culture, CultureInfo.InvariantCulture, out double cVal))
                    {
                        result = cVal;
                        return true;
                    }
                }

                if (CellNumberText.TryParse(trimmed, culture, CultureInfo.InvariantCulture, out double dVal))
                {
                    result = dVal;
                    return true;
                }

                if (CellNumberText.IsMisgroupedNumber(trimmed))
                    return false;

                if (DateTime.TryParse(trimmed, culture, DateTimeStyles.None, out var dtVal) ||
                    DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out dtVal))
                {
                    result = CellDateSerial.ToSerial(dtVal);
                    return true;
                }

                return false;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Attempts to coerce a value into a boolean.
    /// </summary>
    public static bool TryCoerceToBoolean(object? value, out bool result, CultureInfo? culture = null)
    {
        result = false;
        if (value is null)
            return false;

        if (value is CellValue cv)
            return cv.AsBoolean(out result);

        if (value is bool b)
        {
            result = b;
            return true;
        }

        if (TryCoerceToDouble(value, out double num, culture))
        {
            result = num != 0;
            return true;
        }

        string s = value.ToString()?.Trim() ?? string.Empty;
        if (string.Equals(s, "TRUE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "YES", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "Y", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "1", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }

        if (string.Equals(s, "FALSE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "NO", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "N", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "0", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Attempts to coerce a value into a <see cref="DateTime"/>.
    /// </summary>
    public static bool TryCoerceToDateTime(object? value, out DateTime result, CultureInfo? culture = null, bool use1904 = false)
    {
        culture ??= CultureInfo.InvariantCulture;
        result = DateTime.MinValue;

        if (value is null)
            return false;

        if (value is DateTime dt)
        {
            result = dt;
            return true;
        }

        if (value is DateOnly dOnly)
        {
            result = dOnly.ToDateTime(TimeOnly.MinValue);
            return true;
        }

        if (value is TimeOnly tOnly)
        {
            result = DateTime.Today.Add(tOnly.ToTimeSpan());
            return true;
        }

        if (value is CellValue cv)
        {
            if (cv.IsNumber)
            {
                result = CellDateSerial.FromSerial(cv.Number, use1904);
                return true;
            }
            if (cv.IsText && TryCoerceToDateTime(cv.Text, out result, culture, use1904))
                return true;
            return false;
        }

        if (value is double or float or int or long or decimal)
        {
            double serial = Convert.ToDouble(value);
            result = CellDateSerial.FromSerial(serial, use1904);
            return true;
        }

        string s = value.ToString()?.Trim() ?? string.Empty;
        if (CellNumberText.IsMisgroupedNumber(s))
            return false;

        if (DateTime.TryParse(s, culture, DateTimeStyles.None, out result) ||
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            return true;

        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double sVal))
        {
            result = CellDateSerial.FromSerial(sVal, use1904);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Coerces a <see cref="CellValue"/> into a target <see cref="CellDataType"/>.
    /// </summary>
    public static CellValue Coerce(CellValue source, CellDataType targetType, CultureInfo? culture = null)
    {
        if (source.IsError)
            return source;

        switch (targetType)
        {
            case CellDataType.Empty:
                return CellValue.Empty;

            case CellDataType.Boolean:
                return source.AsBoolean(out bool b) ? CellValue.FromBoolean(b) : CellValue.FromError(FormulaError.Value);

            case CellDataType.Integer:
            case CellDataType.Decimal:
            case CellDataType.Percentage:
            case CellDataType.Currency:
            case CellDataType.Scientific:
                return source.AsDouble(out double d) ? CellValue.FromNumber(d) : CellValue.FromError(FormulaError.Value);

            case CellDataType.Date:
            case CellDataType.Time:
            case CellDataType.DateTime:
                return TryCoerceToDateTime(source, out var dt, culture)
                    ? CellValue.FromNumber(CellDateSerial.ToSerial(dt))
                    : CellValue.FromError(FormulaError.Value);

            case CellDataType.Text:
                return CellValue.FromText(source.Format());

            default:
                return source;
        }
    }
}

/// <summary>
/// A locale-aware Excel and OpenDocument format string engine supporting multi-section formats,
/// conditions, colors, currencies, dates, times, scientific notation, and padding.
/// </summary>
public static class CellNumberFormatter
{
    private enum ConditionOp { Greater, GreaterEqual, Less, LessEqual, Equal, NotEqual }

    private sealed class FormatSection
    {
        public ConditionOp? ConditionOperator { get; set; }
        public double? ConditionValue { get; set; }
        public BColor? Color { get; set; }
        public string? CurrencySymbol { get; set; }

        /// <summary>The language a <c>[$-407]</c> tag states for the names of months and days.</summary>
        public CultureInfo? NameCulture { get; set; }
        public string RawPattern { get; set; } = string.Empty;
        public bool IsGeneral { get; set; }
        public bool IsText { get; set; }
        public bool IsDateTime { get; set; }
        public bool IsPercentage { get; set; }
        public int ScalingCommas { get; set; }
        public int MinIntDigits { get; set; } = 1;
        public int MinDecDigits { get; set; } = 0;
        public int MaxDecDigits { get; set; } = 0;
        public bool HasThousandsGrouping { get; set; }
        public bool HasScientific { get; set; }
        public FractionPattern? Fraction { get; set; }
        public string Prefix { get; set; } = string.Empty;
        public string Suffix { get; set; } = string.Empty;

        public bool Matches(double value)
        {
            if (!ConditionOperator.HasValue || !ConditionValue.HasValue)
                return true;

            double thresh = ConditionValue.Value;
            return ConditionOperator.Value switch
            {
                ConditionOp.Greater => value > thresh,
                ConditionOp.GreaterEqual => value >= thresh,
                ConditionOp.Less => value < thresh,
                ConditionOp.LessEqual => value <= thresh,
                ConditionOp.Equal => Math.Abs(value - thresh) < 1e-9,
                ConditionOp.NotEqual => Math.Abs(value - thresh) >= 1e-9,
                _ => true
            };
        }
    }

    /// <summary>The <c># ?/?</c> of a section.</summary>
    /// <param name="HasWhole">Whether the whole part stands before the fraction, and not in its numerator.</param>
    /// <param name="Separator">What stands between the whole part and the numerator.</param>
    /// <param name="Denominator">The denominator the pattern states, or 0 if the closest one is looked for.</param>
    /// <param name="MaxDenominator">The largest denominator to look for.</param>
    private sealed record FractionPattern(bool HasWhole, string Separator, int Denominator, int MaxDenominator);

    /// <summary>A character of a section, and whether it is text rather than a symbol of the pattern.</summary>
    private readonly record struct PatternChar(char Value, bool IsLiteral)
    {
        public bool Is(char symbol) => !IsLiteral && Value == symbol;
        public bool IsDigit => !IsLiteral && Value is ('0' or '#' or '?');
    }

    /// <summary>
    /// Formats a <see cref="CellValue"/> using an Excel or spreadsheet format string and culture.
    /// </summary>
    public static FormattedCellResult Format(
        CellValue value,
        string? formatString = null,
        CultureInfo? culture = null,
        bool use1904 = false)
    {
        culture ??= CultureInfo.InvariantCulture;

        if (value.IsError)
            return new FormattedCellResult(value.Error.ToErrorString(), null, CellDataType.Error);

        if (string.IsNullOrWhiteSpace(formatString) || string.Equals(formatString, "General", StringComparison.OrdinalIgnoreCase))
        {
            CellDataType inferred = value.IsEmpty ? CellDataType.Empty :
                value.IsNumber ? (value.Number == Math.Floor(value.Number) ? CellDataType.Integer : CellDataType.Decimal) :
                value.IsBoolean ? CellDataType.Boolean : CellDataType.Text;
            return new FormattedCellResult(value.IsNumber ? FormatGeneral(value.Number, culture) : value.Format(), null, inferred);
        }

        var sections = ParseSections(formatString);

        if (value.IsText)
        {
            // 4th section is text section
            if (sections.Count >= 4)
                return FormatTextSection(sections[3], value.Text ?? string.Empty);
            return new FormattedCellResult(value.Text ?? string.Empty, sections[0].Color, CellDataType.Text);
        }

        if (value.IsEmpty)
            return new FormattedCellResult(string.Empty, null, CellDataType.Empty);

        if (!value.AsDouble(out double num))
            return new FormattedCellResult(value.Format(), null, CellDataType.Text);

        // Section selection
        FormatSection selected = SelectSection(sections, num, out double valueToFormat);
        return FormatNumericSection(selected, valueToFormat, num < 0, culture, use1904);
    }

    /// <summary>Formats a double value.</summary>
    public static FormattedCellResult Format(double number, string? formatString = null, CultureInfo? culture = null) =>
        Format(CellValue.FromNumber(number), formatString, culture);

    /// <summary>Formats a DateTime value.</summary>
    public static FormattedCellResult Format(DateTime dateTime, string? formatString = null, CultureInfo? culture = null) =>
        Format(CellValue.FromNumber(CellDateSerial.ToSerial(dateTime)), formatString ?? CellFormatPresets.ShortDate, culture);

    /// <summary>Formats a text string.</summary>
    public static FormattedCellResult Format(string? text, string? formatString = null, CultureInfo? culture = null) =>
        Format(CellValue.FromText(text ?? string.Empty), formatString, culture);

    private static string FormatGeneral(double value, CultureInfo culture) =>
        value == Math.Floor(value) && Math.Abs(value) < 1e15
            ? ((long)value).ToString(culture)
            : value.ToString("G15", culture);

    private static FormatSection SelectSection(List<FormatSection> sections, double originalVal, out double valueToFormat)
    {
        valueToFormat = originalVal;

        // Check explicit conditions
        foreach (var s in sections)
        {
            if (s.ConditionOperator.HasValue && s.Matches(originalVal))
            {
                valueToFormat = (s.ConditionOperator == ConditionOp.Less && originalVal < 0) ? Math.Abs(originalVal) : originalVal;
                return s;
            }
        }

        // Standard positive / negative / zero rules
        if (sections.Count == 1)
        {
            valueToFormat = originalVal;
            return sections[0];
        }

        if (sections.Count == 2)
        {
            if (originalVal >= 0)
            {
                valueToFormat = originalVal;
                return sections[0];
            }
            valueToFormat = Math.Abs(originalVal);
            return sections[1];
        }

        // 3 or 4 sections: Pos; Neg; Zero[; Text]
        if (originalVal > 0)
        {
            valueToFormat = originalVal;
            return sections[0];
        }
        if (originalVal < 0)
        {
            valueToFormat = Math.Abs(originalVal);
            return sections[1];
        }
        valueToFormat = 0;
        return sections[2];
    }

    private static FormattedCellResult FormatTextSection(FormatSection section, string text)
    {
        string result = CleanLiteralString(section.RawPattern, text);
        return new FormattedCellResult(result, section.Color, CellDataType.Text);
    }

    private static FormattedCellResult FormatNumericSection(
        FormatSection section,
        double val,
        bool wasOriginallyNegative,
        CultureInfo culture,
        bool use1904)
    {
        if (section.IsGeneral)
            return new FormattedCellResult(FormatGeneral(val, culture), section.Color, CellDataType.Decimal);

        if (section.IsDateTime)
        {
            DateTime dt = CellDateSerial.FromSerial(val, use1904);
            string formattedDate = FormatDateTime(dt, val, section.RawPattern, culture, section.NameCulture ?? culture);
            return new FormattedCellResult(formattedDate, section.Color, CellDataType.DateTime);
        }

        double displayVal = val;
        if (section.IsPercentage)
            displayVal *= 100.0;

        if (section.ScalingCommas > 0)
            displayVal /= Math.Pow(1000.0, section.ScalingCommas);

        string numText;
        if (!double.IsFinite(displayVal))
        {
            numText = Math.Abs(displayVal).ToString(culture);
        }
        else if (section.HasScientific)
        {
            string fmt = "E" + Math.Max(0, section.MaxDecDigits);
            string rawSci = Math.Abs(displayVal).ToString(fmt, culture);
            // Normalize 3-digit exponent to 2-digit standard e.g. E+004 -> E+04
            numText = Regex.Replace(rawSci, @"(E[+-])0(\d{2})$", "$1$2");
        }
        else if (section.Fraction is { } fraction)
        {
            numText = FormatFraction(Math.Abs(displayVal), fraction, section, culture);
        }
        else
        {
            // Double rounding supports up to 15 fractional digits. Additional
            // required places are displayed as zeros without rounding again.
            int roundDigits = Math.Min(15, section.MaxDecDigits);
            double rounded = Math.Round(Math.Abs(displayVal), roundDigits, MidpointRounding.AwayFromZero);
            double intPart = Math.Truncate(rounded);
            double fracPart = rounded - intPart;

            string intStr = FormatWhole(intPart, section, culture);

            string fracStr = string.Empty;
            if (section.MaxDecDigits > 0)
            {
                long scaledFrac = (long)Math.Round(fracPart * Math.Pow(10, roundDigits), MidpointRounding.AwayFromZero);
                string rawFrac = scaledFrac.ToString("D" + roundDigits, CultureInfo.InvariantCulture)
                    .TrimEnd('0').PadRight(section.MinDecDigits, '0');

                if (rawFrac.Length > 0)
                    fracStr = culture.NumberFormat.NumberDecimalSeparator + rawFrac;
            }

            numText = intStr + fracStr;
        }

        var sbFinal = new StringBuilder();
        string literals = section.Prefix + section.Suffix;
        if (wasOriginallyNegative && !literals.Contains('-') && !literals.Contains('('))
            sbFinal.Append('-');

        sbFinal.Append(section.Prefix);
        sbFinal.Append(numText);
        sbFinal.Append(section.Suffix);

        CellDataType dtResult = section.IsPercentage ? CellDataType.Percentage :
            section.CurrencySymbol != null || section.Prefix.Contains('$') || section.Prefix.Contains('€') ? CellDataType.Currency :
            section.HasScientific ? CellDataType.Scientific :
            section.MaxDecDigits > 0 ? CellDataType.Decimal : CellDataType.Integer;

        return new FormattedCellResult(sbFinal.ToString(), section.Color, dtResult);
    }

    private static string FormatWhole(double whole, FormatSection section, CultureInfo culture)
    {
        if (whole == 0 && section.MinIntDigits == 0)
            return string.Empty;

        string digits = whole.ToString("F0", CultureInfo.InvariantCulture).PadLeft(section.MinIntDigits, '0');
        if (!section.HasThousandsGrouping)
            return digits;

        // The culture's group sizes, from the right. The last one repeats, unless it is 0.
        int[] sizes = culture.NumberFormat.NumberGroupSizes;
        var grouped = new StringBuilder(digits);
        int position = digits.Length;
        for (int i = 0; sizes.Length > 0; i++)
        {
            int size = sizes[Math.Min(i, sizes.Length - 1)];
            position -= size;
            if (size == 0 || position <= 0)
                break;
            grouped.Insert(position, culture.NumberFormat.NumberGroupSeparator);
        }
        return grouped.ToString();
    }

    private static string FormatFraction(double value, FractionPattern fraction, FormatSection section, CultureInfo culture)
    {
        double whole = fraction.HasWhole ? Math.Floor(value) : 0;
        double rest = value - whole;
        double numerator;
        int denominator = fraction.Denominator;
        if (denominator > 0)
        {
            numerator = Math.Round(rest * denominator, MidpointRounding.AwayFromZero);
        }
        else
        {
            // The closest fraction, and of two as close the one with the smaller denominator.
            denominator = 1;
            numerator = Math.Round(rest, MidpointRounding.AwayFromZero);
            double error = Math.Abs(rest - numerator);
            for (int candidate = 2; candidate <= fraction.MaxDenominator && error > 1e-12; candidate++)
            {
                double above = Math.Round(rest * candidate, MidpointRounding.AwayFromZero);
                double distance = Math.Abs(rest - above / candidate);
                if (distance < error - 1e-12)
                    (numerator, denominator, error) = (above, candidate, distance);
            }
        }

        if (fraction.HasWhole)
        {
            if (numerator == denominator)
            {
                whole++;
                numerator = 0;
            }
            if (numerator == 0)
                return whole == 0 ? "0" : FormatWhole(whole, section, culture);
        }

        string wholeText = fraction.HasWhole ? FormatWhole(whole, section, culture) : string.Empty;
        return (wholeText.Length > 0 ? wholeText + fraction.Separator : string.Empty) +
            numerator.ToString("F0", CultureInfo.InvariantCulture) + "/" + denominator.ToString(CultureInfo.InvariantCulture);
    }

    /// <param name="culture">The culture of the numbers.</param>
    /// <param name="names">The culture of the names of months and days.</param>
    private static string FormatDateTime(DateTime dt, double rawSerial, string pattern, CultureInfo culture, CultureInfo names)
    {
        var tokens = TokenizeDateTimePattern(pattern);
        var sb = new StringBuilder();
        double elapsedSeconds = rawSerial * 86400;

        // A pattern that shows parts of a second rounds to the last one, and the minutes carry.
        int fractionDigits = tokens.Where(t => t.Type == DtTokenType.SecondFraction).Select(t => t.Text.Length).DefaultIfEmpty(0).Max();
        if (fractionDigits > 0)
        {
            fractionDigits = Math.Min(fractionDigits, 7);
            long unit = (long)Math.Pow(10, 7 - fractionDigits);
            long ticks = dt.Ticks / unit * unit + (dt.Ticks % unit * 2 >= unit ? unit : 0);
            dt = new DateTime(Math.Min(ticks, DateTime.MaxValue.Ticks));
            elapsedSeconds = Math.Round(elapsedSeconds, fractionDigits, MidpointRounding.AwayFromZero);
        }

        bool hasAmPm = tokens.Any(t => t.Type == DtTokenType.AmPm);

        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            switch (t.Type)
            {
                case DtTokenType.Year4:
                    sb.Append(dt.ToString("yyyy", culture));
                    break;
                case DtTokenType.Year2:
                    sb.Append(dt.ToString("yy", culture));
                    break;
                case DtTokenType.MonthLong:
                    sb.Append(names.DateTimeFormat.GetMonthName(dt.Month));
                    break;
                case DtTokenType.MonthShort:
                    sb.Append(names.DateTimeFormat.GetAbbreviatedMonthName(dt.Month));
                    break;
                case DtTokenType.Month2:
                    sb.Append(dt.Month.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Month1:
                    sb.Append(dt.Month.ToString(CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.DayLong:
                    sb.Append(names.DateTimeFormat.GetDayName(dt.DayOfWeek));
                    break;
                case DtTokenType.DayShort:
                    sb.Append(names.DateTimeFormat.GetAbbreviatedDayName(dt.DayOfWeek));
                    break;
                case DtTokenType.Day2:
                    sb.Append(dt.Day.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Day1:
                    sb.Append(dt.Day.ToString(CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Hour2:
                {
                    int h = hasAmPm ? ((dt.Hour % 12 == 0) ? 12 : dt.Hour % 12) : dt.Hour;
                    sb.Append(h.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                }
                case DtTokenType.Hour1:
                {
                    int h = hasAmPm ? ((dt.Hour % 12 == 0) ? 12 : dt.Hour % 12) : dt.Hour;
                    sb.Append(h.ToString(CultureInfo.InvariantCulture));
                    break;
                }
                case DtTokenType.Minute2:
                    sb.Append(dt.Minute.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Minute1:
                    sb.Append(dt.Minute.ToString(CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Second2:
                    sb.Append(dt.Second.ToString("D2", CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.Second1:
                    sb.Append(dt.Second.ToString(CultureInfo.InvariantCulture));
                    break;
                case DtTokenType.SecondFraction:
                    sb.Append(culture.NumberFormat.NumberDecimalSeparator);
                    sb.Append((dt.Ticks % TimeSpan.TicksPerSecond).ToString("D7", CultureInfo.InvariantCulture)
                        .PadRight(t.Text.Length, '0')[..t.Text.Length]);
                    break;
                case DtTokenType.AmPm:
                    sb.Append(dt.Hour >= 12 ? (t.Text.Contains("pm", StringComparison.Ordinal) ? "pm" : "PM") :
                                              (t.Text.Contains("am", StringComparison.Ordinal) ? "am" : "AM"));
                    break;
                case DtTokenType.ElapsedHours:
                    sb.Append(FormatElapsed(fractionDigits > 0 ? elapsedSeconds / 3600 : rawSerial * 24, t.Text.Length));
                    break;
                case DtTokenType.ElapsedMinutes:
                    sb.Append(FormatElapsed(fractionDigits > 0 ? elapsedSeconds / 60 : rawSerial * 1440, t.Text.Length));
                    break;
                case DtTokenType.ElapsedSeconds:
                    sb.Append(FormatElapsed(elapsedSeconds, t.Text.Length));
                    break;
                case DtTokenType.Literal:
                    sb.Append(t.Text);
                    break;
            }
        }

        return sb.ToString();
    }

    private static string FormatElapsed(double value, int digits)
    {
        double integral = Math.Truncate(value);
        string magnitude = Math.Abs(integral).ToString("F0", CultureInfo.InvariantCulture).PadLeft(digits, '0');
        return integral < 0 ? "-" + magnitude : magnitude;
    }

    private static DtTokenType ElapsedUnit(ReadOnlySpan<char> tag)
    {
        if (tag.Length is < 1 or > 2)
            return DtTokenType.Literal;
        char unit = char.ToLowerInvariant(tag[0]);
        if (tag.Length == 2 && char.ToLowerInvariant(tag[1]) != unit)
            return DtTokenType.Literal;

        return unit switch
        {
            'h' => DtTokenType.ElapsedHours,
            'm' => DtTokenType.ElapsedMinutes,
            's' => DtTokenType.ElapsedSeconds,
            _ => DtTokenType.Literal,
        };
    }

    private enum DtTokenType
    {
        Year4, Year2, MonthLong, MonthShort, Month2, Month1,
        DayLong, DayShort, Day2, Day1, Hour2, Hour1,
        Minute2, Minute1, Second2, Second1, AmPm,
        ElapsedHours, ElapsedMinutes, ElapsedSeconds, SecondFraction, Literal
    }

    private readonly record struct DtToken(DtTokenType Type, string Text);

    private static List<DtToken> TokenizeDateTimePattern(string pattern)
    {
        var rawTokens = new List<DtToken>();
        int i = 0;
        int n = pattern.Length;

        while (i < n)
        {
            char ch = pattern[i];

            if (ch == '"')
            {
                i++;
                var sbLit = new StringBuilder();
                while (i < n && pattern[i] != '"')
                {
                    sbLit.Append(pattern[i]);
                    i++;
                }
                if (i < n) i++;
                rawTokens.Add(new DtToken(DtTokenType.Literal, sbLit.ToString()));
                continue;
            }

            if (ch == '\\' && i + 1 < n)
            {
                rawTokens.Add(new DtToken(DtTokenType.Literal, pattern[i + 1].ToString()));
                i += 2;
                continue;
            }

            if (ch == '[')
            {
                ReadOnlySpan<char> rest = pattern.AsSpan(i + 1);
                int end = rest.IndexOfAny('[', ']');
                if (end >= 0 && rest[end] == ']')
                {
                    ReadOnlySpan<char> tag = rest[..end].Trim();
                    DtTokenType elapsed = ElapsedUnit(tag);
                    if (elapsed != DtTokenType.Literal)
                    {
                        rawTokens.Add(new DtToken(elapsed, tag.ToString()));
                        i += end + 2;
                        continue;
                    }
                }
            }

            if (i + 4 < n && string.Equals(pattern.Substring(i, 5), "AM/PM", StringComparison.OrdinalIgnoreCase))
            {
                rawTokens.Add(new DtToken(DtTokenType.AmPm, pattern.Substring(i, 5)));
                i += 5;
                continue;
            }
            if (i + 2 < n && string.Equals(pattern.Substring(i, 3), "A/P", StringComparison.OrdinalIgnoreCase))
            {
                rawTokens.Add(new DtToken(DtTokenType.AmPm, pattern.Substring(i, 3)));
                i += 3;
                continue;
            }

            if (ch == '.' && i + 1 < n && pattern[i + 1] == '0' &&
                rawTokens.Count > 0 && rawTokens[^1].Type is (DtTokenType.Second1 or DtTokenType.Second2 or DtTokenType.ElapsedSeconds))
            {
                int zeros = 1;
                while (i + 1 + zeros < n && pattern[i + 1 + zeros] == '0')
                    zeros++;
                rawTokens.Add(new DtToken(DtTokenType.SecondFraction, pattern.Substring(i + 1, zeros)));
                i += 1 + zeros;
                continue;
            }

            int count = 1;
            char lower = char.ToLowerInvariant(ch);
            while (i + count < n && char.ToLowerInvariant(pattern[i + count]) == lower)
                count++;

            switch (lower)
            {
                case 'y':
                    rawTokens.Add(new DtToken(count >= 3 ? DtTokenType.Year4 : DtTokenType.Year2, pattern.Substring(i, count)));
                    i += count;
                    break;
                case 'm':
                    if (count >= 4) rawTokens.Add(new DtToken(DtTokenType.MonthLong, pattern.Substring(i, count)));
                    else if (count == 3) rawTokens.Add(new DtToken(DtTokenType.MonthShort, pattern.Substring(i, count)));
                    else rawTokens.Add(new DtToken(count == 2 ? DtTokenType.Month2 : DtTokenType.Month1, pattern.Substring(i, count)));
                    i += count;
                    break;
                case 'd':
                    if (count >= 4) rawTokens.Add(new DtToken(DtTokenType.DayLong, pattern.Substring(i, count)));
                    else if (count == 3) rawTokens.Add(new DtToken(DtTokenType.DayShort, pattern.Substring(i, count)));
                    else rawTokens.Add(new DtToken(count == 2 ? DtTokenType.Day2 : DtTokenType.Day1, pattern.Substring(i, count)));
                    i += count;
                    break;
                case 'h':
                    rawTokens.Add(new DtToken(count >= 2 ? DtTokenType.Hour2 : DtTokenType.Hour1, pattern.Substring(i, count)));
                    i += count;
                    break;
                case 's':
                    rawTokens.Add(new DtToken(count >= 2 ? DtTokenType.Second2 : DtTokenType.Second1, pattern.Substring(i, count)));
                    i += count;
                    break;
                default:
                    rawTokens.Add(new DtToken(DtTokenType.Literal, pattern.Substring(i, count)));
                    i += count;
                    break;
            }
        }

        // Second pass: disambiguate 'm'/'mm' between Month and Minute
        for (int idx = 0; idx < rawTokens.Count; idx++)
        {
            var tok = rawTokens[idx];
            if (tok.Type is DtTokenType.Month1 or DtTokenType.Month2)
            {
                bool precededByHour = false;
                for (int p = idx - 1; p >= 0; p--)
                {
                    if (rawTokens[p].Type is DtTokenType.Hour1 or DtTokenType.Hour2 or DtTokenType.ElapsedHours)
                    {
                        precededByHour = true;
                        break;
                    }
                    if (rawTokens[p].Type is DtTokenType.Year2 or DtTokenType.Year4 or DtTokenType.Day1 or DtTokenType.Day2)
                        break;
                }

                bool followedBySecond = false;
                for (int f = idx + 1; f < rawTokens.Count; f++)
                {
                    if (rawTokens[f].Type is DtTokenType.Second1 or DtTokenType.Second2 or DtTokenType.ElapsedSeconds)
                    {
                        followedBySecond = true;
                        break;
                    }
                    if (rawTokens[f].Type is DtTokenType.Year2 or DtTokenType.Year4 or DtTokenType.Day1 or DtTokenType.Day2)
                        break;
                }

                if (precededByHour || followedBySecond)
                {
                    rawTokens[idx] = new DtToken(tok.Type == DtTokenType.Month2 ? DtTokenType.Minute2 : DtTokenType.Minute1, tok.Text);
                }
            }
        }

        return rawTokens;
    }

    private static List<FormatSection> ParseSections(string formatString)
    {
        var rawSections = SplitSections(formatString);
        var parsed = new List<FormatSection>(rawSections.Count);

        foreach (var raw in rawSections)
            parsed.Add(ParseSingleSection(raw));

        return parsed;
    }

    private static List<string> SplitSections(string formatString)
    {
        var sections = new List<string>();
        var current = new StringBuilder();
        bool inQuote = false;
        bool inBracket = false;

        for (int i = 0; i < formatString.Length; i++)
        {
            char ch = formatString[i];
            if (ch == '"')
            {
                inQuote = !inQuote;
                current.Append(ch);
            }
            else if (ch == '[' && !inQuote)
            {
                inBracket = true;
                current.Append(ch);
            }
            else if (ch == ']' && !inQuote)
            {
                inBracket = false;
                current.Append(ch);
            }
            else if (ch == ';' && !inQuote && !inBracket)
            {
                sections.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        sections.Add(current.ToString());
        return sections;
    }

    private static FormatSection ParseSingleSection(string raw)
    {
        var section = new FormatSection();
        string clean = ReadTags(raw.Trim(), section);

        section.RawPattern = clean;

        if (string.Equals(clean, "General", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(clean))
        {
            section.IsGeneral = true;
            return section;
        }

        if (clean.Contains('@'))
        {
            section.IsText = true;
            return section;
        }

        List<PatternChar> chars = Scan(clean, out bool hasElapsedUnit);

        // Check if date / time pattern
        if (hasElapsedUnit || IsDateTimePattern(chars))
        {
            section.IsDateTime = true;
            return section;
        }

        ReadNumericPattern(chars, section);
        return section;
    }

    /// <summary>
    /// Takes the tags off a section: its color, its condition, and the currency and language of
    /// <c>[$€-407]</c>, whose symbol stays in its place as quoted text. Any other tag stays as it is.
    /// </summary>
    private static string ReadTags(string raw, FormatSection section)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < raw.Length)
        {
            int end = raw[i] switch
            {
                '"' => raw.IndexOf('"', i + 1),
                '\\' or '_' or '*' => Math.Min(i + 1, raw.Length - 1),
                '[' => raw.IndexOf(']', i + 1),
                _ => i,
            };
            if (end < 0)
                return sb.Append(raw, i, raw.Length - i).ToString();

            if (raw[i] == '[' && raw[(i + 1)..end].Trim() is var tag && ElapsedUnit(tag) == DtTokenType.Literal)
            {
                bool taken = true;
                if (TryParseColor(tag, out var color))
                {
                    section.Color = color;
                }
                else if (TryParseCondition(tag, out var op, out var thresh))
                {
                    section.ConditionOperator = op;
                    section.ConditionValue = thresh;
                }
                else if (tag.StartsWith('$'))
                {
                    int dash = tag.IndexOf('-');
                    string symbol = (dash >= 0 ? tag[1..dash] : tag[1..]).Replace("\"", string.Empty);
                    if (symbol.Length > 0)
                    {
                        section.CurrencySymbol = symbol;
                        sb.Append('"').Append(symbol).Append('"');
                    }
                    if (dash >= 0)
                        section.NameCulture = CultureOf(tag[(dash + 1)..]) ?? section.NameCulture;
                }
                else
                {
                    taken = false;
                }

                if (taken)
                {
                    i = end + 1;
                    // Space after a tag that shows nothing, at the start, is no part of the format.
                    while (sb.Length == 0 && i < raw.Length && char.IsWhiteSpace(raw[i]))
                        i++;
                    continue;
                }
            }

            sb.Append(raw, i, end - i + 1);
            i = end + 1;
        }
        return sb.ToString();
    }

    /// <summary>
    /// The culture a tag states, as a hexadecimal language identifier (<c>407</c>, whose upper half
    /// may state a calendar and digits) or a name (<c>de-DE</c>). Null for the system's own formats
    /// (<c>F800</c>, <c>F400</c>) and for a language .NET does not know here.
    /// </summary>
    private static CultureInfo? CultureOf(string language)
    {
        int comma = language.IndexOf(',');
        if (comma >= 0)
            language = language[..comma];

        try
        {
            if (uint.TryParse(language, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint identifier))
            {
                int lcid = (int)(identifier & 0xFFFF);
                return lcid is 0 or 0x0400 or 0x0800 or 0x1000 or 0xF400 or 0xF800 ? null : CultureInfo.GetCultureInfo(lcid);
            }
            return language.Contains('-') ? CultureInfo.GetCultureInfo(language, predefinedOnly: true) : null;
        }
        catch (ArgumentException)
        {
            // CultureNotFoundException is one: no such language, or no cultures at all.
            return null;
        }
    }

    /// <summary>Tells the symbols of a section from its quoted, escaped and padding text, without its tags.</summary>
    private static List<PatternChar> Scan(string pattern, out bool hasElapsedUnit)
    {
        var chars = new List<PatternChar>(pattern.Length);
        hasElapsedUnit = false;
        int i = 0;
        while (i < pattern.Length)
        {
            char ch = pattern[i];
            if (ch == '"')
            {
                for (i++; i < pattern.Length && pattern[i] != '"'; i++)
                    chars.Add(new PatternChar(pattern[i], true));
                i++;
            }
            else if (ch == '\\' && i + 1 < pattern.Length)
            {
                chars.Add(new PatternChar(pattern[i + 1], true));
                i += 2;
            }
            else if (ch == '_')
            {
                chars.Add(new PatternChar(' ', true));
                i += 2;
            }
            else if (ch == '*')
            {
                i += 2;
            }
            else if (ch == '[' && pattern.IndexOf(']', i + 1) is var end and >= 0)
            {
                hasElapsedUnit |= ElapsedUnit(pattern.AsSpan(i + 1, end - i - 1).Trim()) != DtTokenType.Literal;
                i = end + 1;
            }
            else
            {
                chars.Add(new PatternChar(ch, false));
                i++;
            }
        }
        return chars;
    }

    private static bool IsDateTimePattern(List<PatternChar> chars) =>
        chars.Any(c => !c.IsLiteral && c.Value is ('y' or 'Y' or 'd' or 'D' or 'h' or 'H' or 's' or 'S')) ||
        (chars.Any(c => c.Is('m') || c.Is('M')) && !chars.Any(c => c.Is('#') || c.Is('0')));

    private static void ReadNumericPattern(List<PatternChar> chars, FormatSection section)
    {
        section.IsPercentage = chars.Any(c => c.Is('%'));

        int first = chars.FindIndex(c => c.IsDigit);
        if (first < 0)
        {
            section.MinIntDigits = 0;
            section.Prefix = TextOf(chars, 0, chars.Count);
            return;
        }

        int last = chars.FindLastIndex(c => c.IsDigit);
        int slash = chars.FindIndex(first, c => c.Is('/'));
        if (slash > 0 && ReadFraction(chars, first, slash, section) is int fractionEnd)
        {
            section.Prefix = TextOf(chars, 0, first);
            section.Suffix = TextOf(chars, fractionEnd, chars.Count);
            return;
        }

        int suffix = last + 1;
        while (suffix < chars.Count && chars[suffix].Is(','))
        {
            section.ScalingCommas++;
            suffix++;
        }

        for (int i = 0; i + 1 < chars.Count; i++)
        {
            if ((chars[i].Is('E') || chars[i].Is('e')) && (chars[i + 1].Is('+') || chars[i + 1].Is('-')))
                section.HasScientific = true;
        }

        int dot = chars.FindIndex(c => c.Is('.'));
        int wholeEnd = dot >= 0 ? dot : last + 1;
        for (int i = first; i < wholeEnd && i <= last; i++)
        {
            section.HasThousandsGrouping |= chars[i].Is(',');
        }
        section.MinIntDigits = chars.Take(wholeEnd).Count(c => c.Is('0'));

        for (int i = dot + 1; dot >= 0 && i < chars.Count && chars[i].IsDigit; i++)
        {
            section.MaxDecDigits++;
            if (chars[i].Is('0'))
                section.MinDecDigits++;
        }

        section.Prefix = TextOf(chars, 0, dot >= 0 && dot < first ? dot : first);
        section.Suffix = TextOf(chars, suffix < chars.Count && chars[suffix].Is('.') ? suffix + 1 : suffix, chars.Count);
    }

    /// <summary>Reads <c># ?/?</c> or <c># ?/8</c>, and answers where it ends; null if the slash makes no fraction.</summary>
    private static int? ReadFraction(List<PatternChar> chars, int first, int slash, FormatSection section)
    {
        int numerator = slash;
        while (numerator > first && chars[numerator - 1].IsDigit)
            numerator--;

        int end = slash + 1;
        while (end < chars.Count && !chars[end].IsLiteral && (chars[end].IsDigit || char.IsAsciiDigit(chars[end].Value)))
            end++;
        if (numerator == slash || end == slash + 1)
            return null;

        string denominator = TextOf(chars, slash + 1, end);
        int stated = 0;
        if (denominator.Any(c => c is >= '1' and <= '9') &&
            !int.TryParse(denominator.Replace("#", "").Replace("?", ""), NumberStyles.None, CultureInfo.InvariantCulture, out stated))
            return null;

        int wholeEnd = numerator;
        while (wholeEnd > first && !chars[wholeEnd - 1].IsDigit)
            wholeEnd--;

        bool hasWhole = wholeEnd > first;
        section.MinIntDigits = hasWhole ? chars.Take(wholeEnd).Count(c => c.Is('0')) : 0;
        section.HasThousandsGrouping = hasWhole && chars.Take(wholeEnd).Any(c => c.Is(','));
        section.Fraction = new FractionPattern(hasWhole, TextOf(chars, wholeEnd, numerator), stated,
            (int)Math.Pow(10, Math.Min(denominator.Length, 4)) - 1);
        return end;
    }

    private static string TextOf(List<PatternChar> chars, int start, int end)
    {
        var sb = new StringBuilder();
        for (int i = start; i < end; i++)
        {
            if (!chars[i].Is(','))
                sb.Append(chars[i].Value);
        }
        return sb.ToString();
    }

    private static string CleanLiteralString(string raw, string? textValue = null)
    {
        var sb = new StringBuilder();
        bool substituted = false;
        int i = 0;
        while (i < raw.Length)
        {
            char c = raw[i];
            if (c == '"')
            {
                i++;
                while (i < raw.Length && raw[i] != '"')
                {
                    sb.Append(raw[i]);
                    i++;
                }
                if (i < raw.Length) i++;
            }
            else if (c == '\\' && i + 1 < raw.Length)
            {
                sb.Append(raw[i + 1]);
                i += 2;
            }
            else if (c == '_')
            {
                sb.Append(' ');
                i += 2; // skip _ and following char
            }
            else if (c == '*')
            {
                i += 2; // skip * and fill char
            }
            else if (c == '@' && textValue is not null)
            {
                sb.Append(textValue);
                substituted = true;
                i++;
            }
            else if (c != ',')
            {
                sb.Append(c);
                i++;
            }
            else
            {
                i++;
            }
        }
        if (!substituted && textValue is not null)
            sb.Append(textValue);

        return sb.ToString();
    }

    private static bool TryParseCondition(string tag, out ConditionOp op, out double thresh)
    {
        op = ConditionOp.Equal;
        thresh = 0;

        var m = Regex.Match(tag, @"^([<>=!]+)\s*(-?[0-9]+(?:\.[0-9]+)?)$");
        if (!m.Success) return false;

        string opStr = m.Groups[1].Value;
        string numStr = m.Groups[2].Value;

        op = opStr switch
        {
            ">" => ConditionOp.Greater,
            ">=" => ConditionOp.GreaterEqual,
            "<" => ConditionOp.Less,
            "<=" => ConditionOp.LessEqual,
            "=" => ConditionOp.Equal,
            "<>" or "!=" => ConditionOp.NotEqual,
            _ => ConditionOp.Equal
        };

        return double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out thresh);
    }

    private static bool TryParseColor(string tag, out BColor color)
    {
        color = default;
        if (string.Equals(tag, "Red", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 255, 0, 0); return true; }
        if (string.Equals(tag, "Green", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 0, 128, 0); return true; }
        if (string.Equals(tag, "Blue", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 0, 0, 255); return true; }
        if (string.Equals(tag, "Yellow", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 255, 255, 0); return true; }
        if (string.Equals(tag, "Cyan", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 0, 255, 255); return true; }
        if (string.Equals(tag, "Magenta", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 255, 0, 255); return true; }
        if (string.Equals(tag, "White", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 255, 255, 255); return true; }
        if (string.Equals(tag, "Black", StringComparison.OrdinalIgnoreCase)) { color = BColor.FromArgb(255, 0, 0, 0); return true; }
        return false;
    }
}
