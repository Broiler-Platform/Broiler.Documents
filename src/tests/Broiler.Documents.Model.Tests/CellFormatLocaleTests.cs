using System;
using System.Globalization;
using Broiler.Documents.Model;
using Xunit;

namespace Broiler.Documents.Model.Tests;

/// <summary>Number formats and number text as they come from other languages than English.</summary>
public class CellFormatLocaleTests
{
    private static string Show(double value, string format, string culture = "") =>
        CellNumberFormatter.Format(value, format, CultureInfo.GetCultureInfo(culture)).Text;

    [Theory]
    [InlineData(1234567.5, "#,##0.00 [$€-407]", "", "1,234,567.50 €")]
    [InlineData(1234567.5, "#,##0.00 [$€-407]", "de-DE", "1.234.567,50 €")]
    [InlineData(-1234.5, "#,##0.00 [$€-407]", "de-DE", "-1.234,50 €")]
    [InlineData(-1234.5, "#,##0.00\\ [$€-407];[Red]\\-#,##0.00\\ [$€-407]", "de-DE", "-1.234,50 €")]
    [InlineData(1234.5, "[$€-407] #,##0.00", "", "€ 1,234.50")]
    [InlineData(1234.5, "[$$-409]#,##0.00", "", "$1,234.50")]
    [InlineData(-1234.5, "[$$-409]#,##0.00", "", "-$1,234.50")]
    [InlineData(1234.5, "[$USD] #,##0.00", "", "USD 1,234.50")]
    [InlineData(1234.5, "[$Fr.-807] #,##0.00", "", "Fr. 1,234.50")]
    [InlineData(1234.5, "#,##0.00 [$kr-41D]", "", "1,234.50 kr")]
    public void A_Currency_Tag_Shows_Its_Symbol_Where_It_Stands(double value, string format, string culture, string expected)
    {
        var shown = CellNumberFormatter.Format(value, format, CultureInfo.GetCultureInfo(culture));

        Assert.Equal(expected, shown.Text);
        Assert.Equal(CellDataType.Currency, shown.InferredType);
    }

    [Theory]
    [InlineData("[$-407]dddd, d. mmmm yyyy", "", "Donnerstag, 1. Januar 2026")]
    [InlineData("[$-407]dddd, d. mmmm yyyy", "fr-FR", "Donnerstag, 1. Januar 2026")]
    [InlineData("[$-de-DE]mmmm", "", "Januar")]
    [InlineData("[$-en-US,1]mmmm", "de-DE", "January")]
    [InlineData("[$-10407]mmmm", "", "Januar")]
    [InlineData("[$-F800]dddd, mmmm dd, yyyy", "de-DE", "Donnerstag, Januar 01, 2026")]
    [InlineData("[$-FFFE]mmmm", "", "January")]
    [InlineData("[$-xx-nowhere]mmmm", "", "January")]
    public void A_Language_Tag_Names_Months_And_Days(string format, string culture, string expected) =>
        Assert.Equal(expected, Show(46023.75, format, culture));

    [Theory]
    [InlineData(1234567.5, "# ?/?", "1234567 1/2")]
    [InlineData(-1.25, "# ?/?", "-1 1/4")]
    [InlineData(0.5, "# ?/?", "1/2")]
    [InlineData(0.5, "0 ?/?", "0 1/2")]
    [InlineData(5, "# ?/?", "5")]
    [InlineData(0, "# ?/?", "0")]
    [InlineData(0.99, "# ?/?", "1")]
    [InlineData(3.14159265358979, "# ?/?", "3 1/7")]
    [InlineData(3.14159265358979, "# ??/??", "3 14/99")]
    [InlineData(3.14159265358979, "# ???/???", "3 16/113")]
    [InlineData(2.5, "?/?", "5/2")]
    [InlineData(1.5, "# ?/8", "1 4/8")]
    [InlineData(1.3, "# ??/100", "1 30/100")]
    [InlineData(1234.5, "#,##0 ?/?", "1,234 1/2")]
    [InlineData(1.5, "# ?/?\" in\"", "1 1/2 in")]
    public void A_Fraction_Format_Shows_The_Closest_Fraction(double value, string format, string expected) =>
        Assert.Equal(expected, Show(value, format));

