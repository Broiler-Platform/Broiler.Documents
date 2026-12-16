using System;
using System.Collections.Generic;
using Broiler.Documents.Model;

namespace Broiler.Documents.FormatCodes;

/// <summary>Measured Phase 1 guidance for choosing a synchronous or background rebuild.</summary>
public static class FormatCodeProjectionPolicy
{
    public const int MaxSynchronousSourceCharacters = 100_000;
    public const int MaxSynchronousStructuralUnits = 10_000;

    /// <summary>
    /// Returns true when a host should project an immutable snapshot away from
    /// its UI path. The projector itself remains synchronous and deterministic.
    /// </summary>
    public static bool RecommendBackgroundProjection(RichTextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        long sourceCharacters = Math.Max(0, document.ParagraphCount - 1);
        long structuralUnits = (long)document.ParagraphCount + document.Shapes.Count;
        if (structuralUnits > MaxSynchronousStructuralUnits)
            return true;

        structuralUnits += CountTableStructuralUnits(document.Tables, MaxSynchronousStructuralUnits - structuralUnits);
        if (structuralUnits > MaxSynchronousStructuralUnits)
            return true;

        foreach (RichTextParagraph paragraph in document.Paragraphs)
        {
            sourceCharacters += paragraph.Length;
            structuralUnits += paragraph.Runs.Count;
            if (sourceCharacters > MaxSynchronousSourceCharacters ||
                structuralUnits > MaxSynchronousStructuralUnits)
            {
                return true;
            }
        }

        return false;
    }

    private static long CountTableStructuralUnits(IReadOnlyList<DocumentTable> tables, long remainingBudget)
    {
        long units = 0;
        foreach (DocumentTable table in tables)
        {
            units++;
            if (units > remainingBudget)
                return units;
            foreach (TableRow row in table.Rows)
            {
                units++;
                if (units > remainingBudget)
                    return units;
                foreach (TableCell cell in row.Cells)
                {
                    units++;
                    if (units > remainingBudget)
                        return units;
                    if (cell.Tables.Count > 0)
                    {
                        units += CountTableStructuralUnits(cell.Tables, remainingBudget - units);
                        if (units > remainingBudget)
                            return units;
                    }
                }
            }
        }
        return units;
    }
}
