using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;

namespace Broiler.Documents.FormatCodes;

/// <summary>Projects normalized Broiler rich-text state into grammar-version 1 tokens.</summary>
public sealed class FormatCodeProjector
{
    private const int InlinePropertyCount = 14;

    public static FormatCodeProjection Project(RichTextDocument document, FormatCodeProjectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= FormatCodeProjectionOptions.Default;
        ValidateOptions(options);

        var builder = new ProjectionBuilder(document, options, cancellationToken);
        Dictionary<int, List<int>> shapeIndices = IndexShapes(document, options, cancellationToken);
        var tableCounter = new TableCounter();
        EmitParagraphRange(
            builder,
            document,
            document.Tables,
            0,
            document.ParagraphCount,
            shapeIndices,
            tableCounter,
            cancellationToken);

        FormatCodeProjection canonical = builder.Build([]);
        if (options.PendingStyle is not FormatCodePendingStyle pending)
            return canonical;
        if (!document.IsValid(pending.Caret))
            throw new ArgumentOutOfRangeException(nameof(options), "Pending caret is not valid for the document.");

        IReadOnlyList<FormatCodeToken> pendingTokens = BuildPendingTokens(canonical, document, pending, options);
        return new FormatCodeProjection(
            document,
            canonical.Text,
            canonical.Tokens,
            pendingTokens,
            canonical.Diagnostics);
    }

    private static void EmitParagraphStyle(
        ProjectionBuilder builder,
        ParagraphStyle style,
        RichTextPosition boundary,
        RichTextRange paragraphRange)
    {
        if (style.Alignment != TextAlignment.Left)
        {
            string value = style.Alignment switch
            {
                TextAlignment.Center => "CENTER",
                TextAlignment.Right => "RIGHT",
                TextAlignment.Justify => "JUSTIFY",
                _ => $"UNKNOWN {((int)style.Alignment).ToString(CultureInfo.InvariantCulture)}",
            };
            builder.AddToken(
                FormatCodeTokenKind.ParagraphCode,
                $"[Align {value}]",
                boundary,
                boundary,
                paragraphRange,
                FormatCodeMappingMode.Boundary,
                ParagraphDescriptor(FormatCodeProperty.Alignment, paragraphRange,
                    ParagraphStyleDelta.WithAlignment(TextAlignment.Left)));
            if (style.Alignment is not TextAlignment.Center and
                not TextAlignment.Right and not TextAlignment.Justify)
                builder.AddDiagnostic("FC1001", "Unknown text-alignment value was projected numerically.", paragraphRange);
        }

        if (style.ListKind != ListKind.None)
        {
            string value = style.ListKind switch
            {
                ListKind.Bullet => "BULLET",
                ListKind.Numbered => "NUMBERED",
                _ => $"UNKNOWN {((int)style.ListKind).ToString(CultureInfo.InvariantCulture)}",
            };
            builder.AddToken(
                FormatCodeTokenKind.ParagraphCode,
                $"[List {value}]",
                boundary,
                boundary,
                paragraphRange,
                FormatCodeMappingMode.Boundary,
                ParagraphDescriptor(FormatCodeProperty.ListKind, paragraphRange,
                    ParagraphStyleDelta.WithListKind(ListKind.None)));
            if (style.ListKind is not ListKind.Bullet and not ListKind.Numbered)
                builder.AddDiagnostic("FC1002", "Unknown list-kind value was projected numerically.", paragraphRange);
        }

        AddParagraphNumber(builder, "Indent", FormatCodeProperty.IndentLevel,
            style.IndentLevel, 0, boundary, paragraphRange);
        AddParagraphNumber(builder, "Line Spacing", FormatCodeProperty.LineSpacing,
            style.LineSpacing, 1f, boundary, paragraphRange);
        AddParagraphNumber(builder, "Space Before", FormatCodeProperty.SpacingBefore,
            style.SpacingBefore, 0f, boundary, paragraphRange);
        AddParagraphNumber(builder, "Space After", FormatCodeProperty.SpacingAfter,
            style.SpacingAfter, 0f, boundary, paragraphRange);

        // A flag rather than a number, so it projects as its presence. The code
        // is emitted only when the break is asked for, which is the same rule
        // every paragraph code above follows: the projection states what differs
        // from the default and stays silent about what does not.
        if (style.PageBreakBefore)
        {
            builder.AddToken(
                FormatCodeTokenKind.ParagraphCode,
                "[Page Break]",
                boundary,
                boundary,
                paragraphRange,
                FormatCodeMappingMode.Boundary,
                ParagraphDescriptor(FormatCodeProperty.PageBreakBefore, paragraphRange,
                    new ParagraphStyleDelta { PageBreakBefore = false }));
        }

        if (style.IndentLevel < 0 || style.LineSpacing <= 0 ||
            style.SpacingBefore < 0 || style.SpacingAfter < 0)
        {
            builder.AddDiagnostic("FC1003", "Out-of-domain paragraph metrics were preserved in canonical output.", paragraphRange);
        }
    }

    private static void AddParagraphNumber(
        ProjectionBuilder builder,
        string name,
        FormatCodeProperty property,
        int value,
        int defaultValue,
        RichTextPosition boundary,
        RichTextRange paragraphRange)
    {
        if (value == defaultValue)
            return;
        builder.AddToken(
            FormatCodeTokenKind.ParagraphCode,
            $"[{name} {value.ToString(CultureInfo.InvariantCulture)}]",
            boundary,
            boundary,
            paragraphRange,
            FormatCodeMappingMode.Boundary,
            ParagraphDescriptor(property, paragraphRange,
                new ParagraphStyleDelta { IndentLevel = defaultValue }));
    }