    [Theory]
    [InlineData(83.4, "mm:ss.0", "", "01:23.4")]
    [InlineData(83.4, "mm:ss.0", "de-DE", "01:23,4")]
    [InlineData(83.456, "mm:ss.000", "", "01:23.456")]
    [InlineData(59.96, "mm:ss.0", "", "01:00.0")]
    [InlineData(3661.25, "[h]:mm:ss.00", "", "1:01:01.25")]
    [InlineData(3599.96, "[h]:mm:ss.0", "", "1:00:00.0")]
    [InlineData(83.4, "[ss].0", "", "83.4")]
    [InlineData(83.4, "mm:ss", "", "01:23")]
    public void Parts_Of_A_Second_Are_Shown_And_Rounded(double seconds, string format, string culture, string expected) =>
        Assert.Equal(expected, Show(45592 + seconds / 86400 - (format.Contains('[') ? 45592 : 0), format, culture));

    [Theory]
    [InlineData(1234567.5, "General", "de-DE", "1234567,5")]
    [InlineData(1234567.5, null, "", "1234567.5")]
    [InlineData(-42, "General", "de-DE", "-42")]
    [InlineData(1234567.5, "#,##0.00", "en-IN", "12,34,567.50")]
    [InlineData(1234567.5, "#,##0.00", "de-DE", "1.234.567,50")]
    [InlineData(123, "#,##0", "en-IN", "123")]
    public void Numbers_Take_The_Separators_And_Groups_Of_The_Culture(double value, string? format, string culture, string expected) =>
        Assert.Equal(expected, CellNumberFormatter.Format(value, format, CultureInfo.GetCultureInfo(culture)).Text);

    [Theory]
    [InlineData(-12345, "0.00E+00", "-1.23E+04")]
    [InlineData(5, "\"No. \"0.00", "No. 5.00")]
    [InlineData(5, "0.0\" per day\"", "5.0 per day")]
    [InlineData(5, "0\\ \\d", "5 d")]
    [InlineData(5, "#,##0\\ _D_M", "5   ")]
    [InlineData(0.5, ".00", ".50")]
    [InlineData(1500000, "#,##0.0,,\" M\"", "1.5 M")]
    public void Quoted_And_Escaped_Text_Is_No_Part_Of_The_Pattern(double value, string format, string expected) =>
        Assert.Equal(expected, Show(value, format));

    [Theory]
    [InlineData("1,5", "", null)]
    [InlineData("1,5", "de-DE", 1.5)]
    [InlineData("-1,25", "de-DE", -1.25)]
    [InlineData("0,500", "de-DE", 0.5)]
    [InlineData("1.234,56", "de-DE", 1234.56)]
    [InlineData("1,5%", "de-DE", 0.015)]
    [InlineData("1,5", "en-US", null)]
    [InlineData("1,2345", "", null)]
    [InlineData("1,234", "", 1234.0)]
    [InlineData("1,234,567.89", "", 1234567.89)]
    [InlineData("12,34,567", "", 1234567.0)]
    [InlineData("$1,250.50", "", 1250.5)]
    [InlineData("1.5", "de-DE", 1.5)]
    // As before: what the invariant culture reads as a number is that number everywhere.
    [InlineData("1.234", "de-DE", 1.234)]
    public void Text_With_A_Decimal_Comma_Is_Not_Read_As_Groups(string text, string culture, double? expected)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

            CellValue value = CellValue.Parse(text);

            if (expected is double number)
            {
                Assert.Equal(number, value.Number, 10);
            }
            else
            {
                Assert.Equal(CellValue.FromText(text), value);
                Assert.False(value.AsDouble(out _));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Coercion_Reads_With_The_Culture_It_Is_Given()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");

        Assert.True(CellCoercion.TryCoerceToDouble("1,5", out double comma, german));
        Assert.Equal(1.5, comma);
        Assert.True(CellCoercion.TryCoerceToDouble("1.5", out double point, german));
        Assert.Equal(1.5, point);
        Assert.True(CellCoercion.TryCoerceToDouble("27.10.2024", out double date, german));
        Assert.Equal(CellDateSerial.ToSerial(new DateTime(2024, 10, 27)), date);

        // No number, and no fifth of January either.
        Assert.False(CellCoercion.TryCoerceToDouble("1,5", out _));
        Assert.False(CellCoercion.TryCoerceToDateTime("1,5", out _));
        Assert.Equal(CellDataType.Text, CellCoercion.InferDataType("1,5"));
        Assert.Equal(CellDataType.Decimal, CellCoercion.InferDataType("1,5", german));
        Assert.Equal(CellDataType.Integer, CellCoercion.InferDataType("1.234.567", german));
    }
}
