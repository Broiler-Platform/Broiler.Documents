using System.Collections.Generic;
using Broiler.Documents.Model;
using Broiler.Documents.Model.Spreadsheets;
using Xunit;

namespace Broiler.Documents.Model.Tests;

public sealed class SpreadsheetModelTests
{
    [Fact]
    public void SpreadsheetWorkbook_Converts_To_RichTextDocument_And_Back()
    {
        var cells1 = new List<SpreadsheetCell>
        {
            new(new CellAddress(0, 0), CellValue.FromText("Product")),
            new(new CellAddress(0, 1), CellValue.FromText("Price")),
            new(new CellAddress(1, 0), CellValue.FromText("Widget")),
            new(new CellAddress(1, 1), CellValue.FromNumber(19.99), numberFormat: "$#,##0.00"),
            new(new CellAddress(2, 0), CellValue.FromText("Total")),
            new(new CellAddress(2, 1), CellValue.FromNumber(19.99), formula: "=SUM(B2:B2)")
        };

        var row0 = new SpreadsheetRow(0, cells1.GetRange(0, 2));
        var row1 = new SpreadsheetRow(1, cells1.GetRange(2, 2));
        var row2 = new SpreadsheetRow(2, cells1.GetRange(4, 2));

        var sheet1 = new SpreadsheetWorksheet("Sales", [row0, row1, row2], [100.0, 80.0]);

        var cells2 = new List<SpreadsheetCell>
        {
            new(new CellAddress(0, 0), CellValue.FromText("Note"), columnSpan: 2, rowSpan: 1)
        };
        var sheet2 = new SpreadsheetWorksheet("Notes", [new SpreadsheetRow(0, cells2)]);

        var workbook = new SpreadsheetWorkbook([sheet1, sheet2]);

        Assert.Equal(2, workbook.Sheets.Count);
        Assert.NotNull(workbook["sales"]);
        Assert.NotNull(workbook["notes"]);
        Assert.Equal(3, sheet1.RowCount);
        Assert.Equal(2, sheet1.ColumnCount);
        Assert.Equal("Widget", sheet1[1, 0]?.Value.Text);
        Assert.Equal(19.99, sheet1["B2"]?.Value.Number);

        // Convert to RichTextDocument
        RichTextDocument doc = workbook.ToRichTextDocument();

        Assert.Equal(2, doc.Tables.Count);
        Assert.Equal("Sales", doc.Tables[0].Name);
        Assert.Equal("Notes", doc.Tables[1].Name);
        Assert.Equal("=SUM(B2:B2)", doc.Tables[0].Rows[2].Cells[1].Formula);
        Assert.Equal("$#,##0.00", doc.Tables[0].Rows[1].Cells[1].NumberFormat);

        // Convert back
        SpreadsheetWorkbook restored = SpreadsheetWorkbook.FromRichTextDocument(doc);

        Assert.Equal(2, restored.Sheets.Count);
        Assert.Equal("Sales", restored.Sheets[0].Name);
        Assert.Equal("Notes", restored.Sheets[1].Name);
        Assert.Equal(3, restored.Sheets[0].RowCount);
        Assert.Equal("Widget", restored.Sheets[0][1, 0]?.CachedText);
        Assert.Equal("=SUM(B2:B2)", restored.Sheets[0][2, 1]?.Formula);
        Assert.Equal("$#,##0.00", restored.Sheets[0][1, 1]?.NumberFormat);
    }

    [Fact]
    public void Spreadsheet_Snapshots_Isolate_Constructor_And_Init_Collections()
    {
        var address = new CellAddress(0, 0);
        var range = new CellRangeAddress(address, address);
        var cells = new List<SpreadsheetCell> { new(address, CellValue.FromText("first")) };
        var rows = new List<SpreadsheetRow> { new(0, cells) };
        var widths = new List<double> { 75 };
        var columns = new List<SpreadsheetColumn> { new(0) };
        var ranges = new List<CellRangeAddress> { range };
        var rules = new List<ConditionalFormatRule> { new(ConditionalFormatRuleType.Blanks) };
        var conditions = new List<ConditionalFormat> { new(ranges, rules) };
        var validations = new List<DataValidation>
        {
            new DataValidation(ranges, DataValidationType.WholeNumber) with { Ranges = ranges },
        };
        var values = new List<string> { "first" };
        var filterColumns = new List<SpreadsheetFilterColumn> { new(0, values) };
        var sheet = new SpreadsheetWorksheet("Frozen", rows, widths)
        {
            Columns = columns,
            ConditionalFormats = conditions,
            DataValidations = validations,
            AutoFilter = new SpreadsheetAutoFilter(range, filterColumns),
        };
        var sheets = new List<SpreadsheetWorksheet> { sheet };
        var workbook = new SpreadsheetWorkbook(sheets);

        cells.Clear();
        rows.Clear();
        widths.Clear();
        columns.Clear();
        ranges.Clear();
        rules.Clear();
        conditions.Clear();
        validations.Clear();
        values.Clear();
        filterColumns.Clear();
        sheets.Clear();

        Assert.Same(sheet, Assert.Single(workbook.Sheets));
        Assert.Equal("first", sheet[0, 0]?.Value.Text);
        Assert.Equal(75, Assert.Single(sheet.ColumnWidths));
        Assert.Single(sheet.Columns!);
        ConditionalFormat condition = Assert.Single(sheet.ConditionalFormats!);
        Assert.Equal(range, Assert.Single(condition.Ranges));
        Assert.Single(condition.Rules);
        Assert.Equal(range, Assert.Single(Assert.Single(sheet.DataValidations!).Ranges));
        Assert.Equal("first", Assert.Single(Assert.Single(sheet.AutoFilter.Columns).Values));
    }

