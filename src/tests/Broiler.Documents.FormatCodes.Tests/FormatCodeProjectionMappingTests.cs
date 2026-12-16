namespace Broiler.Documents.FormatCodes.Tests;

public sealed class FormatCodeProjectionMappingTests
{
    private readonly FormatCodeProjector _projector = new();

    [Fact]
    public void Document_Boundary_Affinity_Selects_Earliest_And_Latest_Code_Carets()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("Hi", new InlineStyle { Bold = true })]);
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        FormatCodeCaret before = projection.MapDocumentPosition(
            RichTextDocument.Start,
            FormatCodeBoundaryAffinity.Before);
        FormatCodeCaret after = projection.MapDocumentPosition(
            RichTextDocument.Start,
            FormatCodeBoundaryAffinity.After);

        Assert.Equal(0, before.TokenIndex);
        Assert.Equal(0, before.OffsetWithinToken);
        Assert.Equal(1, after.TokenIndex);
        Assert.Equal(0, after.OffsetWithinToken);
    }

    [Fact]
    public void Reverse_Lookup_Preserves_Both_Affinities_Across_Many_Paragraphs()
    {
        var paragraph = RichTextParagraph.Create("a", new InlineStyle { Bold = true })
            .Append(RichTextParagraph.Create("b[", new InlineStyle { Italic = true }));
        var document = RichTextDocument.FromParagraphs(Enumerable.Repeat(paragraph, 200));
        FormatCodeProjection projection = FormatCodeProjector.Project(document,
            cancellationToken: TestContext.Current.CancellationToken);

        for (int p = 0; p < document.ParagraphCount; p++)
        {
            RichTextPosition position = document.PositionAt(p, 1);
            var expected = new List<FormatCodeCaret>();
            for (int i = 0; i < projection.Tokens.Count; i++)
            {
                FormatCodeToken token = projection.Tokens[i];
                if (token.SourceBefore == position)
                    expected.Add(new FormatCodeCaret(i, 0, FormatCodeBoundaryAffinity.Before));
                if (token.SourceAfter == position)
                    expected.Add(new FormatCodeCaret(i, token.ProjectedLength, FormatCodeBoundaryAffinity.After));
            }

            var sorted = expected.OrderBy(projection.GetProjectedOffset).ThenBy(caret => caret.TokenIndex).ToArray();
            Assert.Equal(sorted[0], projection.MapDocumentPosition(position, FormatCodeBoundaryAffinity.Before));
            Assert.Equal(sorted[^1], projection.MapDocumentPosition(position, FormatCodeBoundaryAffinity.After));
        }
    }

    [Fact]
    public void Literal_Text_Maps_Linearly_In_Both_Directions()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("abc");
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);
        RichTextPosition afterA = document.PositionRightOf(RichTextDocument.Start);

        FormatCodeCaret caret = projection.MapDocumentPosition(afterA);
        FormatCodeMappedPosition mapped = projection.MapProjectedOffset(1);

        Assert.Equal(0, caret.TokenIndex);
        Assert.Equal(1, caret.OffsetWithinToken);
        Assert.Equal(afterA, mapped.DocumentPosition);
    }

    [Fact]
    public void Expanded_Escape_Maps_First_Half_Before_And_Second_Half_After()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("[");
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RichTextDocument.Start, projection.MapProjectedOffset(0).DocumentPosition);
        Assert.Equal(RichTextDocument.Start, projection.MapProjectedOffset(1).DocumentPosition);
        Assert.Equal(document.End, projection.MapProjectedOffset(2).DocumentPosition);
    }

    [Fact]
    public void Literal_Surrogate_Interior_Collapses_To_The_Model_Boundary()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("😀");
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(RichTextDocument.Start, projection.MapProjectedOffset(1).DocumentPosition);
        Assert.Equal(document.End, projection.MapProjectedOffset(2).DocumentPosition);
    }

    [Fact]
    public void Every_Projected_Offset_Maps_To_A_Valid_Document_Position()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("a[\t]\nb\u2028c");
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        for (int offset = 0; offset <= projection.Text.Length; offset++)
        {
            FormatCodeMappedPosition mapped = projection.MapProjectedOffset(offset);
            Assert.True(document.IsValid(mapped.DocumentPosition), $"Projected offset {offset} was invalid.");
        }
    }

    [Fact]
    public void Empty_Paragraph_And_End_Of_Document_Are_Addressable()
    {
        RichTextDocument document = RichTextDocument.Empty;
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("[Empty Paragraph]", projection.Text);
        Assert.Equal(RichTextDocument.Start, projection.MapProjectedOffset(0).DocumentPosition);
        Assert.Equal(document.End, projection.MapProjectedOffset(projection.Text.Length).DocumentPosition);
        Assert.Equal(0, projection.MapDocumentPosition(document.End).TokenIndex);
    }

    [Fact]
    public void Paragraph_Break_Exposes_Both_Source_Boundaries()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("a\nb");
        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);
        FormatCodeToken boundary = Assert.Single(
            projection.Tokens, token => token.DisplayText == "[Paragraph Break]\n");
        RichTextPosition firstEnd = document.PositionRightOf(RichTextDocument.Start);
        RichTextPosition secondStart = document.PositionRightOf(firstEnd);

        Assert.Equal(firstEnd, boundary.SourceBefore);
        Assert.Equal(secondStart, boundary.SourceAfter);
        Assert.NotNull(boundary.AffectedRange);
    }

    [Fact]
    public void Table_Projection_Preserves_Valid_Mappings_And_Both_Affinities()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("Intro"),
            RichTextParagraph.Create("A1", new InlineStyle { Bold = true }),
            RichTextParagraph.Empty,
            RichTextParagraph.Plain("Nested"),
            RichTextParagraph.Plain("B2"),
            RichTextParagraph.Plain("After"),
        ]).WithTables([
            new DocumentTable(
                1,
                4,
                [
                    new TableRow([new TableCell(1, 1, 0), new TableCell(2, 1, 1)]),
                    new TableRow([
                        new TableCell(3, 1, 0, tables: [
                            new DocumentTable(3, 1, [new TableRow([new TableCell(3, 1, 0)])], [40]),
                        ]),
                        new TableCell(4, 1, 1),
                    ]),
                ],
                [80, 80]),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(projection.Text, string.Concat(projection.Tokens.Select(t => t.DisplayText)));

        for (int offset = 0; offset <= projection.Text.Length; offset++)
        {
            FormatCodeMappedPosition mapped = projection.MapProjectedOffset(offset);
            Assert.True(document.IsValid(mapped.DocumentPosition), $"Projected offset {offset} was invalid.");
        }

        for (int p = 0; p < document.ParagraphCount; p++)
        {
            for (int o = 0; o <= document.Paragraphs[p].Length; o++)
            {
                RichTextPosition position = document.PositionAt(p, o);
                var expected = new List<FormatCodeCaret>();
                for (int i = 0; i < projection.Tokens.Count; i++)
                {
                    FormatCodeToken token = projection.Tokens[i];
                    if (token.SourceBefore == position)
                        expected.Add(new FormatCodeCaret(i, 0, FormatCodeBoundaryAffinity.Before));
                    if (token.SourceAfter == position)
                        expected.Add(new FormatCodeCaret(i, token.ProjectedLength, FormatCodeBoundaryAffinity.After));
                    if (token.Kind == FormatCodeTokenKind.Text &&
                        document.ParagraphIndexAt(position) == document.ParagraphIndexAt(token.SourceBefore) &&
                        document.OffsetAt(position) > document.OffsetAt(token.SourceBefore) &&
                        document.OffsetAt(position) < document.OffsetAt(token.SourceAfter))
                    {
                        int relative = document.OffsetAt(position) - document.OffsetAt(token.SourceBefore);
                        expected.Add(new FormatCodeCaret(i, relative, FormatCodeBoundaryAffinity.Before));
                    }
                }

                var sorted = expected.OrderBy(projection.GetProjectedOffset).ThenBy(c => c.TokenIndex).ToArray();
                Assert.NotEmpty(sorted);
                Assert.Equal(sorted[0], projection.MapDocumentPosition(position, FormatCodeBoundaryAffinity.Before));
                if (expected.Any(c => c.BoundaryAffinity == FormatCodeBoundaryAffinity.After || c.OffsetWithinToken == 0))
                {
                    FormatCodeCaret after = projection.MapDocumentPosition(position, FormatCodeBoundaryAffinity.After);
                    Assert.Equal(projection.GetProjectedOffset(sorted[^1]), projection.GetProjectedOffset(after));
                }
            }
        }

        FormatCodeToken tblDef = Assert.Single(projection.Tokens, t => t.DisplayText.StartsWith("[Table Def:I;", StringComparison.Ordinal));
        Assert.Equal(new RichTextRange(document.PositionAt(1, 0), document.PositionAt(4, 2)), tblDef.AffectedRange);

        FormatCodeToken secondRow = projection.Tokens.Where(t => t.DisplayText == "[TRow]").ElementAt(1);
        Assert.Equal(new RichTextRange(document.PositionAt(3, 0), document.PositionAt(4, 2)), secondRow.AffectedRange);
    }
}
