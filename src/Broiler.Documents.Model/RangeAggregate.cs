using System;
using System.Collections.Generic;

namespace Broiler.Documents.Model;

/// <summary>What SUM, AVERAGE, COUNT, COUNTA, MIN, MAX and PRODUCT need to know of the values they are given.</summary>
internal struct RangeAggregate()
{
    public double Sum { get; private set; }
    public double Product { get; private set; } = 1;
    public double Min { get; private set; } = double.PositiveInfinity;
    public double Max { get; private set; } = double.NegativeInfinity;
    public int Numbers { get; private set; }
    public int NonEmpty { get; private set; }

    /// <summary>The first error among the values.</summary>
    public CellValue? Error { get; private set; }

    /// <summary>
    /// Adds a value. Only numbers count in a cell; a value written in the
    /// formula also counts where it reads as one.
    /// </summary>
    public void Add(CellValue value, bool fromCell)
    {
        if (!value.IsEmpty)
            NonEmpty++;
        if (value.IsError)
        {
            Error ??= value;
            return;
        }

        double number = value.Number;
        if (!value.IsNumber && (fromCell || !value.AsDouble(out number)))
            return;

        Numbers++;
        Sum += number;
        Product *= number;
        if (number < Min)
            Min = number;
        if (number > Max)
            Max = number;
    }

    /// <summary>Adds what another aggregate has seen, as coming after this one's.</summary>
    public void Add(in RangeAggregate other)
    {
        NonEmpty += other.NonEmpty;
        Error ??= other.Error;
        Numbers += other.Numbers;
        Sum += other.Sum;
        Product *= other.Product;
        Min = Math.Min(Min, other.Min);
        Max = Math.Max(Max, other.Max);
    }
}

/// <summary>
/// Aggregates of ranges that start at one cell and are equally wide, each
/// continued from a shorter one, so a column of running totals reads each cell
/// about once instead of once for every total below it.
/// </summary>
/// <remarks>
/// Besides the last range's, the aggregate is kept only at every
/// <see cref="Interval"/>th row: ranges can then come in any order, and a formula
/// of many windows does not keep an aggregate for each of their rows.
/// </remarks>
internal sealed class RangeAggregateCache
{
    private const int Interval = 64;

    private readonly List<RangeAggregate> _checkpoints = [];
    private RangeAggregate _last = new();
    private int _lastRows;

    /// <summary>The aggregate of the first <paramref name="rows"/> rows, reading what is not known yet.</summary>
    /// <param name="read">Reads the cell at a row and column of the range.</param>
    public RangeAggregate Get(int rows, int columns, Func<int, int, CellValue> read)
    {
        int known = Math.Min(rows / Interval, _checkpoints.Count);
        int row = known * Interval;
        RangeAggregate aggregate = known > 0 ? _checkpoints[known - 1] : new();
        if (_lastRows > row && _lastRows <= rows)
            (aggregate, row) = (_last, _lastRows);

        while (row < rows)
        {
            for (int column = 0; column < columns; column++)
                aggregate.Add(read(row, column), fromCell: true);
            row++;
            if (row == (_checkpoints.Count + 1) * Interval)
                _checkpoints.Add(aggregate);
        }

        (_last, _lastRows) = (aggregate, rows);
        return aggregate;
    }
}