    private static void AddParagraphNumber(
        ProjectionBuilder builder,
        string name,
        FormatCodeProperty property,
        float value,
        float defaultValue,
        RichTextPosition boundary,
        RichTextRange paragraphRange)
    {
        if (value.Equals(defaultValue))
            return;
        builder.AddToken(
            FormatCodeTokenKind.ParagraphCode,
            $"[{name} {FormatNumber(value)}]",
            boundary,
            boundary,
            paragraphRange,
            FormatCodeMappingMode.Boundary,
            ParagraphDescriptor(property, paragraphRange, property switch
            {
                FormatCodeProperty.LineSpacing => new ParagraphStyleDelta { LineSpacing = defaultValue },
                FormatCodeProperty.SpacingBefore => new ParagraphStyleDelta { SpacingBefore = defaultValue },
                FormatCodeProperty.SpacingAfter => new ParagraphStyleDelta { SpacingAfter = defaultValue },
                _ => throw new ArgumentOutOfRangeException(nameof(property)),
            }));
        if (!float.IsFinite(value))
            builder.AddDiagnostic("FC1004", "A non-finite paragraph metric was projected canonically.", paragraphRange);
    }

    private static void EmitInlineTransition(
        ProjectionBuilder builder,
        InlineStyle from,
        InlineStyle to,
        RichTextPosition boundary,
        RichTextRange closingRange,
        RichTextRange openingRange)
    {
        for (int property = InlinePropertyCount - 1; property >= 0; property--)
        {
            if (InlinePropertyChanged(property, from, to) && InlinePropertyIsActive(property, from))
            {
                builder.AddToken(
                    FormatCodeTokenKind.InlineCode,
                    InlineCloseToken(property),
                    boundary,
                    boundary,
                    closingRange,
                    FormatCodeMappingMode.Boundary,
                    InlineDescriptor(property, closingRange));
            }
        }

        for (int property = 0; property < InlinePropertyCount; property++)
        {
            if (InlinePropertyChanged(property, from, to) && InlinePropertyIsActive(property, to))
            {
                builder.AddToken(
                    FormatCodeTokenKind.InlineCode,
                    InlineOpenToken(property, to, builder),
                    boundary,
                    boundary,
                    openingRange,
                    FormatCodeMappingMode.Boundary,
                    InlineDescriptor(property, openingRange));
                if (property == 5 && to.FontSize is float size && !float.IsFinite(size))
                {
                    builder.AddDiagnostic(
                        "FC1006",
                        "A non-finite inline font size was projected canonically.",
                        openingRange);
                }
            }
        }
    }

    private static void EmitContent(
        ProjectionBuilder builder,
        string text,
        int paragraphIndex,
        int start,
        int length,
        bool note = false,
        InlineImage? image = null)
    {
        int end = start + length;
        int offset = start;
        while (offset < end)
        {
            builder.CancellationToken.ThrowIfCancellationRequested();
            int literalStart = offset;
            int remaining = builder.RemainingOutputCharacters;
            while (offset < end && !RequiresSpecialToken(text, offset))
            {
                int scanned = offset - literalStart;
                if (scanned == remaining)
                    throw builder.OutputLimitException();
                if ((scanned & 1023) == 0)
                    builder.CancellationToken.ThrowIfCancellationRequested();

                offset++;
            }

            if (offset > literalStart)
            {
                RichTextPosition before = new(paragraphIndex, literalStart);
                RichTextPosition after = new(paragraphIndex, offset);
                builder.AddToken(
                    FormatCodeTokenKind.Text,
                    text[literalStart..offset],
                    before,
                    after,
                    new RichTextRange(before, after),
                    FormatCodeMappingMode.Linear);
            }

            if (offset >= end)
                break;

            char character = text[offset];
            RichTextPosition sourceBefore = new(paragraphIndex, offset);
            RichTextPosition sourceAfter = new(paragraphIndex, offset + 1);
            var affected = new RichTextRange(sourceBefore, sourceAfter);
            switch (character)
            {
                case '\t':
                    builder.AddToken(FormatCodeTokenKind.StructureCode, "[Tab]", sourceBefore, sourceAfter,
                        affected, FormatCodeMappingMode.Expanded,
                        StructureDescriptor(FormatCodeProperty.Tab, affected));
                    break;
                case '\u2028':
                    builder.AddToken(FormatCodeTokenKind.StructureCode, "[Line Break]", sourceBefore, sourceAfter,
                        affected, FormatCodeMappingMode.Expanded,
                        StructureDescriptor(FormatCodeProperty.LineBreak, affected));
                    break;
                case InlineImage.Placeholder when note:
                    // The character a footnote or endnote citation occupies,
                    // which holds the note. Removing it removes the note.
                    builder.AddToken(FormatCodeTokenKind.StructureCode, "[Note]", sourceBefore, sourceAfter,
                        affected, FormatCodeMappingMode.Expanded,
                        StructureDescriptor(FormatCodeProperty.Note, affected));
                    break;
                case InlineImage.Placeholder:
                    // The character an image occupies. Removing the token
                    // removes that character, which is what deletes the picture.
                    string imageTag = image is not null &&
                        builder.Options.SelectedRange is { } selected &&
                        selected.Start == affected.Start && selected.End == affected.End
                        ? FormatImageTag("Image", image, image.Width, image.Height, builder.Options)
                        : "[Image]";
                    builder.AddToken(FormatCodeTokenKind.StructureCode, imageTag, sourceBefore, sourceAfter,
                        affected, FormatCodeMappingMode.Expanded,
                        StructureDescriptor(FormatCodeProperty.Image, affected));
                    break;
                case '\\':
                    builder.AddToken(FormatCodeTokenKind.Escape, "\\\\", sourceBefore, sourceAfter, affected, FormatCodeMappingMode.Expanded);
                    break;
                case '[':
                    builder.AddToken(FormatCodeTokenKind.Escape, "\\[", sourceBefore, sourceAfter, affected, FormatCodeMappingMode.Expanded);
                    break;
                case ']':
                    builder.AddToken(FormatCodeTokenKind.Escape, "\\]", sourceBefore, sourceAfter, affected, FormatCodeMappingMode.Expanded);
                    break;
                default:
                    builder.AddToken(
                        FormatCodeTokenKind.Escape,
                        $"\\u{{{((int)character).ToString("X4", CultureInfo.InvariantCulture)}}}",
                        sourceBefore,
                        sourceAfter,
                        affected,
                        FormatCodeMappingMode.Expanded);
                    if (char.IsSurrogate(character))
                        builder.AddDiagnostic("FC1005", "An unpaired UTF-16 surrogate was escaped.", affected);
                    break;
            }

            offset++;
        }
    }

