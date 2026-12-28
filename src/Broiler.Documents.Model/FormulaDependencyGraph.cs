using System;
using System.Collections;
using System.Collections.Generic;

namespace Broiler.Documents.Model;

/// <summary>A rectangle of grid positions a formula refers to, inside the grid's bounds.</summary>
internal readonly record struct CellBlock(int Row, int Column, int Rows, int Columns)
{
    public long Count => (long)Rows * Columns;

    /// <summary>The part of the rectangle inside a grid of the given size.</summary>
    public static CellBlock Clip(long row, long column, long rows, long columns, int totalRows, int totalColumns)
    {
        long firstRow = Math.Max(0, row);
        long firstColumn = Math.Max(0, column);
        return new CellBlock((int)firstRow, (int)firstColumn,
            (int)Math.Max(0, Math.Min(row + rows, totalRows) - firstRow),
            (int)Math.Max(0, Math.Min(column + columns, totalColumns) - firstColumn));
    }

    /// <summary>The positions, row by row.</summary>
    public IEnumerable<CellAddress> Cells()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
                yield return new CellAddress(Row + r, Column + c);
    }
}

/// <summary>
/// The cells a formula depends on, kept as the ranges it states. A column of
/// running totals refers to half the square of its length in cells, so they are
/// listed only when someone asks, and the list may be collected afterwards.
/// </summary>
internal sealed class FormulaDependencySet(CellBlock[] blocks, TableGrid grid) : IReadOnlySet<CellAddress>
{
    private readonly WeakReference<HashSet<CellAddress>> _cells = new(null!);

    private HashSet<CellAddress> Cells
    {
        get
        {
            if (!_cells.TryGetTarget(out HashSet<CellAddress>? cells))
                _cells.SetTarget(cells = Expand(blocks, grid));
            return cells;
        }
    }

    public int Count => Cells.Count;
    public bool Contains(CellAddress item) => Cells.Contains(item);
    public bool IsProperSubsetOf(IEnumerable<CellAddress> other) => Cells.IsProperSubsetOf(other);
    public bool IsProperSupersetOf(IEnumerable<CellAddress> other) => Cells.IsProperSupersetOf(other);
    public bool IsSubsetOf(IEnumerable<CellAddress> other) => Cells.IsSubsetOf(other);
    public bool IsSupersetOf(IEnumerable<CellAddress> other) => Cells.IsSupersetOf(other);
    public bool Overlaps(IEnumerable<CellAddress> other) => Cells.Overlaps(other);
    public bool SetEquals(IEnumerable<CellAddress> other) => Cells.SetEquals(other);
    public IEnumerator<CellAddress> GetEnumerator() => Cells.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Every cell of the blocks, a merged cell's positions counting as the cell itself.</summary>
    internal static HashSet<CellAddress> Expand(IEnumerable<CellBlock> blocks, TableGrid grid)
    {
        var cells = new HashSet<CellAddress>();
        foreach (CellBlock block in blocks)
        {
            foreach (CellAddress address in block.Cells())
            {
                TableGridSlot slot = grid.GetSlot(address.Row, address.Column);
                cells.Add(slot.IsOccupied ? new CellAddress(slot.RootRow, slot.RootColumn) : address);
            }
        }

        return cells;
    }
}

/// <summary>
/// Which formulas depend on which, for evaluation order and cycles.
/// </summary>
/// <remarks>
/// Only formula cells matter to either, and a range over many of them is linked
/// to groups rather than to each. The formulas of a column are the leaves of a
/// binary tree whose inner nodes stand for all formulas beneath them, so a range
/// takes a number of edges logarithmic in its length. An inner node is reached
/// only from a range holding all its leaves, which adds no dependency the
/// formulas do not have, and so no cycle either.
/// </remarks>
internal sealed class FormulaDependencyGraph
{
    private readonly record struct FormulaColumn(int[] Rows, int[] Formulas, int FirstNode);

    // Formulas are the nodes 0 to Count - 1; the inner nodes of the columns follow.
    private readonly List<int>?[] _edges;
    private readonly List<FormulaColumn> _columns = [];
    private readonly List<int> _columnIndexes = [];
    private readonly List<int> _columnFirstNodes = [];
    private readonly int _nodeCount;