    [Fact]
    public void Spreadsheet_Projection_Keeps_Leading_And_Trailing_Empty_Cell_Lines()
    {
        const string text = "\n\nvalue\n";
        var sheet = new SpreadsheetWorksheet("Text", [
            new SpreadsheetRow(0, [new SpreadsheetCell(new CellAddress(0, 0), CellValue.FromText(text))]),
        ]);
        var workbook = new SpreadsheetWorkbook([sheet]);

        var restored = SpreadsheetWorkbook.FromRichTextDocument(workbook.ToRichTextDocument());

        SpreadsheetCell cell = Assert.IsType<SpreadsheetCell>(restored[0][0, 0]);
        Assert.Equal(text, cell.CachedText);
        Assert.Equal(text, cell.Value.Text);
    }

    [Fact]
    public void Table_Free_Spreadsheet_Projection_Keeps_Formatting_And_Existing_Inference()
    {
        InlineStyle font = InlineStyle.Default with { Bold = true };
        var paragraph = RichTextParagraph.Create("001", font, ParagraphStyle.Default with
        {
            Alignment = TextAlignment.Right,
        });
        var document = RichTextDocument.FromParagraphs([paragraph]);

        var workbook = SpreadsheetWorkbook.FromRichTextDocument(document);

        SpreadsheetCell cell = Assert.IsType<SpreadsheetCell>(workbook[0][0, 0]);
        Assert.Equal("001", cell.CachedText);
        Assert.Equal(1d, cell.Value.Number);
        Assert.Equal(TextAlignment.Right, cell.Alignment);
        Assert.Equal(font, cell.Font);
    }

    [Fact]
    public void Table_Free_Spreadsheet_Projection_Preserves_A_Full_Cell_Hyperlink()
    {
        const string target = "https://example.org/";
        var paragraph = RichTextParagraph.Create("label", InlineStyle.Default with { LinkHref = target });
        var mixed = paragraph.Append(RichTextParagraph.Plain(" and unlinked text"));
        var document = RichTextDocument.FromParagraphs([paragraph, mixed]);

        var sheet = SpreadsheetWorkbook.FromRichTextDocument(document)[0];

        Assert.Equal("label", sheet[0, 0]?.Value.Text);
        Assert.Equal(new CellHyperlink(target), sheet[0, 0]?.Hyperlink);
        Assert.Equal("label and unlinked text", sheet[1, 0]?.Value.Text);
        Assert.Null(sheet[1, 0]?.Hyperlink);
    }

    [Fact]
    public void Table_Free_Projection_Does_Not_Apply_A_Mixed_Paragraph_First_Style_To_The_Whole_Cell()
    {
        var paragraph = RichTextParagraph.Create("bold", InlineStyle.Default with { Bold = true })
            .Append(RichTextParagraph.Plain(" plain"));
        var document = RichTextDocument.FromParagraphs([paragraph]);

        var workbook = SpreadsheetWorkbook.FromRichTextDocument(document);

        SpreadsheetCell cell = Assert.IsType<SpreadsheetCell>(workbook[0][0, 0]);
        Assert.Equal("bold plain", cell.CachedText);
        Assert.Equal(InlineStyle.Default, cell.Font);
    }

    [Fact]
    public void AutoFilter_And_HiddenRows_Preserved_In_RichTextDocument_Roundtrip()
    {
        var row0 = new SpreadsheetRow(0, [
            new SpreadsheetCell(new CellAddress(0, 0), CellValue.FromText("Category")),
            new SpreadsheetCell(new CellAddress(0, 1), CellValue.FromText("Value"))
        ]);
        var row1 = new SpreadsheetRow(1, [
            new SpreadsheetCell(new CellAddress(1, 0), CellValue.FromText("A")),
            new SpreadsheetCell(new CellAddress(1, 1), CellValue.FromNumber(10))
        ], hidden: false);
        var row2 = new SpreadsheetRow(2, [
            new SpreadsheetCell(new CellAddress(2, 0), CellValue.FromText("B")),
            new SpreadsheetCell(new CellAddress(2, 1), CellValue.FromNumber(20))
        ], hidden: true);

        var filterRange = new CellRangeAddress(new CellAddress(0, 0), new CellAddress(2, 1));
        var filter = new SpreadsheetAutoFilter(filterRange, [
            new SpreadsheetFilterColumn(0, ["A"], includeBlanks: false)
        ]);

        var sheet = new SpreadsheetWorksheet("Data", [row0, row1, row2])
        {
            AutoFilter = filter
        };
        var workbook = new SpreadsheetWorkbook([sheet]);

        var doc = workbook.ToRichTextDocument();
        Assert.NotNull(doc.Tables[0].AutoFilter);
        Assert.Equal("A1:B3", doc.Tables[0].AutoFilter!.Range.Format());
        Assert.False(doc.Tables[0].Rows[1].IsHidden);
        Assert.True(doc.Tables[0].Rows[2].IsHidden);

        var restored = SpreadsheetWorkbook.FromRichTextDocument(doc);
        var restoredSheet = restored.Sheets[0];
        Assert.NotNull(restoredSheet.AutoFilter);
        Assert.Equal("A1:B3", restoredSheet.AutoFilter!.Range.Format());
        Assert.Single(restoredSheet.AutoFilter.Columns);
        Assert.Equal(0, restoredSheet.AutoFilter.Columns[0].ColumnIndex);
        Assert.Equal(["A"], restoredSheet.AutoFilter.Columns[0].Values);
        Assert.False(restoredSheet.AutoFilter.Columns[0].IncludeBlanks);

        Assert.False(restoredSheet.Rows[1].Hidden);
        Assert.True(restoredSheet.Rows[2].Hidden);
    }
}