    private static bool RequiresSpecialToken(string text, int index)
    {
        char character = text[index];
        if (character is '\t' or '\u2028' or InlineImage.Placeholder or '\\' or '[' or ']')
            return true;
        if (char.IsHighSurrogate(character))
            return index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]);
        if (char.IsLowSurrogate(character))
            return index == 0 || !char.IsHighSurrogate(text[index - 1]);

        UnicodeCategory category = char.GetUnicodeCategory(character);
        return category is UnicodeCategory.Control or UnicodeCategory.Format or
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }

    private static List<FormatCodeToken> BuildPendingTokens(
        FormatCodeProjection canonical,
        RichTextDocument document,
        FormatCodePendingStyle pending,
        FormatCodeProjectionOptions options)
    {
        InlineStyle current = document.InlineStyleAt(pending.Caret);
        FormatCodeCaret caret = canonical.MapDocumentPosition(pending.Caret, FormatCodeBoundaryAffinity.After);
        int projectedStart = canonical.GetProjectedOffset(caret);
        var range = RichTextRange.Caret(pending.Caret);
        var result = new List<FormatCodeToken>();

        for (int property = 0; property < InlinePropertyCount; property++)
        {
            if (!InlinePropertyChanged(property, current, pending.Style))
                continue;

            string canonicalToken = InlinePropertyIsActive(property, pending.Style)
                ? InlineOpenToken(property, pending.Style, options)
                : InlineCloseToken(property);
            string display = $"[Pending {canonicalToken[1..^1]}]";
            if (canonical.Tokens.Count + result.Count >= options.MaxTokens)
                throw new FormatCodeProjectionLimitException($"Token count exceeds limit {options.MaxTokens}.");
            result.Add(new FormatCodeToken(
                FormatCodeTokenKind.PendingCode,
                display,
                projectedStart,
                0,
                pending.Caret,
                pending.Caret,
                range,
                FormatCodeEditCapabilities.Navigate | FormatCodeEditCapabilities.ChangeFormatting,
                InlineDescriptor(property, range),
                FormatCodeMappingMode.Boundary));
        }

        return result;
    }

    private static bool InlinePropertyChanged(int property, InlineStyle left, InlineStyle right) => property switch
    {
        0 => left.Bold != right.Bold,
        1 => left.Italic != right.Italic,
        2 => left.Underline != right.Underline,
        3 => left.Strikethrough != right.Strikethrough,
        4 => !string.Equals(left.FontFamily, right.FontFamily, StringComparison.Ordinal),
        5 => !Nullable.Equals(left.FontSize, right.FontSize),
        6 => left.Foreground != right.Foreground,
        7 => left.Background != right.Background,
        8 => !string.Equals(NormalizeLink(left.LinkHref), NormalizeLink(right.LinkHref), StringComparison.Ordinal),
        9 => left.Capitalization != right.Capitalization,
        10 => left.Hidden != right.Hidden,
        11 => left.Shift != right.Shift,
        12 => left.Language != right.Language,
        13 => left.CharacterStyle != right.CharacterStyle,
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    private static FormatCodeTokenEditDescriptor InlineDescriptor(int property, RichTextRange range)
    {
        InlineStyleDelta delta = property switch
        {
            0 => InlineStyleDelta.ToggleBold(false),
            1 => InlineStyleDelta.ToggleItalic(false),
            2 => InlineStyleDelta.ToggleUnderline(false),
            3 => InlineStyleDelta.ToggleStrikethrough(false),
            4 => InlineStyleDelta.WithFontFamily(null),
            5 => InlineStyleDelta.WithFontSize(null),
            6 => InlineStyleDelta.WithForeground(BColor.Empty),
            7 => InlineStyleDelta.WithBackground(BColor.Empty),
            8 => InlineStyleDelta.WithLink(null),
            9 => InlineStyleDelta.WithCapitalization(TextCapitalization.None),
            10 => InlineStyleDelta.WithHidden(false),
            11 => InlineStyleDelta.WithBaselineShift(null),
            12 => InlineStyleDelta.WithLanguage(null),
            13 => InlineStyleDelta.WithCharacterStyle(null),
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };
        return new FormatCodeTokenEditDescriptor(
            property switch
            {
                10 => FormatCodeProperty.Hidden,
                11 => FormatCodeProperty.BaselineShift,
                12 => FormatCodeProperty.Language,
                13 => FormatCodeProperty.CharacterStyle,
                _ => (FormatCodeProperty)((int)FormatCodeProperty.Bold + property),
            },
            new ApplyFormatCodeInlineIntent(range, delta));
    }

    private static FormatCodeTokenEditDescriptor ParagraphDescriptor(
        FormatCodeProperty property,
        RichTextRange range,
        ParagraphStyleDelta delta) =>
        new(property, new ApplyFormatCodeParagraphIntent(range, delta));

    private static readonly (int Value, string Symbol)[] RomanNumerals =
    [
        (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
        (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
        (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
    ];

    private sealed class TableCounter
    {
        public int Next() => ++_count;
        private int _count;
    }

    private static void EmitParagraphRange(
        ProjectionBuilder builder,
        RichTextDocument document,
        IReadOnlyList<DocumentTable> tables,
        int startParagraph,
        int endParagraph,
        Dictionary<int, List<int>> shapeIndices,
        TableCounter tableCounter,
        CancellationToken cancellationToken)
    {
        int p = startParagraph;
        while (p < endParagraph)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DocumentTable? table = FindTableStartingAt(tables, p, endParagraph);
            if (table is not null)
            {
                EmitTable(builder, document, table, endParagraph, shapeIndices, tableCounter, cancellationToken);
                p = Math.Min(table.ParagraphEnd, endParagraph);
            }
            else
            {
                EmitSingleParagraph(builder, document, p, shapeIndices, cancellationToken);
                p++;
            }

            if (p < endParagraph)
                EmitParagraphBreak(builder, document, p - 1);
        }
    }

    private static void EmitSingleParagraph(
        ProjectionBuilder builder,
        RichTextDocument document,
        int paragraphIndex,
        Dictionary<int, List<int>> shapeIndices,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RichTextParagraph paragraph = document.Paragraphs[paragraphIndex];
        RichTextPosition paragraphStart = new(paragraphIndex, 0);
        RichTextPosition paragraphEnd = new(paragraphIndex, paragraph.Length);
        var paragraphRange = new RichTextRange(paragraphStart, paragraphEnd);

        EmitParagraphStyle(builder, paragraph.Style, paragraphStart, paragraphRange);
        if (shapeIndices.TryGetValue(paragraphIndex, out List<int>? shapes))
            EmitAnchoredShapes(builder, document, shapes, paragraphStart);

        InlineStyle previousStyle = InlineStyle.Default;
        RichTextRange previousRange = RichTextRange.Caret(paragraphStart);
        int offset = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RichTextPosition runStart = new(paragraphIndex, offset);
            RichTextPosition runEnd = new(paragraphIndex, offset + run.Length);
            var currentRange = new RichTextRange(runStart, runEnd);

            EmitInlineTransition(
                builder,
                previousStyle,
                run.Style,
                runStart,
                previousRange,
                currentRange);
            EmitContent(builder, paragraph.Text, paragraphIndex, offset, run.Length, run.Style.IsNote, run.Style.Image);

            previousStyle = run.Style;
            previousRange = currentRange;
            offset += run.Length;
        }

        EmitInlineTransition(
            builder,
            previousStyle,
            InlineStyle.Default,
            paragraphEnd,
            previousRange,
            RichTextRange.Caret(paragraphEnd));

        if (paragraph.Length == 0)
        {
            builder.AddToken(
                FormatCodeTokenKind.StructureCode,
                "[Empty Paragraph]",
                paragraphStart,
                paragraphStart,
                RichTextRange.Caret(paragraphStart),
                FormatCodeMappingMode.Boundary);
        }
    }

    private static void EmitParagraphBreak(ProjectionBuilder builder, RichTextDocument document, int paragraphIndex)
    {
        RichTextPosition paragraphEnd = new(paragraphIndex, document.Paragraphs[paragraphIndex].Length);
        RichTextPosition nextStart = new(paragraphIndex + 1, 0);
        builder.AddToken(
            FormatCodeTokenKind.StructureCode,
            "[Paragraph Break]\n",
            paragraphEnd,
            nextStart,
            new RichTextRange(paragraphEnd, nextStart),
            FormatCodeMappingMode.Expanded,
            StructureDescriptor(
                FormatCodeProperty.ParagraphBreak,
                new RichTextRange(paragraphEnd, nextStart)));
    }

    private static DocumentTable? FindTableStartingAt(IReadOnlyList<DocumentTable> tables, int paragraphIndex, int endParagraph)
    {
        for (int i = 0; i < tables.Count; i++)
        {
            DocumentTable candidate = tables[i];
            if (candidate.ParagraphIndex == paragraphIndex && candidate.ParagraphCount > 0 && candidate.ParagraphIndex < endParagraph)
                return candidate;
        }
        return null;
    }

    private static void EmitTable(
        ProjectionBuilder builder,
        RichTextDocument document,
        DocumentTable table,
        int maxParagraph,
        Dictionary<int, List<int>> shapeIndices,
        TableCounter tableCounter,
        CancellationToken cancellationToken)
    {
        int tableEnd = Math.Min(table.ParagraphEnd, maxParagraph);
        int tableNumber = tableCounter.Next();
        RichTextPosition tableStart = new(table.ParagraphIndex, 0);
        int lastPara = Math.Max(table.ParagraphIndex, tableEnd - 1);
        RichTextPosition tableEndPos = new(lastPara, document.Paragraphs[lastPara].Length);
        var tableRange = new RichTextRange(tableStart, tableEndPos);

        string tblDef = FormatTableDefTag(table, tableNumber, builder.Options);
        builder.AddToken(
            FormatCodeTokenKind.StructureCode,
            tblDef,
            tableStart,
            tableStart,
            tableRange,
            FormatCodeMappingMode.Boundary);
        builder.AddToken(
            FormatCodeTokenKind.StructureCode,
            "\n",
            tableStart,
            tableStart,
            tableRange,
            FormatCodeMappingMode.Boundary);

        if (!IsWellFormedTable(table, maxParagraph))
        {
            EmitParagraphRange(builder, document, [], table.ParagraphIndex, tableEnd, shapeIndices, tableCounter, cancellationToken);
            builder.AddToken(
                FormatCodeTokenKind.StructureCode,
                "[Table Off]",
                tableEndPos,
                tableEndPos,
                tableRange,
                FormatCodeMappingMode.Boundary);
            return;
        }

        RichTextPosition currentPosition = tableStart;
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TableRow row = table.Rows[rowIndex];
            RichTextRange rowRange = ComputeRowRange(document, row, currentPosition);

            if (rowIndex > 0)
            {
                RichTextPosition nextRowStart = FindRowFirstPosition(row, currentPosition);
                if (nextRowStart > currentPosition)
                {
                    builder.AddToken(
                        FormatCodeTokenKind.StructureCode,
                        "\n",
                        currentPosition,
                        nextRowStart,
                        new RichTextRange(currentPosition, nextRowStart),
                        FormatCodeMappingMode.Expanded);
                    currentPosition = nextRowStart;
                }
                else
                {
                    builder.AddToken(
                        FormatCodeTokenKind.StructureCode,
                        "\n",
                        currentPosition,
                        currentPosition,
                        rowRange,
                        FormatCodeMappingMode.Boundary);
                }
            }

            builder.AddToken(
                FormatCodeTokenKind.StructureCode,
                FormatRowTag(row),
                currentPosition,
                currentPosition,
                rowRange,
                FormatCodeMappingMode.Boundary);

            foreach (TableCell cell in row.Cells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (cell.IsRowSpanContinuation)
                    continue;

                RichTextRange cellRange = ComputeCellRange(document, cell, currentPosition);
                string cellTag = FormatCellTag(cell);
                if (cell.ParagraphCount > 0)
                {
                    RichTextPosition cellStart = new(cell.ParagraphIndex, 0);
                    if (cellStart > currentPosition)
                    {
                        builder.AddToken(
                            FormatCodeTokenKind.StructureCode,
                            cellTag,
                            currentPosition,
                            cellStart,
                            cellRange,
                            FormatCodeMappingMode.Expanded);
                        currentPosition = cellStart;
                    }
                    else
                    {
                        builder.AddToken(
                            FormatCodeTokenKind.StructureCode,
                            cellTag,
                            currentPosition,
                            currentPosition,
                            cellRange,
                            FormatCodeMappingMode.Boundary);
                    }

                    EmitParagraphRange(
                        builder,
                        document,
                        cell.Tables,
                        cell.ParagraphIndex,
                        cell.ParagraphEnd,
                        shapeIndices,
                        tableCounter,
                        cancellationToken);

                    int cellLastPara = cell.ParagraphEnd - 1;
                    currentPosition = new RichTextPosition(cellLastPara, document.Paragraphs[cellLastPara].Length);
                }
                else
                {
                    builder.AddToken(
                        FormatCodeTokenKind.StructureCode,
                        cellTag,
                        currentPosition,
                        currentPosition,
                        cellRange,
                        FormatCodeMappingMode.Boundary);
                }
            }
        }

        builder.AddToken(
            FormatCodeTokenKind.StructureCode,
            "[Table Off]",
            currentPosition,
            currentPosition,
            tableRange,
            FormatCodeMappingMode.Boundary);
    }

    private static bool IsWellFormedTable(DocumentTable table, int maxParagraph)
    {
        if (table.ParagraphCount <= 0 || table.ParagraphEnd > maxParagraph || table.Rows.Count == 0)
            return false;

        int expected = table.ParagraphIndex;
        foreach (TableRow row in table.Rows)
        {
            foreach (TableCell cell in row.Cells)
            {
                if (cell.IsRowSpanContinuation)
                {
                    if (cell.ParagraphCount != 0)
                        return false;
                    continue;
                }
                if (cell.ParagraphIndex != expected)
                    return false;
                expected += cell.ParagraphCount;
            }
        }
        return expected == table.ParagraphEnd;
    }

    private static RichTextPosition FindRowFirstPosition(TableRow row, RichTextPosition fallback)
    {
        foreach (TableCell cell in row.Cells)
        {
            if (!cell.IsRowSpanContinuation && cell.ParagraphCount > 0)
            {
                var start = new RichTextPosition(cell.ParagraphIndex, 0);
                return start > fallback ? start : fallback;
            }
        }
        return fallback;
    }

    private static RichTextRange ComputeRowRange(RichTextDocument document, TableRow row, RichTextPosition fallback)
    {
        int firstPara = -1;
        int lastPara = -1;
        foreach (TableCell cell in row.Cells)
        {
            if (cell.IsRowSpanContinuation || cell.ParagraphCount <= 0)
                continue;
            if (firstPara < 0)
                firstPara = cell.ParagraphIndex;
            lastPara = cell.ParagraphEnd - 1;
        }

        if (firstPara < 0)
            return RichTextRange.Caret(fallback);
        return new RichTextRange(
            new RichTextPosition(firstPara, 0),
            new RichTextPosition(lastPara, document.Paragraphs[lastPara].Length));
    }

    private static RichTextRange ComputeCellRange(RichTextDocument document, TableCell cell, RichTextPosition fallback)
    {
        if (cell.ParagraphCount <= 0)
            return RichTextRange.Caret(fallback);
        int lastPara = cell.ParagraphEnd - 1;
        return new RichTextRange(
            new RichTextPosition(cell.ParagraphIndex, 0),
            new RichTextPosition(lastPara, document.Paragraphs[lastPara].Length));
    }

    private static string FormatTableDefTag(DocumentTable table, int tableNumber, FormatCodeProjectionOptions options)
    {
        int columnCount = table.ColumnWidths.Count;
        foreach (TableRow row in table.Rows)
        {
            foreach (TableCell cell in row.Cells)
                columnCount = Math.Max(columnCount, cell.ColumnIndex + cell.ColumnSpan);
        }

        string id = !string.IsNullOrWhiteSpace(table.Name)
            ? $"\"{EscapeQuoted(SingleLine(table.Name.Trim()), options)}\""
            : ToRomanNumeral(tableNumber);

        var sb = new StringBuilder();
        sb.Append("[Table Def:").Append(id).Append(';').Append(columnCount.ToString(CultureInfo.InvariantCulture));
        if (table.ColumnWidths.Count > 0)
        {
            for (int col = 0; col < columnCount; col++)
            {
                sb.Append(',');
                if (col < table.ColumnWidths.Count && table.ColumnWidths[col] > 0 && double.IsFinite(table.ColumnWidths[col]))
                    sb.Append(FormatDimension(table.ColumnWidths[col])).Append("pt");
                else
                    sb.Append("auto");
            }
        }

        if (table.WidthPercent is double widthPercent)
            sb.Append(";width=").Append(FormatDimension(widthPercent)).Append('%');
        else if (table.PreferredWidth is double preferredWidth &&
                 (table.ColumnWidths.Count == 0 || Math.Abs(preferredWidth - table.TotalWidth) > 0.01))
            sb.Append(";width=").Append(FormatDimension(preferredWidth)).Append("pt");

        if (table.Alignment != TableAlignment.Start)
        {
            string align = table.Alignment switch
            {
                TableAlignment.None => "NONE",
                TableAlignment.Center => "CENTER",
                TableAlignment.End => "END",
                TableAlignment.Inside => "INSIDE",
                TableAlignment.Outside => "OUTSIDE",
                _ => ((int)table.Alignment).ToString(CultureInfo.InvariantCulture),
            };
            sb.Append(";align=").Append(align);
        }

        if (table.LeftIndent != 0)
            sb.Append(";indent=").Append(FormatDimension(table.LeftIndent)).Append("pt");
        if (table.IsFloating)
            sb.Append(";floating");
        if (table.PageBreakBefore)
            sb.Append(";page-break");

        sb.Append(']');
        return sb.ToString();
    }

    private static string FormatRowTag(TableRow row) => (row.IsHeader, row.IsHidden) switch
    {
        (false, false) => "[TRow]",
        (true, false) => "[TRow header]",
        (false, true) => "[TRow hidden]",
        (true, true) => "[TRow header hidden]",
    };

    private static string FormatCellTag(TableCell cell) =>
        cell.ColumnSpan <= 1 && cell.RowSpan <= 1
            ? "[TCell]"
            : FormattableString.Invariant($"[TCell span={cell.ColumnSpan}×{cell.RowSpan}]");

    private static string ToRomanNumeral(int number)
    {
        if (number <= 0 || number >= 4000)
            return number.ToString(CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        int remaining = number;
        foreach ((int value, string symbol) in RomanNumerals)
        {
            while (remaining >= value)
            {
                sb.Append(symbol);
                remaining -= value;
            }
        }
        return sb.ToString();
    }

    private static FormatCodeTokenEditDescriptor StructureDescriptor(
        FormatCodeProperty property,
        RichTextRange range) =>
        new(property, new ReplaceFormatCodeTextIntent(range, string.Empty));

    private static Dictionary<int, List<int>> IndexShapes(RichTextDocument document, FormatCodeProjectionOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (document.Shapes.Count > options.MaxTokens)
            throw new FormatCodeProjectionLimitException($"Token count exceeds limit {options.MaxTokens}.");

        var anchors = new Dictionary<int, List<int>>();
        for (int i = 0; i < document.Shapes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int paragraph = Math.Clamp(document.Shapes[i].ParagraphIndex, 0, document.ParagraphCount - 1);
            if (!anchors.TryGetValue(paragraph, out List<int>? indices))
            {
                indices = [];
                anchors.Add(paragraph, indices);
            }
            indices.Add(i);
        }
        return anchors;
    }

    private static void EmitAnchoredShapes(
        ProjectionBuilder builder,
        RichTextDocument document,
        List<int> shapeIndices,
        RichTextPosition paragraphStart)
    {
        var anchorRange = RichTextRange.Caret(paragraphStart);
        foreach (int shapeIndex in shapeIndices)
        {
            DocumentShape shape = document.Shapes[shapeIndex];

            bool isSelected = ReferenceEquals(shape, builder.Options.SelectedShape);
            string displayText;
            if (shape.Image is { } floatingImage)
            {
                displayText = isSelected
                    ? FormatImageTag("Floating Image", floatingImage, shape.Width, shape.Height, builder.Options)
                    : "[Floating Image]";
            }
            else if (shape.IsTextFrame)
            {
                displayText = isSelected
                    ? FormatShapeTag("Text Box", shape, builder)
                    : "[Text Box]";
            }
            else
            {
                string kind = $"Shape {shape.Geometry}";
                displayText = isSelected
                    ? FormatShapeTag(kind, shape, builder)
                    : $"[{kind}]";
            }

            builder.AddToken(
                FormatCodeTokenKind.StructureCode,
                displayText,
                paragraphStart,
                paragraphStart,
                anchorRange,
                FormatCodeMappingMode.Boundary,
                new FormatCodeTokenEditDescriptor(
                    FormatCodeProperty.Shape,
                    new RemoveFormatCodeShapeIntent(anchorRange, shapeIndex)));
        }
    }

    private static string FormatImageTag(
        string tag,
        InlineImage image,
        double? width,
        double? height,
        FormatCodeProjectionOptions options)
    {
        string media = image.Resource.TryGetEncoded(out var bytes, out var type)
            ? $"{type}, {bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes"
            : "decoded pixels";
        var sb = new StringBuilder();
        sb.Append('[').Append(tag).Append(' ')
            .Append(FormatDimension(width)).Append(" × ").Append(FormatDimension(height))
            .Append(" pt; ").Append(media);
        if (!string.IsNullOrWhiteSpace(image.Name))
            sb.Append("; name=\"").Append(EscapeQuoted(SingleLine(image.Name), options)).Append('"');
        if (!string.IsNullOrWhiteSpace(image.AltText))
            sb.Append("; alt=\"").Append(EscapeQuoted(SingleLine(image.AltText), options)).Append('"');
        if (image.IsMissingPayload)
            sb.Append("; payload unavailable");
        sb.Append(']');
        return sb.ToString();
    }

    private static string FormatShapeTag(string tag, DocumentShape shape, ProjectionBuilder builder)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(tag).Append(' ')
            .Append(FormatDimension(shape.Width)).Append(" × ").Append(FormatDimension(shape.Height))
            .Append(" pt; wrap=").Append(shape.Wrap);
        if (shape.Paragraphs.Count > 0)
        {
            string preview = PreviewShapeText(shape.Paragraphs, builder.CancellationToken);
            if (preview.Length > 0)
                sb.Append("; text=\"").Append(EscapeQuoted(preview, builder.Options)).Append('"');
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static string PreviewShapeText(IReadOnlyList<RichTextParagraph> paragraphs, CancellationToken cancellationToken)
    {
        const int limit = 80;
        var prefix = new StringBuilder(limit + 1);
        foreach (RichTextParagraph paragraph in paragraphs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix.Length is > 0 and <= limit)
                prefix.Append(' ');

            string text = paragraph.Text;
            for (int i = 0; i < text.Length; i++)
            {
                if ((i & 1023) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                char current = text[i] is '\r' or '\n' or '\t' ? ' ' : text[i];
                bool whitespace = char.IsWhiteSpace(current);
                if (prefix.Length == 0 && whitespace)
                    continue;
                if (prefix.Length <= limit)
                    prefix.Append(current);

                // Only a nonwhitespace character beyond the cutoff means
                // the preview needs an ellipsis after trimming.
                if (prefix.Length > limit && !whitespace)
                {
                    int length = char.IsSurrogatePair(prefix[limit - 1], prefix[limit]) ? limit - 1 : limit;
                    return prefix.ToString(0, length) + "…";
                }
            }
        }
        return prefix.ToString().TrimEnd();
    }

    private static string FormatDimension(double? value) =>
        value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "auto";

    private static string SingleLine(string text) =>
        text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");

    private static bool InlinePropertyIsActive(int property, InlineStyle style) => property switch
    {
        0 => style.Bold,
        1 => style.Italic,
        2 => style.Underline,
        3 => style.Strikethrough,
        4 => style.FontFamily is not null,
        5 => style.FontSize is not null,
        6 => !style.Foreground.IsEmpty,
        7 => !style.Background.IsEmpty,
        8 => NormalizeLink(style.LinkHref) is not null,
        9 => style.Capitalization is TextCapitalization.AllCaps or TextCapitalization.SmallCaps,
        10 => style.Hidden,
        11 => style.Shift is { IsNone: false },
        12 => !string.IsNullOrEmpty(style.Language),
        13 => !string.IsNullOrEmpty(style.CharacterStyle),
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    private static string InlineCloseToken(int property) => property switch
    {
        0 => "[Bold OFF]",
        1 => "[Italic OFF]",
        2 => "[Underline OFF]",
        3 => "[Strike OFF]",
        4 => "[Font DEFAULT]",
        5 => "[Size DEFAULT]",
        6 => "[Text Color DEFAULT]",
        7 => "[Highlight NONE]",
        8 => "[Link OFF]",
        9 => "[Caps OFF]",
        10 => "[Hidden OFF]",
        11 => "[Baseline DEFAULT]",
        12 => "[Language DEFAULT]",
        13 => "[Character Style DEFAULT]",
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    private static string InlineOpenToken(int property, InlineStyle style, ProjectionBuilder builder) =>
        InlineOpenToken(property, style, builder.Options);

    private static string InlineOpenToken(int property, InlineStyle style, FormatCodeProjectionOptions options) => property switch
    {
        0 => "[Bold ON]",
        1 => "[Italic ON]",
        2 => "[Underline ON]",
        3 => "[Strike ON]",
        4 => $"[Font \"{EscapeQuoted(style.FontFamily!, options)}\"]",
        5 => $"[Size {FormatNumber(style.FontSize!.Value)}]",
        6 => $"[Text Color {FormatColor(style.Foreground)}]",
        7 => $"[Highlight {FormatColor(style.Background)}]",
        8 => $"[Link \"{EscapeQuoted(NormalizeLink(style.LinkHref)!, options)}\"]",
        9 => style.Capitalization == TextCapitalization.SmallCaps ? "[Small Caps ON]" : "[All Caps ON]",
        10 => "[Hidden ON]",
        11 => style.Shift!.Value.Position switch
        {
            BaselinePosition.AutoSuperscript => "[Superscript ON]",
            BaselinePosition.AutoSubscript => "[Subscript ON]",
            _ => FormattableString.Invariant($"[Baseline {style.Shift.Value.Offset:P0}, {style.Shift.Value.Scale:P0}]"),
        },
        12 => $"[Language \"{EscapeQuoted(style.Language!, options)}\"]",
        13 => $"[Character Style \"{EscapeQuoted(style.CharacterStyle!, options)}\"]",
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    private static string? NormalizeLink(string? link) => string.IsNullOrEmpty(link) ? null : link;

    private static string FormatColor(BColor color) => string.Create(
        CultureInfo.InvariantCulture,
        $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}");

    private static string FormatNumber(float value)
    {
        if (float.IsNaN(value))
            return "NAN";
        if (float.IsPositiveInfinity(value))
            return "POSITIVE_INFINITY";
        if (float.IsNegativeInfinity(value))
            return "NEGATIVE_INFINITY";
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string EscapeQuoted(string value, FormatCodeProjectionOptions options)
    {
        if (value.Length > options.MaxQuotedValueCharacters)
        {
            throw new FormatCodeProjectionLimitException(
                $"Quoted value length {value.Length} exceeds limit {options.MaxQuotedValueCharacters}.");
        }

        var result = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            if (character is '\\' or '[' or ']' or '"')
            {
                result.Append('\\').Append(character);
            }
            else if (char.IsHighSurrogate(character) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                result.Append(character).Append(value[++i]);
            }
            else if (char.IsSurrogate(character) || RequiresQuotedEscape(character))
            {
                result.Append("\\u{")
                    .Append(((int)character).ToString("X4", CultureInfo.InvariantCulture))
                    .Append('}');
            }
            else
            {
                result.Append(character);
            }
        }

        return result.ToString();
    }

    private static bool RequiresQuotedEscape(char character)
    {
        UnicodeCategory category = char.GetUnicodeCategory(character);
        return category is UnicodeCategory.Control or UnicodeCategory.Format or
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }

    private static void ValidateOptions(FormatCodeProjectionOptions options)
    {
        if (options.MaxOutputCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxOutputCharacters must be positive.");
        if (options.MaxTokens <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxTokens must be positive.");
        if (options.MaxQuotedValueCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxQuotedValueCharacters must be positive.");
    }

    private sealed class ProjectionBuilder(
        RichTextDocument document,
        FormatCodeProjectionOptions options,
        CancellationToken cancellationToken)
    {
        private readonly StringBuilder _text = new();
        private readonly List<FormatCodeToken> _tokens = [];
        private readonly List<FormatCodeDiagnostic> _diagnostics = [];

        public FormatCodeProjectionOptions Options { get; } = options;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public int RemainingOutputCharacters => Options.MaxOutputCharacters - _text.Length;

        public FormatCodeProjectionLimitException OutputLimitException() =>
            new($"Projected text exceeds limit {Options.MaxOutputCharacters} UTF-16 characters.");

        public void AddToken(
            FormatCodeTokenKind kind,
            string displayText,
            RichTextPosition sourceBefore,
            RichTextPosition sourceAfter,
            RichTextRange? affectedRange,
            FormatCodeMappingMode mappingMode,
            FormatCodeTokenEditDescriptor? editDescriptor = null)
        {
            CancellationToken.ThrowIfCancellationRequested();
            if (_tokens.Count >= Options.MaxTokens)
                throw new FormatCodeProjectionLimitException($"Token count exceeds limit {Options.MaxTokens}.");
            if (displayText.Length > RemainingOutputCharacters)
                throw OutputLimitException();

            int start = _text.Length;
            _text.Append(displayText);
            FormatCodeEditCapabilities capabilities =
                FormatCodeEditCapabilities.Navigate | FormatCodeEditCapabilities.Copy;
            if (kind is FormatCodeTokenKind.Text or FormatCodeTokenKind.Escape)
                capabilities |= FormatCodeEditCapabilities.EditText;
            if (editDescriptor is not null)
                capabilities |= FormatCodeEditCapabilities.ChangeFormatting | FormatCodeEditCapabilities.Remove;
            _tokens.Add(new FormatCodeToken(
                kind,
                displayText,
                start,
                displayText.Length,
                sourceBefore,
                sourceAfter,
                affectedRange,
                capabilities,
                editDescriptor,
                mappingMode));
        }

        public void AddDiagnostic(string code, string message, RichTextRange affectedRange) =>
            _diagnostics.Add(new FormatCodeDiagnostic(
                code,
                FormatCodeDiagnosticSeverity.Warning,
                message,
                affectedRange));

        public FormatCodeProjection Build(IReadOnlyList<FormatCodeToken> pendingTokens) =>
            new(document, _text.ToString(), _tokens, pendingTokens, _diagnostics);
    }
}