    /// <param name="grid">The table's grid.</param>
    /// <param name="formulas">Each formula cell's number, from zero up.</param>
    public FormulaDependencyGraph(TableGrid grid, IReadOnlyDictionary<CellAddress, int> formulas)
    {
        _edges = new List<int>?[formulas.Count];
        _nodeCount = formulas.Count;
        if (formulas.Count == 0)
            return;

        // The slots come row by row, so each column's rows are ascending. Every
        // position of a merged cell stands for its formula.
        var positions = new SortedDictionary<int, (List<int> Rows, List<int> Formulas)>();
        foreach (TableGridSlot slot in grid.NonEmptySlots)
        {
            if (!formulas.TryGetValue(new CellAddress(slot.RootRow, slot.RootColumn), out int formula))
                continue;
            if (!positions.TryGetValue(slot.Column, out var column))
                positions.Add(slot.Column, column = ([], []));
            column.Rows.Add(slot.Row);
            column.Formulas.Add(formula);
        }

        foreach (var (index, column) in positions)
        {
            _columnIndexes.Add(index);
            _columnFirstNodes.Add(_nodeCount);
            _columns.Add(new FormulaColumn([.. column.Rows], [.. column.Formulas], _nodeCount));
            _nodeCount += column.Rows.Count;
        }
    }

    /// <summary>
    /// Links a formula to the formulas in the blocks it refers to. False, with
    /// no link added, when that takes more than the remaining work.
    /// </summary>
    public bool TryAdd(int formula, IReadOnlyList<CellBlock> blocks, ref int remainingWork)
    {
        var edges = new List<int>();
        foreach (CellBlock block in blocks)
        {
            if (block.Count == 0)
                continue;
            for (int i = LowerBound(_columnIndexes, block.Column);
                 i < _columns.Count && _columnIndexes[i] < block.Column + block.Columns; i++)
            {
                if (remainingWork == 0)
                    return false;
                remainingWork--;

                FormulaColumn column = _columns[i];
                int size = column.Rows.Length;
                int low = LowerBound(column.Rows, block.Row) + size;
                int high = LowerBound(column.Rows, block.Row + block.Rows) + size;
                int before = edges.Count;
                for (; low < high; low >>= 1, high >>= 1)
                {
                    if ((low & 1) != 0)
                        edges.Add(Node(column, low++));
                    if ((high & 1) != 0)
                        edges.Add(Node(column, --high));
                }

                if (edges.Count - before > remainingWork)
                    return false;
                remainingWork -= edges.Count - before;
            }
        }

        _edges[formula] = edges;
        return true;
    }

    /// <summary>
    /// The formulas, each after those it depends on, and those that are part of
    /// a cycle. A formula that only depends on a cycle is not part of it.
    /// </summary>
    /// <remarks>Tarjan's strongly connected components, without recursion.</remarks>
    public (List<int> Order, HashSet<int> Cycles) Resolve()
    {
        var order = new List<int>(_edges.Length);
        var cycles = new HashSet<int>();
        var found = new int[_nodeCount];
        var lowest = new int[_nodeCount];
        var open = new bool[_nodeCount];
        var component = new Stack<int>();
        var pending = new Stack<(int Node, int NextEdge)>();
        int count = 0;

        for (int root = 0; root < _edges.Length; root++)
        {
            if (found[root] != 0)
                continue;

            Enter(root);
            while (pending.TryPop(out var frame))
            {
                (int node, int nextEdge) = frame;
                if (Edge(node, nextEdge) is int next)
                {
                    pending.Push((node, nextEdge + 1));
                    if (found[next] == 0)
                        Enter(next);
                    else if (open[next])
                        lowest[node] = Math.Min(lowest[node], found[next]);
                    continue;
                }

                if (pending.TryPeek(out var caller))
                    lowest[caller.Node] = Math.Min(lowest[caller.Node], lowest[node]);
                if (lowest[node] == found[node])
                    Close(node);
            }
        }

        return (order, cycles);

        void Enter(int node)
        {
            found[node] = lowest[node] = ++count;
            open[node] = true;
            component.Push(node);
            pending.Push((node, 0));
        }

        void Close(int node)
        {
            bool cyclic = component.Peek() != node ||
                (node < _edges.Length && _edges[node]?.Contains(node) == true);
            int member;
            do
            {
                member = component.Pop();
                open[member] = false;
                if (member >= _edges.Length)
                    continue;
                order.Add(member);
                if (cyclic)
                    cycles.Add(member);
            }
            while (member != node);
        }
    }

    private static int Node(FormulaColumn column, int treeIndex) =>
        treeIndex >= column.Rows.Length ? column.Formulas[treeIndex - column.Rows.Length] : column.FirstNode + treeIndex;

    private int? Edge(int node, int index)
    {
        if (node < _edges.Length)
            return _edges[node] is { } edges && index < edges.Count ? edges[index] : null;
        if (index > 1)
            return null;

        // The column whose nodes start last at or before this one.
        FormulaColumn column = _columns[LowerBound(_columnFirstNodes, node + 1) - 1];
        return Node(column, (2 * (node - column.FirstNode)) + index);
    }

    /// <summary>The first index whose value is not below <paramref name="value"/>.</summary>
    private static int LowerBound(IReadOnlyList<int> sorted, int value)
    {
        int low = 0;
        int high = sorted.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (sorted[middle] < value)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
