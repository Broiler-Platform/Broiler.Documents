using System.Xml.Linq;
using Broiler.Graphics.Color;

namespace Broiler.Documents.FormatCodes.Tests;

public sealed class FormatCodeProjectorRobustnessTests
{
    private readonly FormatCodeProjector _projector = new();

    [Fact]
    public void Pending_Formatting_Is_A_Separate_Noncanonical_Overlay()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("x");
        var options = new FormatCodeProjectionOptions
        {
            PendingStyle = new FormatCodePendingStyle(
                RichTextDocument.Start,
                new InlineStyle { Bold = true, Italic = true }),
        };

        FormatCodeProjection projection = FormatCodeProjector.Project(document, options, TestContext.Current.CancellationToken);

        Assert.Equal("x", projection.Text);
        Assert.Equal(["[Pending Bold ON]", "[Pending Italic ON]"],
            projection.PendingTokens.Select(token => token.DisplayText));
        Assert.All(projection.PendingTokens, token =>
        {
            Assert.Equal(FormatCodeTokenKind.PendingCode, token.Kind);
            Assert.Equal(0, token.ProjectedLength);
        });
    }

    [Fact]
    public void Empty_Link_Is_Effectively_Default()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("x", new InlineStyle { LinkHref = string.Empty })]);

        Assert.Equal("x", FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken).Text);
    }

    [Fact]
    public void Unknown_And_OutOfDomain_Paragraph_State_Is_Preserved_With_Diagnostics()
    {
        ParagraphStyle style = ParagraphStyle.Default with
        {
            Alignment = (TextAlignment)99,
            ListKind = (ListKind)88,
            IndentLevel = -2,
            LineSpacing = float.NaN,
        };
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("x", InlineStyle.Default, style)]);

        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.StartsWith("[Align UNKNOWN 99][List UNKNOWN 88][Indent -2][Line Spacing NAN]", projection.Text);
        Assert.Contains(projection.Diagnostics, diagnostic => diagnostic.Code == "FC1001");
        Assert.Contains(projection.Diagnostics, diagnostic => diagnostic.Code == "FC1002");
        Assert.Contains(projection.Diagnostics, diagnostic => diagnostic.Code == "FC1003");
        Assert.Contains(projection.Diagnostics, diagnostic => diagnostic.Code == "FC1004");
    }

    [Fact]
    public void Unpaired_Surrogate_Is_Escaped_With_A_Diagnostic()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("a\uD800b");

        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("a\\u{D800}b", projection.Text);
        Assert.Contains(projection.Diagnostics, diagnostic => diagnostic.Code == "FC1005");
    }

    [Fact]
    public void Shapes_Are_Grouped_By_Anchor_And_Keep_Their_Original_Removal_Indices()
    {
        var document = RichTextDocument.FromPlainText("one\ntwo\nthree").WithShapes([
            new DocumentShape(2, 0, 0, 10, 10, geometry: ShapeGeometry.Ellipse),
            new DocumentShape(0, 0, 0, 10, 10, geometry: ShapeGeometry.Line),
            new DocumentShape(5, 0, 0, 10, 10, geometry: ShapeGeometry.Triangle),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(document,
            cancellationToken: TestContext.Current.CancellationToken);

        var removals = projection.Tokens.Select(token => token.EditDescriptor?.RemovalIntent)
            .OfType<RemoveFormatCodeShapeIntent>().ToArray();
        Assert.Equal([1, 0, 2], removals.Select(intent => intent.ShapeIndex));
        Assert.Equal([document.PositionAt(0, 0), document.PositionAt(2, 0), document.PositionAt(2, 0)],
            removals.Select(intent => intent.Range.Start));
    }

    [Fact]
    public void Many_Shapes_Are_Part_Of_The_Background_Projection_Threshold()
    {
        var shape = new DocumentShape(0, 0, 0, 10, 10);
        var document = RichTextDocument.FromPlainText("text").WithShapes(
            Enumerable.Repeat(shape, FormatCodeProjectionPolicy.MaxSynchronousStructuralUnits).ToArray());

        Assert.True(FormatCodeProjectionPolicy.RecommendBackgroundProjection(document));
    }

    [Fact]
    public void Many_Table_Cells_Are_Part_Of_The_Background_Projection_Threshold()
    {
        var rowCount = FormatCodeProjectionPolicy.MaxSynchronousStructuralUnits / 2;
        var rows = new List<TableRow>(rowCount);
        for (int r = 0; r < rowCount; r++)
            rows.Add(new TableRow([new TableCell(0, r == 0 ? 1 : 0, 0), new TableCell(r == 0 ? 1 : 0, 0, 1)]));

        var document = RichTextDocument.Empty.WithTables([new DocumentTable(0, 1, rows)]);
        Assert.True(FormatCodeProjectionPolicy.RecommendBackgroundProjection(document));
    }

    [Fact]
    public void Clearing_All_Table_Text_Leaves_Zero_Paragraph_Cells_Projectable()
    {
        RichTextDocument grid = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("a1"),
            RichTextParagraph.Plain("b1"),
            RichTextParagraph.Plain("a2"),
            RichTextParagraph.Plain("b2"),
        ]).WithTables([
            new DocumentTable(0, 4, [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
            ], [100, 100]),
        ]);
        RichTextDocument cleared = grid.DeleteRange(
            new RichTextRange(grid.PositionAt(0, 0), grid.PositionAt(3, 2))).Document;

        FormatCodeProjection projection = FormatCodeProjector.Project(
            cleared, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Table Def:I;2,100pt,100pt]\n" +
            "[TRow][TCell][TCell]\n" +
            "[TRow][TCell][TCell][Empty Paragraph][Table Off]",
            projection.Text);
        for (int offset = 0; offset <= projection.Text.Length; offset++)
            Assert.True(cleared.IsValid(projection.MapProjectedOffset(offset).DocumentPosition));
    }

    [Fact]
    public void Malformed_Table_Falls_Back_To_Paragraph_Content_Between_Table_Bounds()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("p0"),
            RichTextParagraph.Plain("p1"),
        ]).WithTables([
            new DocumentTable(0, 2, [], [50, 50]),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Table Def:I;2,50pt,50pt]\n" +
            "p0[Paragraph Break]\np1[Table Off]",
            projection.Text);
    }

    [Fact]
    public void Table_Name_Respects_MaxQuotedValueCharacters_Limit()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("a").WithTables([
            new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)])], name: "LongTableName"),
        ]);

        Assert.Throws<FormatCodeProjectionLimitException>(() => FormatCodeProjector.Project(
            document,
            new FormatCodeProjectionOptions { MaxQuotedValueCharacters = 4 },
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Configured_Resource_Limits_Fail_Before_Expansion()
    {
        Assert.Throws<FormatCodeProjectionLimitException>(() => FormatCodeProjector.Project(
            RichTextDocument.FromPlainText("abcd"),
            new FormatCodeProjectionOptions { MaxOutputCharacters = 3 }, TestContext.Current.CancellationToken));

        Assert.Throws<FormatCodeProjectionLimitException>(() => FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs(
                [RichTextParagraph.Create("x", new InlineStyle { Bold = true })]),
            new FormatCodeProjectionOptions { MaxTokens = 1 }, TestContext.Current.CancellationToken));

        Assert.Throws<FormatCodeProjectionLimitException>(() => FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs(
                [RichTextParagraph.Create("x", new InlineStyle { FontFamily = "long" })]),
            new FormatCodeProjectionOptions { MaxQuotedValueCharacters = 3 }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Selected_Shape_Preview_Does_Not_Split_A_Supplementary_Scalar()
    {
        string prefix = new('a', 79);
        var shape = new DocumentShape(0, 0, 0, 10, 10,
            paragraphs: [RichTextParagraph.Plain("  " + prefix + "\U0001F7E5-more")]) { IsTextFrame = true };
        var document = RichTextDocument.FromPlainText("body").WithShapes([shape]);

        FormatCodeProjection result = FormatCodeProjector.Project(document,
            new FormatCodeProjectionOptions { SelectedShape = shape }, TestContext.Current.CancellationToken);

        Assert.Contains("text=\"" + prefix + "…\"", result.Text);
    }

    [Fact]
    public void A_Shape_Preview_Trims_Blank_Text_After_An_Exact_Fit()
    {
        string prefix = new('a', 80);
        var shape = new DocumentShape(0, 0, 0, 10, 10,
            paragraphs: [RichTextParagraph.Plain(prefix), RichTextParagraph.Plain(new string(' ', 1024))])
            { IsTextFrame = true };
        var document = RichTextDocument.FromPlainText("body").WithShapes([shape]);

        FormatCodeProjection result = FormatCodeProjector.Project(document,
            new FormatCodeProjectionOptions { SelectedShape = shape }, TestContext.Current.CancellationToken);

        Assert.Contains("text=\"" + prefix + "\"", result.Text);
    }

    [Fact]
    public void An_Uninterrupted_Literal_Can_Fill_But_Not_Exceed_Its_Output_Limit()
    {
        const int limit = 2048;
        var options = new FormatCodeProjectionOptions { MaxOutputCharacters = limit };
        string exact = new('x', limit);

        FormatCodeProjection result = FormatCodeProjector.Project(RichTextDocument.FromPlainText(exact), options,
            TestContext.Current.CancellationToken);

        Assert.Equal(exact, Assert.Single(result.Tokens).DisplayText);
        Assert.Throws<FormatCodeProjectionLimitException>(() => FormatCodeProjector.Project(
            RichTextDocument.FromPlainText(exact + "x"), options, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Cancellation_Is_Observed()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => FormatCodeProjector.Project(
            RichTextDocument.FromPlainText(new string('x', 1000)),
            cancellationToken: cancellation.Token));
    }

    [Fact]
    public void Equivalent_Normalized_Documents_Have_Identical_Output()
    {
        InlineStyle style = new() { Bold = true, Foreground = BColor.Blue };
        RichTextDocument oneRun = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("ab", style)]);
        RichTextDocument mergedRuns = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("a", style).Append(RichTextParagraph.Create("b", style))]);

        Assert.Equal(FormatCodeProjector.Project(oneRun, cancellationToken: TestContext.Current.CancellationToken).Text, FormatCodeProjector.Project(mergedRuns, cancellationToken: TestContext.Current.CancellationToken).Text);
        Assert.Single(mergedRuns.Paragraphs[0].Runs);
    }

    [Fact]
    public void Deterministic_Randomized_Styles_Project_Identically_When_Rebuilt()
    {
        var random = new Random(0xB01);
        for (int iteration = 0; iteration < 200; iteration++)
        {
            InlineStyle first = RandomStyle(random);
            InlineStyle second = RandomStyle(random);
            RichTextParagraph paragraphOne = RichTextParagraph.Create("left", first)
                .Append(RichTextParagraph.Create("right", second));
            RichTextParagraph paragraphTwo = RichTextParagraph.Create("left", first)
                .Append(RichTextParagraph.Create("right", second));

            FormatCodeProjection projectionOne = FormatCodeProjector.Project(
                RichTextDocument.FromParagraphs([paragraphOne]), cancellationToken: TestContext.Current.CancellationToken);
            FormatCodeProjection projectionTwo = FormatCodeProjector.Project(
                RichTextDocument.FromParagraphs([paragraphTwo]), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(projectionOne.Text, projectionTwo.Text);
            Assert.Equal(
                projectionOne.Tokens.Select(token => token.Kind),
                projectionTwo.Tokens.Select(token => token.Kind));
        }
    }

    [Fact]
    public void Project_References_Only_The_Model_Project_And_No_Platform_Package()
    {
        XDocument project = XDocument.Load(ProjectPath());
        string[] references = [.. project.Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Where(reference => reference is not null)
            .Cast<string>()
            .Select(reference => reference.Replace('\\', '/'))];

        Assert.Equal(["../Broiler.Documents.Model/Broiler.Documents.Model.csproj"], references);
        Assert.Empty(project.Descendants("PackageReference"));

        string[] broilerAssemblies = [.. typeof(FormatCodeProjector).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .Where(name => name.StartsWith("Broiler.", StringComparison.Ordinal))];
        Assert.DoesNotContain(broilerAssemblies, name =>
            name.Contains("UI", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Dom", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Input", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Windows", StringComparison.OrdinalIgnoreCase));
    }

    private static InlineStyle RandomStyle(Random random) => new()
    {
        Bold = random.Next(2) == 1,
        Italic = random.Next(2) == 1,
        Underline = random.Next(2) == 1,
        Strikethrough = random.Next(2) == 1,
        FontFamily = random.Next(3) == 0 ? null : $"Font {random.Next(4)}",
        FontSize = random.Next(3) == 0 ? null : random.Next(8, 32) + 0.5f,
        Foreground = random.Next(3) == 0 ? BColor.Empty : new BColor(
            (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)),
        Background = random.Next(3) == 0 ? BColor.Empty : new BColor(
            (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)),
        LinkHref = random.Next(3) == 0 ? null : $"https://example.test/{random.Next(8)}",
    };

    /// <summary>
    /// Walks up from the test binary to the Formatting Codes project file. The
    /// component's projects live under <c>src</c>, which resolves the same way
    /// standalone and inside the aggregate repository.
    /// </summary>
    private static string ProjectPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(
                directory.FullName,
                "src",
                "Broiler.Documents.FormatCodes",
                "Broiler.Documents.FormatCodes.csproj");
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Formatting Codes project not found.");
    }
}
