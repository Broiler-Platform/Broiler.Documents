using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Broiler.Documents.Model;

/// <summary>
/// Value types that can be stored in or produced by a spreadsheet or table cell formula.
/// </summary>
public enum CellValueType
{
    Empty,
    Number,
    Text,
    Boolean,
    Error
}

/// <summary>
/// Standard spreadsheet error codes representing calculation or evaluation failures.
/// </summary>
public enum FormulaError
{
    None = 0,
    Div0,      // #DIV/0!
    Value,     // #VALUE!
    Ref,       // #REF!
    Name,      // #NAME?
    Num,       // #NUM!
    NA,        // #N/A
    Cycle,     // #CYCLE!
    Syntax     // #SYNTAX!
}

/// <summary>
/// Helper extensions for parsing and formatting <see cref="FormulaError"/> values.
/// </summary>
public static class FormulaErrorExtensions
{
    /// <summary>Returns the standard string representation of a formula error (e.g. "#DIV/0!").</summary>
    public static string ToErrorString(this FormulaError error) => error switch
    {
        FormulaError.Div0 => "#DIV/0!",
        FormulaError.Value => "#VALUE!",
        FormulaError.Ref => "#REF!",
        FormulaError.Name => "#NAME?",
        FormulaError.Num => "#NUM!",
        FormulaError.NA => "#N/A",
        FormulaError.Cycle => "#CYCLE!",
        FormulaError.Syntax => "#SYNTAX!",
        _ => "#ERROR!"
    };

    /// <summary>Attempts to parse a standard formula error string.</summary>
    public static bool TryParse(string text, out FormulaError error)
    {
        error = FormulaError.None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string trimmed = text.Trim();
        if (string.Equals(trimmed, "#DIV/0!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Div0; return true; }
        if (string.Equals(trimmed, "#VALUE!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Value; return true; }
        if (string.Equals(trimmed, "#REF!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Ref; return true; }
        if (string.Equals(trimmed, "#NAME?", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Name; return true; }
        if (string.Equals(trimmed, "#NUM!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Num; return true; }
        if (string.Equals(trimmed, "#N/A!", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "#N/A", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.NA; return true; }
        if (string.Equals(trimmed, "#CYCLE!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Cycle; return true; }
        if (string.Equals(trimmed, "#SYNTAX!", StringComparison.OrdinalIgnoreCase)) { error = FormulaError.Syntax; return true; }
        return false;
    }
}

/// <summary>
/// An immutable, strongly-typed cell value representing a number, text, boolean, error, or empty value.
/// </summary>
public readonly record struct CellValue : IEquatable<CellValue>
{
    public CellValueType Type { get; }
    public double Number { get; }
    public string? Text { get; }
    public bool Boolean { get; }
    public FormulaError Error { get; }

    private CellValue(CellValueType type, double number = 0, string? text = null, bool boolean = false, FormulaError error = FormulaError.None)
    {
        Type = type;
        Number = number;
        Text = text;
        Boolean = boolean;
        Error = error;
    }

    public static CellValue Empty { get; } = new(CellValueType.Empty);
    public static CellValue True { get; } = new(CellValueType.Boolean, boolean: true);
    public static CellValue False { get; } = new(CellValueType.Boolean, boolean: false);

    public static CellValue FromNumber(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return new CellValue(CellValueType.Error, error: FormulaError.Num);
        return new CellValue(CellValueType.Number, number: value);
    }

    public static CellValue FromText(string text) =>
        new(CellValueType.Text, text: text ?? string.Empty);

    public static CellValue FromBoolean(bool value) =>
        value ? True : False;

    public static CellValue FromError(FormulaError error) =>
        new(CellValueType.Error, error: error);

    public bool IsEmpty => Type == CellValueType.Empty;
    public bool IsNumber => Type == CellValueType.Number;
    public bool IsText => Type == CellValueType.Text;
    public bool IsBoolean => Type == CellValueType.Boolean;
    public bool IsError => Type == CellValueType.Error;

    /// <summary>Coerces the value to a double if possible.</summary>
    public bool AsDouble(out double result)
    {
        switch (Type)
        {
            case CellValueType.Number:
                result = Number;
                return true;
            case CellValueType.Boolean:
                result = Boolean ? 1.0 : 0.0;
                return true;
            case CellValueType.Empty:
                result = 0.0;
                return true;
            case CellValueType.Text:
                if ((double.TryParse(Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out result) ||
                    double.TryParse(Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out result)) &&
                    double.IsFinite(result))
                {
                    return true;
                }
                result = 0;
                return false;
            default:
                result = 0;
                return false;
        }
    }

    /// <summary>Coerces the value to a boolean if possible.</summary>
    public bool AsBoolean(out bool result)
    {
        switch (Type)
        {
            case CellValueType.Boolean:
                result = Boolean;
                return true;
            case CellValueType.Number:
                result = Number != 0;
                return true;
            case CellValueType.Empty:
                result = false;
                return true;
            case CellValueType.Text:
                if (string.Equals(Text, "TRUE", StringComparison.OrdinalIgnoreCase))
                {
                    result = true;
                    return true;
                }
                if (string.Equals(Text, "FALSE", StringComparison.OrdinalIgnoreCase))
                {
                    result = false;
                    return true;
                }
                result = false;
                return false;
            default:
                result = false;
                return false;
        }
    }

    /// <summary>
    /// Parses a raw string into a strongly-typed <see cref="CellValue"/>.
    /// </summary>
    public static CellValue Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Empty;

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('#') && FormulaErrorExtensions.TryParse(trimmed, out FormulaError err))
            return FromError(err);

        if (string.Equals(trimmed, "TRUE", StringComparison.OrdinalIgnoreCase))
            return True;
        if (string.Equals(trimmed, "FALSE", StringComparison.OrdinalIgnoreCase))
            return False;

        if (trimmed.EndsWith('%') && double.TryParse(trimmed[..^1].Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double percentVal))
            return FromNumber(percentVal / 100.0);

        if (trimmed.StartsWith('$') && double.TryParse(trimmed[1..].Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double currencyVal))
            return FromNumber(currencyVal);

        if (double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double num))
            return FromNumber(num);

        if (double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out double numLocal))
            return FromNumber(numLocal);

        return FromText(raw);
    }

    /// <summary>Formats the value as a clean display string.</summary>
    public string Format() => Type switch
    {
        CellValueType.Empty => string.Empty,
        CellValueType.Number => FormatNumber(Number),
        CellValueType.Text => Text ?? string.Empty,
        CellValueType.Boolean => Boolean ? "TRUE" : "FALSE",
        CellValueType.Error => Error.ToErrorString(),
        _ => string.Empty
    };

    private static string FormatNumber(double val)
    {
        if (val == Math.Floor(val) && !double.IsInfinity(val) && Math.Abs(val) < 1e15)
            return ((long)val).ToString(CultureInfo.InvariantCulture);
        return val.ToString("G15", CultureInfo.InvariantCulture);
    }

    public override string ToString() => Format();
}

/// <summary>
/// A 0-indexed coordinate pair (Row, Column) within a table grid.
/// </summary>
public readonly record struct CellAddress(int Row, int Column) : IComparable<CellAddress>
{
    public int CompareTo(CellAddress other)
    {
        int rowCompare = Row.CompareTo(other.Row);
        return rowCompare != 0 ? rowCompare : Column.CompareTo(other.Column);
    }

    /// <summary>Returns standard A1 notation for this cell (e.g. "A1", "B3", "AA12").</summary>
    public string Format() => $"{ColumnToLetters(Column)}{Row + 1}";

    public override string ToString() => Format();

    /// <summary>Converts a 0-indexed column index into uppercase letters (0 -> "A", 25 -> "Z", 26 -> "AA").</summary>
    public static string ColumnToLetters(int columnIndex)
    {
        if (columnIndex < 0) return string.Empty;
        Span<char> buffer = stackalloc char[8];
        int pos = buffer.Length;
        int c = columnIndex;
        while (c >= 0)
        {
            buffer[--pos] = (char)('A' + (c % 26));
            c = (c / 26) - 1;
        }
        return new string(buffer[pos..]);
    }

    /// <summary>Converts uppercase column letters into a 0-indexed column index ("A" -> 0, "Z" -> 25, "AA" -> 26).</summary>
    public static bool TryLettersToColumn(ReadOnlySpan<char> span, out int column)
    {
        column = 0;
        if (span.IsEmpty) return false;
        int acc = 0;
        for (int i = 0; i < span.Length; i++)
        {
            char ch = span[i];
            if (ch >= 'a' && ch <= 'z') ch = (char)(ch - 'a' + 'A');
            if (ch < 'A' || ch > 'Z') return false;
            int digit = ch - 'A' + 1;
            if (acc > (int.MaxValue - digit) / 26)
                return false;
            acc = acc * 26 + digit;
        }
        column = acc - 1;
        return true;
    }

    /// <summary>Attempts to parse standard A1 cell notation (e.g. "A1", "$B$2", "AA12").</summary>
    public static bool TryParse(ReadOnlySpan<char> span, out CellAddress address)
    {
        address = default;
        ReadOnlySpan<char> s = span.Trim();
        if (s.IsEmpty) return false;

        if (s[0] == '$') s = s[1..];
        if (s.IsEmpty) return false;

        int letterCount = 0;
        while (letterCount < s.Length && char.IsLetter(s[letterCount]))
            letterCount++;

        if (letterCount == 0) return false;
        if (!TryLettersToColumn(s[..letterCount], out int col)) return false;

        s = s[letterCount..];
        if (s.IsEmpty) return false;
        if (s[0] == '$') s = s[1..];
        if (s.IsEmpty) return false;

        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int rowNum) || rowNum < 1)
            return false;

        address = new CellAddress(rowNum - 1, col);
        return true;
    }
}

/// <summary>
/// A rectangular range of cell addresses (e.g. "A1:B3", "A:C", "1:5").
/// </summary>
public readonly record struct CellRangeAddress
{
    public CellAddress Start { get; }
    public CellAddress End { get; }
    public bool IsWholeColumn { get; }
    public bool IsWholeRow { get; }
    public int StartRow { get; }
    public int EndRow { get; }
    public int StartCol { get; }
    public int EndCol { get; }

    public CellRangeAddress(CellAddress start, CellAddress end)
    {
        int minRow = Math.Min(start.Row, end.Row);
        int maxRow = Math.Max(start.Row, end.Row);
        int minCol = Math.Min(start.Column, end.Column);
        int maxCol = Math.Max(start.Column, end.Column);
        Start = new CellAddress(minRow, minCol);
        End = new CellAddress(maxRow, maxCol);
        StartRow = minRow;
        EndRow = maxRow;
        StartCol = minCol;
        EndCol = maxCol;
        IsWholeColumn = false;
        IsWholeRow = false;
    }

    private CellRangeAddress(int startRow, int endRow, int startCol, int endCol, bool isWholeCol, bool isWholeRow)
    {
        StartRow = Math.Min(startRow, endRow);
        EndRow = Math.Max(startRow, endRow);
        StartCol = Math.Min(startCol, endCol);
        EndCol = Math.Max(startCol, endCol);
        Start = new CellAddress(StartRow, StartCol);
        End = new CellAddress(EndRow, EndCol);
        IsWholeColumn = isWholeCol;
        IsWholeRow = isWholeRow;
    }

    public static CellRangeAddress ForColumns(int startCol, int endCol) =>
        new(0, int.MaxValue, startCol, endCol, isWholeCol: true, isWholeRow: false);

    public static CellRangeAddress ForRows(int startRow, int endRow) =>
        new(startRow, endRow, 0, int.MaxValue, isWholeCol: false, isWholeRow: true);

    /// <summary>Enumerates all bounded cell coordinates within this range for a table of given dimensions.</summary>
    public IEnumerable<CellAddress> EnumerateCells(int totalRows, int totalColumns)
    {
        (int minR, int minC, int rows, int columns) = ClipTo(totalRows, totalColumns);

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                yield return new CellAddress(minR + r, minC + c);
            }
        }
    }

    internal (int Row, int Column, int Rows, int Columns) ClipTo(int totalRows, int totalColumns)
    {
        int firstRow = Math.Max(0, StartRow);
        int firstColumn = Math.Max(0, StartCol);
        if (totalRows <= 0 || totalColumns <= 0)
            return (firstRow, firstColumn, 0, 0);

        return (firstRow, firstColumn,
            Math.Max(0, Math.Min(EndRow, totalRows - 1) - firstRow + 1),
            Math.Max(0, Math.Min(EndCol, totalColumns - 1) - firstColumn + 1));
    }

    /// <summary>Returns true if this range contains the given row and column coordinates.</summary>
    public bool Contains(int row, int col) =>
        row >= StartRow && row <= EndRow && col >= StartCol && col <= EndCol;

    /// <summary>Returns true if this range contains the given cell address.</summary>
    public bool Contains(CellAddress address) =>
        Contains(address.Row, address.Column);

    /// <summary>Formats this range address as an A1-style reference (e.g. "A1:B10", "A:C", "1:5").</summary>
    public string Format()
    {
        if (IsWholeColumn)
            return $"{CellAddress.ColumnToLetters(StartCol)}:{CellAddress.ColumnToLetters(EndCol)}";
        if (IsWholeRow)
            return $"{StartRow + 1}:{EndRow + 1}";
        return $"{Start.Format()}:{End.Format()}";
    }

    public override string ToString() => Format();

    /// <summary>Attempts to parse a range address string (e.g. "A1:B3", "A:C", "1:5").</summary>
    public static bool TryParse(ReadOnlySpan<char> span, out CellRangeAddress range)
    {
        range = default;
        ReadOnlySpan<char> s = span.Trim();
        int colonIdx = s.IndexOf(':');
        if (colonIdx < 0)
        {
            if (CellAddress.TryParse(s, out var singleCell))
            {
                range = new CellRangeAddress(singleCell, singleCell);
                return true;
            }
            return false;
        }

        var left = s[..colonIdx].Trim();
        var right = s[(colonIdx + 1)..].Trim();

        if (CellAddress.TryParse(left, out var start) && CellAddress.TryParse(right, out var end))
        {
            range = new CellRangeAddress(start, end);
            return true;
        }

        string leftClean = left.ToString().Replace("$", "");
        string rightClean = right.ToString().Replace("$", "");
        if (CellAddress.TryLettersToColumn(leftClean, out int c1) && CellAddress.TryLettersToColumn(rightClean, out int c2))
        {
            range = ForColumns(c1, c2);
            return true;
        }

        if (int.TryParse(leftClean, out int r1) && int.TryParse(rightClean, out int r2) && r1 >= 1 && r2 >= 1)
        {
            range = ForRows(r1 - 1, r2 - 1);
            return true;
        }

        return false;
    }
}

/// <summary>
/// Directional range keywords used in word-processor tables.
/// </summary>
public enum DirectionalRangeKind
{
    Above,
    Below,
    Left,
    Right
}

/// <summary>
/// Abstract syntax tree node representing a parsed formula expression.
/// </summary>
public abstract record FormulaNode;

public sealed record LiteralNode(CellValue Value) : FormulaNode;

public sealed record CellRefNode(CellAddress Address) : FormulaNode;

public sealed record SheetRefNode(string SheetName, CellAddress Address) : FormulaNode;

public sealed record CellRangeNode(CellRangeAddress Range) : FormulaNode;

public sealed record SheetRangeNode(string SheetName, CellRangeAddress Range) : FormulaNode;

public sealed record DirectionalRangeNode(DirectionalRangeKind Kind) : FormulaNode;

public enum UnaryOp { Plus, Negate, Percent }

public sealed record UnaryOpNode(UnaryOp Op, FormulaNode Operand) : FormulaNode;

public enum BinaryOp
{
    Add, Sub, Mul, Div, Pow, Concat,
    Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual
}

public sealed record BinaryOpNode(BinaryOp Op, FormulaNode Left, FormulaNode Right) : FormulaNode;

public sealed record FunctionCallNode(string Name, IReadOnlyList<FormulaNode> Arguments) : FormulaNode;

/// <summary>
/// Fast tokenizer and parser for Excel and word-processor table formulas.
/// </summary>
public static class FormulaParser
{
    private const int MaxFormulaLength = 32_768;
    internal const int MaxFormulaDepth = 128;

    private sealed class FormulaBudgetException() : FormatException("The formula exceeds the supported size or depth.");

    private enum TokenType
    {
        Number,
        String,
        Identifier,
        Plus,
        Minus,
        Star,
        Slash,
        Caret,
        Percent,
        Ampersand,
        Equal,
        NotEqual,
        Less,
        LessEqual,
        Greater,
        GreaterEqual,
        LParen,
        RParen,
        Comma,
        Colon,
        Exclamation,
        EndOfInput
    }

    private readonly record struct Token(TokenType Type, string StringValue, double NumberValue = 0);

    public static bool TryParse(string formula, out FormulaNode? ast, out FormulaError error)
    {
        try
        {
            ast = Parse(formula);
            error = FormulaError.None;
            return true;
        }
        catch (FormulaBudgetException)
        {
            ast = null;
            error = FormulaError.Num;
            return false;
        }
        catch
        {
            ast = null;
            error = FormulaError.Syntax;
            return false;
        }
    }

    public static FormulaNode Parse(string formula)
    {
        if (formula?.Length > MaxFormulaLength)
            throw new FormulaBudgetException();
        if (string.IsNullOrWhiteSpace(formula))
            return new LiteralNode(CellValue.Empty);

        string text = formula.Trim();
        if (text.StartsWith('='))
            text = text[1..].Trim();

        var tokens = Tokenize(text);
        var parser = new ParserState(tokens);
        var ast = parser.ParseExpression();
        parser.Expect(TokenType.EndOfInput);
        CheckAstDepth(ast);
        return ast;
    }

    private static void CheckAstDepth(FormulaNode root)
    {
        var pending = new Stack<(FormulaNode Node, int Depth)>();
        pending.Push((root, 1));
        while (pending.TryPop(out var item))
        {
            int depth = item.Depth + 1;
            if (item.Depth > MaxFormulaDepth)
                throw new FormulaBudgetException();

            switch (item.Node)
            {
                case UnaryOpNode unary:
                    pending.Push((unary.Operand, depth));
                    break;
                case BinaryOpNode binary:
                    pending.Push((binary.Right, depth));
                    pending.Push((binary.Left, depth));
                    break;
                case FunctionCallNode function:
                    foreach (FormulaNode argument in function.Arguments)
                        pending.Push((argument, depth));
                    break;
            }
        }
    }

    private static List<Token> Tokenize(string formula)
    {
        var tokens = new List<Token>();
        int i = 0;
        int n = formula.Length;

        while (i < n)
        {
            char ch = formula[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            // String literal
            if (ch == '"')
            {
                i++;
                var sb = new StringBuilder();
                bool closed = false;
                while (i < n)
                {
                    if (formula[i] == '"')
                    {
                        if (i + 1 < n && formula[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                        }
                        else
                        {
                            i++; // closing quote
                            closed = true;
                            break;
                        }
                    }
                    else
                    {
                        sb.Append(formula[i]);
                        i++;
                    }
                }
                if (!closed)
                    throw new FormatException("Unterminated string literal.");
                tokens.Add(new Token(TokenType.String, sb.ToString()));
                continue;
            }

            // Single-quoted sheet name: 'Sheet Name'
            if (ch == '\'')
            {
                i++;
                var sb = new StringBuilder();
                bool closed = false;
                while (i < n)
                {
                    if (formula[i] == '\'')
                    {
                        if (i + 1 < n && formula[i + 1] == '\'')
                        {
                            sb.Append('\'');
                            i += 2;
                        }
                        else
                        {
                            i++; // closing quote
                            closed = true;
                            break;
                        }
                    }
                    else
                    {
                        sb.Append(formula[i]);
                        i++;
                    }
                }
                if (!closed)
                    throw new FormatException("Unterminated quoted identifier.");
                tokens.Add(new Token(TokenType.Identifier, sb.ToString()));
                continue;
            }

            // Number literal
            if (char.IsDigit(ch) || (ch == '.' && i + 1 < n && char.IsDigit(formula[i + 1])))
            {
                int start = i;
                bool hasDot = false;
                while (i < n && (char.IsDigit(formula[i]) || (!hasDot && formula[i] == '.')))
                {
                    if (formula[i] == '.') hasDot = true;
                    i++;
                }
                if (i < n && (formula[i] == 'e' || formula[i] == 'E'))
                {
                    i++;
                    if (i < n && (formula[i] == '+' || formula[i] == '-')) i++;
                    while (i < n && char.IsDigit(formula[i])) i++;
                }

                string numStr = formula[start..i];
                double val = double.Parse(numStr, CultureInfo.InvariantCulture);
                tokens.Add(new Token(TokenType.Number, numStr, val));
                continue;
            }

            // Error literal or identifier
            if (ch == '#' || ch == '$' || char.IsLetter(ch) || ch == '_')
            {
                int start = i;
                if (ch == '#')
                {
                    i++;
                    while (i < n && (char.IsLetterOrDigit(formula[i]) || formula[i] == '/' || formula[i] == '!' || formula[i] == '?'))
                        i++;
                }
                else
                {
                    while (i < n && (char.IsLetterOrDigit(formula[i]) || formula[i] == '_' || formula[i] == '$'))
                        i++;
                }
                string id = formula[start..i];
                tokens.Add(new Token(TokenType.Identifier, id));
                continue;
            }

            // Operators
            switch (ch)
            {
                case '+': tokens.Add(new Token(TokenType.Plus, "+")); i++; break;
                case '-': tokens.Add(new Token(TokenType.Minus, "-")); i++; break;
                case '*': tokens.Add(new Token(TokenType.Star, "*")); i++; break;
                case '/': tokens.Add(new Token(TokenType.Slash, "/")); i++; break;
                case '^': tokens.Add(new Token(TokenType.Caret, "^")); i++; break;
                case '%': tokens.Add(new Token(TokenType.Percent, "%")); i++; break;
                case '&': tokens.Add(new Token(TokenType.Ampersand, "&")); i++; break;
                case '(': tokens.Add(new Token(TokenType.LParen, "(")); i++; break;
                case ')': tokens.Add(new Token(TokenType.RParen, ")")); i++; break;
                case ',': tokens.Add(new Token(TokenType.Comma, ",")); i++; break;
                case ':': tokens.Add(new Token(TokenType.Colon, ":")); i++; break;
                case '=': tokens.Add(new Token(TokenType.Equal, "=")); i++; break;
                case '<':
                    if (i + 1 < n && formula[i + 1] == '>')
                    {
                        tokens.Add(new Token(TokenType.NotEqual, "<>"));
                        i += 2;
                    }
                    else if (i + 1 < n && formula[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenType.LessEqual, "<="));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenType.Less, "<"));
                        i++;
                    }
                    break;
                case '>':
                    if (i + 1 < n && formula[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenType.GreaterEqual, ">="));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenType.Greater, ">"));
                        i++;
                    }
                    break;
                case '!':
                    if (i + 1 < n && formula[i + 1] == '=')
                    {
                        tokens.Add(new Token(TokenType.NotEqual, "!="));
                        i += 2;
                    }
                    else
                    {
                        tokens.Add(new Token(TokenType.Exclamation, "!"));
                        i++;
                    }
                    break;
                default:
                    throw new FormatException($"Unexpected character '{ch}' at position {i}");
            }
        }

        tokens.Add(new Token(TokenType.EndOfInput, string.Empty));
        return tokens;
    }

    private sealed class ParserState(List<Token> tokens)
    {
        private int _pos = 0;

        private Token Peek() => _pos < tokens.Count ? tokens[_pos] : new Token(TokenType.EndOfInput, string.Empty);

        private Token Next() => _pos < tokens.Count ? tokens[_pos++] : new Token(TokenType.EndOfInput, string.Empty);

        public void Expect(TokenType type)
        {
            var tok = Next();
            if (tok.Type != type)
                throw new FormatException($"Expected token {type} but found {tok.Type} ('{tok.StringValue}')");
        }

        public FormulaNode ParseExpression(int minPrecedence = 1, int depth = 1)
        {
            var left = ParseUnary(depth);

            while (true)
            {
                var token = Peek();
                int prec = GetBinaryPrecedence(token.Type);
                if (prec < minPrecedence)
                    break;

                Next();
                var op = ToBinaryOp(token.Type);
                int nextMinPrec = (op == BinaryOp.Pow) ? prec : prec + 1;
                var right = ParseExpression(nextMinPrec, depth + 1);

                left = new BinaryOpNode(op, left, right);
            }

            return left;
        }

        private FormulaNode ParseUnary(int depth)
        {
            if (depth > MaxFormulaDepth)
                throw new FormulaBudgetException();
            var token = Peek();
            if (token.Type == TokenType.Plus)
            {
                Next();
                return new UnaryOpNode(UnaryOp.Plus, ParseUnary(depth + 1));
            }
            if (token.Type == TokenType.Minus)
            {
                Next();
                return new UnaryOpNode(UnaryOp.Negate, ParseUnary(depth + 1));
            }

            var node = ParsePrimary(depth);

            while (Peek().Type == TokenType.Percent)
            {
                Next();
                node = new UnaryOpNode(UnaryOp.Percent, node);
            }

            return node;
        }

        private FormulaNode ParsePrimary(int depth)
        {
            var token = Peek();
            if (token.Type == TokenType.Number)
            {
                Next();
                // Check if row range like 1:5
                if (Peek().Type == TokenType.Colon)
                {
                    int saved = _pos;
                    Next(); // consume colon
                    if (Peek().Type == TokenType.Number)
                    {
                        var nextNum = Next();
                        if (int.TryParse(token.StringValue, NumberStyles.None, CultureInfo.InvariantCulture, out int r1) &&
                            int.TryParse(nextNum.StringValue, NumberStyles.None, CultureInfo.InvariantCulture, out int r2) &&
                            r1 > 0 && r2 > 0)
                        {
                            return new CellRangeNode(CellRangeAddress.ForRows(r1 - 1, r2 - 1));
                        }
                    }
                    _pos = saved; // backtrack if not row range
                }
                return new LiteralNode(CellValue.FromNumber(token.NumberValue));
            }

            if (token.Type == TokenType.String)
            {
                Next();
                return new LiteralNode(CellValue.FromText(token.StringValue));
            }

            if (token.Type == TokenType.LParen)
            {
                Next();
                var expr = ParseExpression(depth: depth + 1);
                Expect(TokenType.RParen);
                return expr;
            }

            if (token.Type == TokenType.Identifier)
            {
                Next();
                string text = token.StringValue;

                // Function call
                if (Peek().Type == TokenType.LParen)
                {
                    Next(); // consume '('
                    var args = new List<FormulaNode>();
                    if (Peek().Type != TokenType.RParen)
                    {
                        while (true)
                        {
                            args.Add(ParseExpression(depth: depth + 1));
                            if (Peek().Type == TokenType.Comma)
                            {
                                Next();
                            }
                            else
                            {
                                break;
                            }
                        }
                    }
                    Expect(TokenType.RParen);
                    return new FunctionCallNode(text.ToUpperInvariant(), args);
                }

                // Cross-sheet reference: Sheet1!A1, 'Sheet 2'!A1:B3, Sheet1!A:B
                if (Peek().Type == TokenType.Exclamation)
                {
                    Next(); // consume '!'
                    var refToken = Next();
                    if (refToken.Type != TokenType.Identifier)
                        throw new FormatException($"Expected cell reference after '!' but got {refToken.Type}");

                    string cellRefText = refToken.StringValue;
                    if (CellAddress.TryParse(cellRefText, out var sheetCellAddr))
                    {
                        if (Peek().Type == TokenType.Colon)
                        {
                            Next(); // consume ':'
                            var nextTok = Next();
                            if (nextTok.Type == TokenType.Identifier && CellAddress.TryParse(nextTok.StringValue, out var endAddr))
                            {
                                return new SheetRangeNode(text, new CellRangeAddress(sheetCellAddr, endAddr));
                            }
                            throw new FormatException($"Invalid range endpoint after ':' at {nextTok.StringValue}");
                        }
                        return new SheetRefNode(text, sheetCellAddr);
                    }

                    string cleanRef = cellRefText.Replace("$", "");
                    if (CellAddress.TryLettersToColumn(cleanRef, out int sheetCol1) && Peek().Type == TokenType.Colon)
                    {
                        Next(); // consume ':'
                        var nextTok = Next();
                        if (nextTok.Type == TokenType.Identifier && CellAddress.TryLettersToColumn(nextTok.StringValue.Replace("$", ""), out int sheetCol2))
                        {
                            return new SheetRangeNode(text, CellRangeAddress.ForColumns(sheetCol1, sheetCol2));
                        }
                    }

                    throw new FormatException($"Invalid cell reference '{cellRefText}' after '{text}!'");
                }

                // Boolean literals
                if (string.Equals(text, "TRUE", StringComparison.OrdinalIgnoreCase))
                    return new LiteralNode(CellValue.True);
                if (string.Equals(text, "FALSE", StringComparison.OrdinalIgnoreCase))
                    return new LiteralNode(CellValue.False);

                // Directional keywords
                if (string.Equals(text, "ABOVE", StringComparison.OrdinalIgnoreCase))
                    return new DirectionalRangeNode(DirectionalRangeKind.Above);
                if (string.Equals(text, "BELOW", StringComparison.OrdinalIgnoreCase))
                    return new DirectionalRangeNode(DirectionalRangeKind.Below);
                if (string.Equals(text, "LEFT", StringComparison.OrdinalIgnoreCase))
                    return new DirectionalRangeNode(DirectionalRangeKind.Left);
                if (string.Equals(text, "RIGHT", StringComparison.OrdinalIgnoreCase))
                    return new DirectionalRangeNode(DirectionalRangeKind.Right);

                // Cell reference or cell range
                if (CellAddress.TryParse(text, out var cellAddr))
                {
                    if (Peek().Type == TokenType.Colon)
                    {
                        Next(); // consume ':'
                        var nextTok = Next();
                        if (nextTok.Type == TokenType.Identifier && CellAddress.TryParse(nextTok.StringValue, out var endAddr))
                        {
                            return new CellRangeNode(new CellRangeAddress(cellAddr, endAddr));
                        }
                        throw new FormatException($"Invalid range endpoint after ':' at {nextTok.StringValue}");
                    }
                    return new CellRefNode(cellAddr);
                }

                // Column range like A:B
                string cleanText = text.Replace("$", "");
                if (CellAddress.TryLettersToColumn(cleanText, out int col1) && Peek().Type == TokenType.Colon)
                {
                    int saved = _pos;
                    Next(); // consume ':'
                    var nextTok = Peek();
                    if (nextTok.Type == TokenType.Identifier && CellAddress.TryLettersToColumn(nextTok.StringValue.Replace("$", ""), out int col2))
                    {
                        Next();
                        return new CellRangeNode(CellRangeAddress.ForColumns(col1, col2));
                    }
                    _pos = saved; // backtrack
                }

                // Error literals
                if (FormulaErrorExtensions.TryParse(text, out var err))
                    return new LiteralNode(CellValue.FromError(err));

                throw new FormatException($"Unknown identifier or reference: '{text}'");
            }

            throw new FormatException($"Unexpected token: {token.Type} ('{token.StringValue}')");
        }

        private static int GetBinaryPrecedence(TokenType type) => type switch
        {
            TokenType.Equal or TokenType.NotEqual or TokenType.Less or TokenType.LessEqual or
            TokenType.Greater or TokenType.GreaterEqual => 1,
            TokenType.Ampersand => 2,
            TokenType.Plus or TokenType.Minus => 3,
            TokenType.Star or TokenType.Slash => 4,
            TokenType.Caret => 5,
            _ => 0
        };

        private static BinaryOp ToBinaryOp(TokenType type) => type switch
        {
            TokenType.Equal => BinaryOp.Equal,
            TokenType.NotEqual => BinaryOp.NotEqual,
            TokenType.Less => BinaryOp.Less,
            TokenType.LessEqual => BinaryOp.LessEqual,
            TokenType.Greater => BinaryOp.Greater,
            TokenType.GreaterEqual => BinaryOp.GreaterEqual,
            TokenType.Ampersand => BinaryOp.Concat,
            TokenType.Plus => BinaryOp.Add,
            TokenType.Minus => BinaryOp.Sub,
            TokenType.Star => BinaryOp.Mul,
            TokenType.Slash => BinaryOp.Div,
            TokenType.Caret => BinaryOp.Pow,
            _ => throw new InvalidOperationException($"Not a binary operator: {type}")
        };
    }
}

/// <summary>
/// Evaluation result of all formulas in a <see cref="DocumentTable"/>.
/// </summary>
public sealed class TableEvaluationResult
{
    private readonly Dictionary<CellAddress, CellValue> _values;
    private readonly Dictionary<CellAddress, FormulaError> _errors;
    private readonly HashSet<CellAddress> _cyclicCells;
    private readonly IReadOnlyDictionary<CellAddress, IReadOnlySet<CellAddress>> _dependencies;

    internal TableEvaluationResult(
        DocumentTable table,
        Dictionary<CellAddress, CellValue> values,
        Dictionary<CellAddress, FormulaError> errors,
        HashSet<CellAddress> cyclicCells,
        Dictionary<CellAddress, HashSet<CellAddress>>? dependencies = null)
    {
        Table = table;
        _values = values;
        _errors = errors;
        _cyclicCells = cyclicCells;
        _dependencies = dependencies != null
            ? dependencies.ToDictionary(k => k.Key, v => (IReadOnlySet<CellAddress>)v.Value)
            : new Dictionary<CellAddress, IReadOnlySet<CellAddress>>();
    }

    /// <summary>The evaluated table.</summary>
    public DocumentTable Table { get; }

    /// <summary>Map of all cell values (both static and formula-computed).</summary>
    public IReadOnlyDictionary<CellAddress, CellValue> Values => _values;

    /// <summary>Map of cells that resulted in calculation errors.</summary>
    public IReadOnlyDictionary<CellAddress, FormulaError> Errors => _errors;

    /// <summary>Set of cells that participated in or transitively depended on a circular reference.</summary>
    public IReadOnlySet<CellAddress> CyclicCells => _cyclicCells;

    /// <summary>Map of formula cells to their set of dependencies.</summary>
    public IReadOnlyDictionary<CellAddress, IReadOnlySet<CellAddress>> Dependencies => _dependencies;

    /// <summary>Gets the evaluated cell value at the specified coordinate.</summary>
    public CellValue GetValue(int row, int column) => GetValue(new CellAddress(row, column));

    /// <summary>Gets the evaluated cell value at the specified address.</summary>
    public CellValue GetValue(CellAddress address) =>
        _values.TryGetValue(address, out var val) ? val : CellValue.Empty;

    public CellValue this[int row, int column] => GetValue(row, column);
    public CellValue this[CellAddress address] => GetValue(address);

    /// <summary>Returns true if the cell produced a calculation error.</summary>
    public bool TryGetError(int row, int column, out FormulaError error) =>
        TryGetError(new CellAddress(row, column), out error);

    /// <summary>Returns true if the cell produced a calculation error.</summary>
    public bool TryGetError(CellAddress address, out FormulaError error) =>
        _errors.TryGetValue(address, out error);

    public bool HasErrors => _errors.Count > 0;
    public bool HasCycles => _cyclicCells.Count > 0;

    /// <summary>
    /// Gets the formatted visual presentation for the cell at the specified coordinate,
    /// taking into account the cell's <see cref="TableCell.NumberFormat"/> and locale.
    /// </summary>
    public FormattedCellResult GetFormattedValue(int row, int column, CultureInfo? culture = null) =>
        GetFormattedValue(new CellAddress(row, column), culture);

    /// <summary>
    /// Gets the formatted visual presentation for the cell at the specified address,
    /// taking into account the cell's <see cref="TableCell.NumberFormat"/> and locale.
    /// </summary>
    public FormattedCellResult GetFormattedValue(CellAddress address, CultureInfo? culture = null)
    {
        var val = GetValue(address);
        string? format = null;
        var grid = TableGrid.FromTable(Table);
        if (address.Row >= 0 && address.Row < grid.RowCount && address.Column >= 0 && address.Column < grid.ColumnCount)
        {
            var slot = grid.GetSlot(address.Row, address.Column);
            format = slot.RootCell?.NumberFormat;
        }

        return CellNumberFormatter.Format(val, format, culture);
    }
}

/// <summary>
/// Recalculation and dependency DAG engine for spreadsheet and table formulas.
/// </summary>
public static class TableFormulaEngine
{
    // Keep the previous maximum range size without limiting its starting row or column.
    private const int MaxCrossSheetRangeCells = 1001 * 257;
    private const int MaxFormulaWork = MaxCrossSheetRangeCells;
    private const int MaxEvaluationWork = 4_000_000;

    private sealed class FormulaWorkLimitException : Exception;

    /// <summary>
    /// Evaluates all formulas in a <see cref="DocumentTable"/> using document paragraphs or cell properties.
    /// </summary>
    public static TableEvaluationResult Evaluate(
        DocumentTable table,
        RichTextDocument? document = null,
        IReadOnlyDictionary<CellAddress, CellValue>? initialValues = null,
        Func<string, CellAddress, CellValue>? crossSheetLookup = null)
    {
        var grid = TableGrid.FromTable(table);
        int rowCount = grid.RowCount;
        int colCount = grid.ColumnCount;

        var staticValues = new Dictionary<CellAddress, CellValue>();
        var formulaTexts = new Dictionary<CellAddress, string>();
        var formulaAsts = new Dictionary<CellAddress, FormulaNode>();
        var errors = new Dictionary<CellAddress, FormulaError>();
        var evaluatedValues = new Dictionary<CellAddress, CellValue>();

        // 1. Gather all cells and detect formulas vs static values
        foreach (var slot in grid.RootSlots())
        {
            int r = slot.Row;
            int c = slot.Column;
            var addr = new CellAddress(r, c);
            var cell = slot.RootCell!;

            // Check explicit formula
            if (!string.IsNullOrWhiteSpace(cell.Formula))
            {
                formulaTexts[addr] = cell.Formula;
                continue;
            }

            // Explicit initial value override for cells without formula
            if (initialValues != null && initialValues.TryGetValue(addr, out var initVal))
            {
                staticValues[addr] = initVal;
                continue;
            }

            // Check cell explicit value
            if (cell.Value.HasValue)
            {
                staticValues[addr] = cell.Value.Value;
                continue;
            }

            // Check document text
            string cellText = string.Empty;
            if (document != null && cell.ParagraphCount > 0 && cell.ParagraphIndex < document.Paragraphs.Count)
            {
                if (cell.ParagraphCount == 1)
                {
                    cellText = document.Paragraphs[cell.ParagraphIndex].Text;
                }
                else
                {
                    var sb = new StringBuilder();
                    for (int pi = 0; pi < cell.ParagraphCount; pi++)
                    {
                        int pIdx = cell.ParagraphIndex + pi;
                        if (pIdx < document.Paragraphs.Count)
                        {
                            if (sb.Length > 0) sb.Append('\n');
                            sb.Append(document.Paragraphs[pIdx].Text);
                        }
                    }
                    cellText = sb.ToString();
                }
            }

            string trimmed = cellText.Trim();
            if (trimmed.StartsWith('='))
            {
                formulaTexts[addr] = trimmed;
            }
            else
            {
                staticValues[addr] = CellValue.Parse(cellText);
            }
        }

        if (initialValues != null)
        {
            foreach (var (addr, initVal) in initialValues)
            {
                if (!staticValues.ContainsKey(addr) && !formulaTexts.ContainsKey(addr))
                    staticValues[addr] = initVal;
            }
        }

        // 2. Parse formulas into ASTs
        var dependencies = new Dictionary<CellAddress, HashSet<CellAddress>>();
        int remainingWork = MaxEvaluationWork;
        foreach (var (addr, text) in formulaTexts)
        {
            FormulaError error = FormulaError.Num;
            if (remainingWork > 0 && FormulaParser.TryParse(text, out var ast, out error))
            {
                var deps = new HashSet<CellAddress>();
                int allowed = Math.Min(remainingWork, MaxFormulaWork);
                int remaining = allowed;
                bool complete = TryExtractDependencies(ast!, addr, rowCount, colCount, grid, deps, ref remaining);
                remainingWork -= allowed - remaining;
                if (complete)
                {
                    formulaAsts[addr] = ast!;
                    dependencies[addr] = deps;
                    continue;
                }
                error = FormulaError.Num;
            }

            errors[addr] = error;
            evaluatedValues[addr] = CellValue.FromError(error);
        }

        var (topoOrder, inCycle) = OrderFormulas(dependencies);

        // Mark all cyclic cells
        foreach (var cyclic in inCycle)
        {
            errors[cyclic] = FormulaError.Cycle;
            evaluatedValues[cyclic] = CellValue.FromError(FormulaError.Cycle);
        }

        Func<string, TableGrid?>? crossSheetGrid = null;
        if (crossSheetLookup == null && document != null && document.Tables.Count > 1)
        {
            var tableMap = new Dictionary<string, DocumentTable>(StringComparer.OrdinalIgnoreCase);
            for (int t = 0; t < document.Tables.Count; t++)
            {
                var docTable = document.Tables[t];
                string name = !string.IsNullOrWhiteSpace(docTable.Name) ? docTable.Name : $"Sheet{t + 1}";
                tableMap[name] = docTable;
            }

            crossSheetGrid = sheetName => tableMap.TryGetValue(sheetName, out DocumentTable? targetTable)
                ? targetTable.ToGrid()
                : null;
            crossSheetLookup = (sName, cAddr) =>
            {
                if (crossSheetGrid(sName) is not TableGrid targetGrid)
                    return CellValue.FromError(FormulaError.Ref);
                if (cAddr.Row < 0 || cAddr.Row >= targetGrid.RowCount || cAddr.Column < 0 || cAddr.Column >= targetGrid.ColumnCount)
                    return CellValue.FromError(FormulaError.Ref);
                var slot = targetGrid.GetSlot(cAddr.Row, cAddr.Column);
                if (!slot.IsOccupied || slot.IsContinuation || slot.RootCell is null)
                    return CellValue.Empty;
                if (slot.RootCell.Value.HasValue)
                    return slot.RootCell.Value.Value;
                if (document != null && slot.RootCell.ParagraphCount > 0 && slot.RootCell.ParagraphIndex < document.ParagraphCount)
                    return CellValue.Parse(document.Paragraphs[slot.RootCell.ParagraphIndex].Text);
                return CellValue.Empty;
            };
        }

        // 4. Evaluate acyclic formulas in topological order
        var evalContext = new FormulaContext(rowCount, colCount, grid, staticValues, evaluatedValues,
            crossSheetLookup, crossSheetGrid, remainingWork);

        foreach (var addr in topoOrder)
        {
            if (!inCycle.Contains(addr) && formulaAsts.TryGetValue(addr, out var ast))
            {
                evalContext.BeginFormula(addr);
                CellValue res;
                try
                {
                    res = EvaluateNode(ast, evalContext);
                }
                catch (FormulaWorkLimitException)
                {
                    res = CellValue.FromError(FormulaError.Num);
                }
                evaluatedValues[addr] = res;
                if (res.IsError)
                    errors[addr] = res.Error;
            }
        }

        // 5. Combine static values and evaluated values into final result dictionary
        var finalValues = new Dictionary<CellAddress, CellValue>(staticValues);
        foreach (var (k, v) in evaluatedValues)
            finalValues[k] = v;

        return new TableEvaluationResult(table, finalValues, errors, inCycle, dependencies);
    }

    private static (List<CellAddress> Order, HashSet<CellAddress> Cycles) OrderFormulas(
        Dictionary<CellAddress, HashSet<CellAddress>> dependencies)
    {
        var seen = new HashSet<CellAddress>();
        var order = new List<CellAddress>(dependencies.Count);
        var incoming = new Dictionary<CellAddress, List<CellAddress>>();
        var pending = new Stack<(CellAddress Cell, HashSet<CellAddress>.Enumerator Edges)>();

        // Finish each dependency before its caller. Record the reverse graph
        // while walking the edges so the second pass can find exact cycles.
        foreach (CellAddress root in dependencies.Keys)
        {
            if (!seen.Add(root))
                continue;
            pending.Push((root, dependencies[root].GetEnumerator()));
            while (pending.TryPop(out var frame))
            {
                if (!frame.Edges.MoveNext())
                {
                    order.Add(frame.Cell);
                    continue;
                }

                pending.Push(frame);
                CellAddress next = frame.Edges.Current;
                if (!dependencies.TryGetValue(next, out HashSet<CellAddress>? nextEdges))
                    continue;

                if (!incoming.TryGetValue(next, out List<CellAddress>? callers))
                    incoming[next] = callers = [];
                callers.Add(frame.Cell);
                if (seen.Add(next))
                    pending.Push((next, nextEdges.GetEnumerator()));
            }
        }

        // Reverse finishing order identifies the strongly connected components
        // of the reverse graph. Other callers can receive a cycle error when
        // they evaluate, while only members of a cycle belong in CyclicCells.
        var cycles = new HashSet<CellAddress>();
        seen.Clear();
        var reversePending = new Stack<CellAddress>();
        var component = new List<CellAddress>();
        for (int i = order.Count - 1; i >= 0; i--)
        {
            CellAddress root = order[i];
            if (!seen.Add(root))
                continue;

            component.Clear();
            reversePending.Push(root);
            while (reversePending.TryPop(out CellAddress cell))
            {
                component.Add(cell);
                if (incoming.TryGetValue(cell, out List<CellAddress>? callers))
                {
                    foreach (CellAddress caller in callers)
                    {
                        if (seen.Add(caller))
                            reversePending.Push(caller);
                    }
                }
            }

            if (component.Count > 1 || dependencies[root].Contains(root))
                cycles.UnionWith(component);
        }

        return (order, cycles);
    }

    /// <summary>
    /// Parses a formula expression and extracts all cell dependencies.
    /// </summary>
    public static IReadOnlySet<CellAddress> ExtractDependencies(
        string formula,
        CellAddress currentCell,
        int totalRows,
        int totalCols,
        TableGrid? grid = null)
    {
        if (string.IsNullOrWhiteSpace(formula))
            return new HashSet<CellAddress>();

        if (!FormulaParser.TryParse(formula, out var ast, out _))
            return new HashSet<CellAddress>();

        var deps = new HashSet<CellAddress>();
        grid ??= TableGrid.FromTable(new DocumentTable(0, 0, []));
        int remaining = MaxFormulaWork;
        return TryExtractDependencies(ast!, currentCell, totalRows, totalCols, grid, deps, ref remaining)
            ? deps
            : new HashSet<CellAddress>();
    }

    public static void ExtractDependencies(
        FormulaNode node,
        CellAddress currentCell,
        int totalRows,
        int totalCols,
        TableGrid grid,
        HashSet<CellAddress> deps)
    {
        int remaining = MaxFormulaWork;
        var collected = new HashSet<CellAddress>();
        if (!TryExtractDependencies(node, currentCell, totalRows, totalCols, grid, collected, ref remaining))
            throw new InvalidOperationException("The formula's dependencies exceed the supported work budget.");
        deps.UnionWith(collected);
    }

    private static bool TryExtractDependencies(
        FormulaNode node, CellAddress currentCell, int totalRows, int totalCols,
        TableGrid grid, HashSet<CellAddress> deps, ref int remaining)
    {
        var pending = new Stack<FormulaNode>();
        pending.Push(node);
        while (pending.TryPop(out FormulaNode? current))
        {
            if (remaining == 0)
                return false;
            remaining--;

            switch (current)
            {
                case CellRefNode cellRef:
                    AddCellDependency(cellRef.Address, totalRows, totalCols, grid, deps);
                    break;
                case CellRangeNode rangeNode:
                    var (_, _, rows, columns) = rangeNode.Range.ClipTo(totalRows, totalCols);
                    long positions = (long)rows * columns;
                    if (positions > remaining)
                        return false;
                    remaining -= (int)positions;
                    foreach (var addr in rangeNode.Range.EnumerateCells(totalRows, totalCols))
                        AddCellDependency(addr, totalRows, totalCols, grid, deps);
                    break;
                case DirectionalRangeNode dirNode:
                    foreach (var addr in EnumerateDirectionalCells(dirNode.Kind, currentCell, totalRows, totalCols))
                    {
                        if (remaining == 0)
                            return false;
                        remaining--;
                        AddCellDependency(addr, totalRows, totalCols, grid, deps);
                    }
                    break;
                case UnaryOpNode unary:
                    pending.Push(unary.Operand);
                    break;
                case BinaryOpNode binary:
                    pending.Push(binary.Right);
                    pending.Push(binary.Left);
                    break;
                case FunctionCallNode function:
                    if (function.Arguments.Count > remaining - pending.Count)
                        return false;
                    for (int i = function.Arguments.Count - 1; i >= 0; i--)
                        pending.Push(function.Arguments[i]);
                    break;
            }
        }

        return true;
    }

    private static void AddCellDependency(
        CellAddress addr,
        int totalRows,
        int totalCols,
        TableGrid grid,
        HashSet<CellAddress> deps)
    {
        if (addr.Row >= 0 && addr.Row < totalRows && addr.Column >= 0 && addr.Column < totalCols)
        {
            var slot = grid.GetSlot(addr.Row, addr.Column);
            if (slot.IsOccupied)
            {
                deps.Add(new CellAddress(slot.RootRow, slot.RootColumn));
            }
            else
            {
                deps.Add(addr);
            }
        }
    }

    private static IEnumerable<CellAddress> EnumerateDirectionalCells(
        DirectionalRangeKind kind,
        CellAddress currentCell,
        int totalRows,
        int totalCols)
    {
        switch (kind)
        {
            case DirectionalRangeKind.Above:
                for (int r = 0; r < currentCell.Row; r++)
                    yield return new CellAddress(r, currentCell.Column);
                break;
            case DirectionalRangeKind.Below:
                for (int r = currentCell.Row + 1; r < totalRows; r++)
                    yield return new CellAddress(r, currentCell.Column);
                break;
            case DirectionalRangeKind.Left:
                for (int c = 0; c < currentCell.Column; c++)
                    yield return new CellAddress(currentCell.Row, c);
                break;
            case DirectionalRangeKind.Right:
                for (int c = currentCell.Column + 1; c < totalCols; c++)
                    yield return new CellAddress(currentCell.Row, c);
                break;
        }
    }

    private sealed class FormulaContext(
        int totalRows,
        int totalCols,
        TableGrid grid,
        Dictionary<CellAddress, CellValue> staticValues,
        Dictionary<CellAddress, CellValue> evaluatedValues,
        Func<string, CellAddress, CellValue>? crossSheetLookup,
        Func<string, TableGrid?>? crossSheetGrid,
        int remainingWork)
    {
        public int TotalRows => totalRows;
        public int TotalCols => totalCols;
        public TableGrid Grid => grid;
        private int _remainingFormulaWork;

        public CellAddress CurrentCell { get; private set; }

        public void BeginFormula(CellAddress address)
        {
            CurrentCell = address;
            _remainingFormulaWork = MaxFormulaWork;
        }

        private void ChargeReference()
        {
            if (remainingWork == 0 || _remainingFormulaWork == 0)
                throw new FormulaWorkLimitException();
            remainingWork--;
            _remainingFormulaWork--;
        }

        public CellValue GetCellValue(CellAddress addr)
        {
            ChargeReference();
            if (addr.Row < 0 || addr.Row >= totalRows || addr.Column < 0 || addr.Column >= totalCols)
                return CellValue.FromError(FormulaError.Ref);

            var slot = grid.GetSlot(addr.Row, addr.Column);
            if (!slot.IsOccupied)
                return staticValues.GetValueOrDefault(addr, CellValue.Empty);

            if (slot.IsContinuation)
                return CellValue.Empty;

            var rootAddr = new CellAddress(slot.RootRow, slot.RootColumn);
            if (evaluatedValues.TryGetValue(rootAddr, out var evalVal))
                return evalVal;
            if (staticValues.TryGetValue(rootAddr, out var statVal))
                return statVal;

            return CellValue.Empty;
        }

        public CellValue GetSheetCellValue(string sheetName, CellAddress addr)
        {
            ChargeReference();
            if (crossSheetLookup != null)
                return crossSheetLookup(sheetName, addr);
            return CellValue.FromError(FormulaError.Ref);
        }

        public FormulaError GetSheetRangeSize(string sheetName, CellRangeAddress range, out int rows, out int columns)
        {
            rows = columns = 0;
            if (crossSheetLookup is null)
                return FormulaError.Ref;

            int endRow = range.EndRow;
            int endColumn = range.EndCol;
            if (crossSheetGrid is not null)
            {
                if (crossSheetGrid(sheetName) is not TableGrid target)
                    return FormulaError.Ref;
                if (range.IsWholeColumn)
                    endRow = target.RowCount - 1;
                if (range.IsWholeRow)
                    endColumn = target.ColumnCount - 1;
            }
            else if (range.IsWholeColumn || range.IsWholeRow)
            {
                // An address-only callback cannot specify the extent of a sheet.
                return FormulaError.Ref;
            }

            long rowCount = (long)endRow - range.StartRow + 1;
            long columnCount = (long)endColumn - range.StartCol + 1;
            if (rowCount <= 0 || columnCount <= 0)
                return FormulaError.Ref;
            if (rowCount > MaxCrossSheetRangeCells || columnCount > MaxCrossSheetRangeCells ||
                rowCount * columnCount > MaxCrossSheetRangeCells)
            {
                return FormulaError.Num;
            }

            rows = (int)rowCount;
            columns = (int)columnCount;
            return FormulaError.None;
        }
    }

    private static CellValue EvaluateNode(FormulaNode node, FormulaContext ctx)
    {
        switch (node)
        {
            case LiteralNode lit:
                return lit.Value;

            case CellRefNode cellRef:
                return ctx.GetCellValue(cellRef.Address);

            case SheetRefNode sheetRef:
                return ctx.GetSheetCellValue(sheetRef.SheetName, sheetRef.Address);

            case CellRangeNode range:
                // Scalar evaluation takes the top-left cell
                var (row, column, rows, columns) = range.Range.ClipTo(ctx.TotalRows, ctx.TotalCols);
                return rows > 0 && columns > 0
                    ? ctx.GetCellValue(new CellAddress(row, column))
                    : CellValue.FromError(FormulaError.Ref);

            case SheetRangeNode sheetRange:
                FormulaError rangeError = ctx.GetSheetRangeSize(sheetRange.SheetName, sheetRange.Range, out _, out _);
                return rangeError == FormulaError.None
                    ? ctx.GetSheetCellValue(sheetRange.SheetName, sheetRange.Range.Start)
                    : CellValue.FromError(rangeError);

            case DirectionalRangeNode dir:
                using (var cells = EnumerateDirectionalCells(dir.Kind, ctx.CurrentCell, ctx.TotalRows, ctx.TotalCols).GetEnumerator())
                    return cells.MoveNext() ? ctx.GetCellValue(cells.Current) : CellValue.Empty;

            case UnaryOpNode unary:
                return EvaluateUnary(unary, ctx);

            case BinaryOpNode binary:
                return EvaluateBinary(binary, ctx);

            case FunctionCallNode func:
                return EvaluateFunction(func, ctx);

            default:
                return CellValue.FromError(FormulaError.Value);
        }
    }

    private static CellValue EvaluateUnary(UnaryOpNode unary, FormulaContext ctx)
    {
        var val = EvaluateNode(unary.Operand, ctx);
        if (val.IsError) return val;

        switch (unary.Op)
        {
            case UnaryOp.Plus:
                if (!val.AsDouble(out double p)) return CellValue.FromError(FormulaError.Value);
                return CellValue.FromNumber(p);

            case UnaryOp.Negate:
                if (!val.AsDouble(out double n)) return CellValue.FromError(FormulaError.Value);
                return CellValue.FromNumber(-n);

            case UnaryOp.Percent:
                if (!val.AsDouble(out double pct)) return CellValue.FromError(FormulaError.Value);
                return CellValue.FromNumber(pct / 100.0);

            default:
                return CellValue.FromError(FormulaError.Value);
        }
    }

    private static CellValue EvaluateBinary(BinaryOpNode binary, FormulaContext ctx)
    {
        var left = EvaluateNode(binary.Left, ctx);
        if (left.IsError) return left;
        var right = EvaluateNode(binary.Right, ctx);
        if (right.IsError) return right;

        switch (binary.Op)
        {
            case BinaryOp.Add:
            case BinaryOp.Sub:
            case BinaryOp.Mul:
            case BinaryOp.Div:
            case BinaryOp.Pow:
                if (!left.AsDouble(out double l) || !right.AsDouble(out double r))
                    return CellValue.FromError(FormulaError.Value);

                switch (binary.Op)
                {
                    case BinaryOp.Add: return CellValue.FromNumber(l + r);
                    case BinaryOp.Sub: return CellValue.FromNumber(l - r);
                    case BinaryOp.Mul: return CellValue.FromNumber(l * r);
                    case BinaryOp.Div:
                        if (r == 0) return CellValue.FromError(FormulaError.Div0);
                        return CellValue.FromNumber(l / r);
                    case BinaryOp.Pow:
                        double pow = Math.Pow(l, r);
                        if (double.IsNaN(pow) || double.IsInfinity(pow))
                            return CellValue.FromError(FormulaError.Num);
                        return CellValue.FromNumber(pow);
                }
                break;

            case BinaryOp.Concat:
                return CellValue.FromText(left.Format() + right.Format());

            case BinaryOp.Equal:
            case BinaryOp.NotEqual:
            case BinaryOp.Less:
            case BinaryOp.LessEqual:
            case BinaryOp.Greater:
            case BinaryOp.GreaterEqual:
                int cmp = CompareValues(left, right);
                bool res = binary.Op switch
                {
                    BinaryOp.Equal => cmp == 0,
                    BinaryOp.NotEqual => cmp != 0,
                    BinaryOp.Less => cmp < 0,
                    BinaryOp.LessEqual => cmp <= 0,
                    BinaryOp.Greater => cmp > 0,
                    BinaryOp.GreaterEqual => cmp >= 0,
                    _ => false
                };
                return CellValue.FromBoolean(res);
        }

        return CellValue.FromError(FormulaError.Value);
    }

    private static int CompareValues(CellValue a, CellValue b)
    {
        if (a.IsNumber && b.IsNumber)
            return a.Number.CompareTo(b.Number);

        if (a.IsBoolean && b.IsBoolean)
            return a.Boolean.CompareTo(b.Boolean);

        if (a.IsNumber && b.AsDouble(out double bNum))
            return a.Number.CompareTo(bNum);

        if (b.IsNumber && a.AsDouble(out double aNum))
            return aNum.CompareTo(b.Number);

        return string.Compare(a.Format(), b.Format(), StringComparison.OrdinalIgnoreCase);
    }

    private static CellValue EvaluateFunction(FunctionCallNode func, FormulaContext ctx)
    {
        string name = func.Name.ToUpperInvariant();

        // 1. Short-circuiting functions
        if (name == "IF")
        {
            if (func.Arguments.Count < 2 || func.Arguments.Count > 3)
                return CellValue.FromError(FormulaError.Value);

            var cond = EvaluateNode(func.Arguments[0], ctx);
            if (cond.IsError) return cond;
            if (!cond.AsBoolean(out bool condBool))
                return CellValue.FromError(FormulaError.Value);

            if (condBool)
                return EvaluateNode(func.Arguments[1], ctx);
            if (func.Arguments.Count > 2)
                return EvaluateNode(func.Arguments[2], ctx);
            return CellValue.False;
        }

        if (name == "IFERROR")
        {
            if (func.Arguments.Count != 2)
                return CellValue.FromError(FormulaError.Value);

            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError)
                return EvaluateNode(func.Arguments[1], ctx);
            return val;
        }

        // 2. Statistical & Aggregates
        if (name is "SUM" or "AVERAGE" or "AVG" or "COUNT" or "COUNTA" or "MIN" or "MAX" or "PRODUCT" or "MEDIAN")
        {
            var items = FlattenArguments(func.Arguments, ctx, out FormulaError rangeError);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);
            switch (name)
            {
                case "SUM":
                {
                    double sum = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) sum += val.Number;
                        else if (!fromCell && val.AsDouble(out double d)) sum += d;
                    }
                    return CellValue.FromNumber(sum);
                }
                case "AVERAGE" or "AVG":
                {
                    double sum = 0;
                    int count = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) { sum += val.Number; count++; }
                        else if (!fromCell && val.AsDouble(out double d)) { sum += d; count++; }
                    }
                    if (count == 0) return CellValue.FromError(FormulaError.Div0);
                    return CellValue.FromNumber(sum / count);
                }
                case "COUNT":
                {
                    int count = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsNumber) count++;
                        else if (!fromCell && val.AsDouble(out _)) count++;
                    }
                    return CellValue.FromNumber(count);
                }
                case "COUNTA":
                {
                    int count = 0;
                    foreach (var (val, _) in items)
                    {
                        if (!val.IsEmpty) count++;
                    }
                    return CellValue.FromNumber(count);
                }
                case "MIN":
                {
                    double min = double.PositiveInfinity;
                    int count = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) { if (val.Number < min) min = val.Number; count++; }
                        else if (!fromCell && val.AsDouble(out double d)) { if (d < min) min = d; count++; }
                    }
                    return CellValue.FromNumber(count > 0 ? min : 0);
                }
                case "MAX":
                {
                    double max = double.NegativeInfinity;
                    int count = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) { if (val.Number > max) max = val.Number; count++; }
                        else if (!fromCell && val.AsDouble(out double d)) { if (d > max) max = d; count++; }
                    }
                    return CellValue.FromNumber(count > 0 ? max : 0);
                }
                case "PRODUCT":
                {
                    double prod = 1;
                    int count = 0;
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) { prod *= val.Number; count++; }
                        else if (!fromCell && val.AsDouble(out double d)) { prod *= d; count++; }
                    }
                    return CellValue.FromNumber(count > 0 ? prod : 0);
                }
                case "MEDIAN":
                {
                    var nums = new List<double>();
                    foreach (var (val, fromCell) in items)
                    {
                        if (val.IsError) return val;
                        if (val.IsNumber) nums.Add(val.Number);
                        else if (!fromCell && val.AsDouble(out double d)) nums.Add(d);
                    }
                    if (nums.Count == 0) return CellValue.FromError(FormulaError.Num);
                    nums.Sort();
                    int count = nums.Count;
                    double med = (count % 2 == 1)
                        ? nums[count / 2]
                        : (nums[count / 2 - 1] + nums[count / 2]) / 2.0;
                    return CellValue.FromNumber(med);
                }
            }
        }

        // 3. Math Functions
        if (name == "ABS")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double d)) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromNumber(Math.Abs(d));
        }

        if (name == "ROUND")
        {
            if (func.Arguments.Count < 1 || func.Arguments.Count > 2) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double d)) return CellValue.FromError(FormulaError.Value);
            int digits = 0;
            if (func.Arguments.Count > 1)
            {
                var dVal = EvaluateNode(func.Arguments[1], ctx);
                if (dVal.IsError) return dVal;
                if (!dVal.AsDouble(out double dDigits)) return CellValue.FromError(FormulaError.Value);
                digits = Math.Clamp((int)dDigits, -15, 15);
            }
            if (digits >= 0)
                return CellValue.FromNumber(Math.Round(d, digits, MidpointRounding.AwayFromZero));
            double factor = Math.Pow(10, -digits);
            return CellValue.FromNumber(Math.Round(d / factor, 0, MidpointRounding.AwayFromZero) * factor);
        }

        if (name is "INT" or "TRUNC")
        {
            if (func.Arguments.Count < 1 || func.Arguments.Count > 2) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double d)) return CellValue.FromError(FormulaError.Value);

            if (name == "INT")
                return CellValue.FromNumber(Math.Floor(d));

            int digits = 0;
            if (func.Arguments.Count > 1)
            {
                var dVal = EvaluateNode(func.Arguments[1], ctx);
                if (dVal.IsError) return dVal;
                if (!dVal.AsDouble(out double dDigits)) return CellValue.FromError(FormulaError.Value);
                digits = (int)dDigits;
            }
            double factor = Math.Pow(10, digits);
            return CellValue.FromNumber(Math.Truncate(d * factor) / factor);
        }

        if (name == "MOD")
        {
            if (func.Arguments.Count != 2) return CellValue.FromError(FormulaError.Value);
            var nVal = EvaluateNode(func.Arguments[0], ctx);
            if (nVal.IsError) return nVal;
            var dVal = EvaluateNode(func.Arguments[1], ctx);
            if (dVal.IsError) return dVal;
            if (!nVal.AsDouble(out double n) || !dVal.AsDouble(out double d))
                return CellValue.FromError(FormulaError.Value);
            if (d == 0) return CellValue.FromError(FormulaError.Div0);
            return CellValue.FromNumber(n - d * Math.Floor(n / d));
        }

        if (name == "SQRT")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double d)) return CellValue.FromError(FormulaError.Value);
            if (d < 0) return CellValue.FromError(FormulaError.Num);
            return CellValue.FromNumber(Math.Sqrt(d));
        }

        if (name == "POWER")
        {
            if (func.Arguments.Count != 2) return CellValue.FromError(FormulaError.Value);
            var bVal = EvaluateNode(func.Arguments[0], ctx);
            if (bVal.IsError) return bVal;
            var eVal = EvaluateNode(func.Arguments[1], ctx);
            if (eVal.IsError) return eVal;
            if (!bVal.AsDouble(out double b) || !eVal.AsDouble(out double e))
                return CellValue.FromError(FormulaError.Value);
            double pow = Math.Pow(b, e);
            if (double.IsNaN(pow) || double.IsInfinity(pow)) return CellValue.FromError(FormulaError.Num);
            return CellValue.FromNumber(pow);
        }

        if (name == "SIGN")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double d)) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromNumber(Math.Sign(d));
        }

        // 4. Logical Functions
        if (name == "AND")
        {
            var items = FlattenArguments(func.Arguments, ctx, out FormulaError rangeError);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);
            bool hasItem = false;
            foreach (var (val, _) in items)
            {
                if (val.IsError) return val;
                if (!val.AsBoolean(out bool b)) return CellValue.FromError(FormulaError.Value);
                if (!b) return CellValue.False;
                hasItem = true;
            }
            return CellValue.FromBoolean(hasItem);
        }

        if (name == "OR")
        {
            var items = FlattenArguments(func.Arguments, ctx, out FormulaError rangeError);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);
            foreach (var (val, _) in items)
            {
                if (val.IsError) return val;
                if (!val.AsBoolean(out bool b)) return CellValue.FromError(FormulaError.Value);
                if (b) return CellValue.True;
            }
            return CellValue.False;
        }

        if (name == "NOT")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsBoolean(out bool b)) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromBoolean(!b);
        }

        if (name == "ISNUMBER")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            return CellValue.FromBoolean(val.IsNumber);
        }

        if (name == "ISTEXT")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            return CellValue.FromBoolean(val.IsText);
        }

        if (name == "ISBLANK")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            return CellValue.FromBoolean(val.IsEmpty);
        }

        if (name == "ISERROR")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            return CellValue.FromBoolean(val.IsError);
        }

        // 5. Text Functions
        if (name is "CONCAT" or "CONCATENATE")
        {
            var items = FlattenArguments(func.Arguments, ctx, out FormulaError rangeError);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);
            var sb = new StringBuilder();
            foreach (var (val, _) in items)
            {
                if (val.IsError) return val;
                sb.Append(val.Format());
            }
            return CellValue.FromText(sb.ToString());
        }

        if (name == "LEN")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            return CellValue.FromNumber(val.Format().Length);
        }

        if (name == "UPPER")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            return CellValue.FromText(val.Format().ToUpperInvariant());
        }

        if (name == "LOWER")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            return CellValue.FromText(val.Format().ToLowerInvariant());
        }

        if (name == "TRIM")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            return CellValue.FromText(val.Format().Trim());
        }

        if (name == "LEFT")
        {
            if (func.Arguments.Count < 1 || func.Arguments.Count > 2) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            string text = val.Format();
            int numChars = 1;
            if (func.Arguments.Count > 1)
            {
                var nVal = EvaluateNode(func.Arguments[1], ctx);
                if (nVal.IsError) return nVal;
                if (!nVal.AsDouble(out double dChars)) return CellValue.FromError(FormulaError.Value);
                numChars = (int)dChars;
            }
            if (numChars < 0) return CellValue.FromError(FormulaError.Value);
            if (numChars >= text.Length) return CellValue.FromText(text);
            return CellValue.FromText(text[..numChars]);
        }

        if (name == "RIGHT")
        {
            if (func.Arguments.Count < 1 || func.Arguments.Count > 2) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            string text = val.Format();
            int numChars = 1;
            if (func.Arguments.Count > 1)
            {
                var nVal = EvaluateNode(func.Arguments[1], ctx);
                if (nVal.IsError) return nVal;
                if (!nVal.AsDouble(out double dChars)) return CellValue.FromError(FormulaError.Value);
                numChars = (int)dChars;
            }
            if (numChars < 0) return CellValue.FromError(FormulaError.Value);
            if (numChars >= text.Length) return CellValue.FromText(text);
            return CellValue.FromText(text[^numChars..]);
        }

        if (name == "MID")
        {
            if (func.Arguments.Count != 3) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            var sVal = EvaluateNode(func.Arguments[1], ctx);
            if (sVal.IsError) return sVal;
            var nVal = EvaluateNode(func.Arguments[2], ctx);
            if (nVal.IsError) return nVal;

            if (!sVal.AsDouble(out double dStart) || !nVal.AsDouble(out double dChars))
                return CellValue.FromError(FormulaError.Value);

            int start = (int)dStart;
            int numChars = (int)dChars;
            if (start < 1 || numChars < 0) return CellValue.FromError(FormulaError.Value);

            string text = val.Format();
            if (start > text.Length) return CellValue.FromText(string.Empty);
            int idx = start - 1;
            int len = Math.Min(numChars, text.Length - idx);
            return CellValue.FromText(text.Substring(idx, len));
        }

        if (name is "FIND" or "SEARCH")
        {
            if (func.Arguments.Count < 2 || func.Arguments.Count > 3) return CellValue.FromError(FormulaError.Value);
            var findVal = EvaluateNode(func.Arguments[0], ctx);
            if (findVal.IsError) return findVal;
            var withinVal = EvaluateNode(func.Arguments[1], ctx);
            if (withinVal.IsError) return withinVal;

            string findText = findVal.Format();
            string withinText = withinVal.Format();
            int start = 1;
            if (func.Arguments.Count > 2)
            {
                var sVal = EvaluateNode(func.Arguments[2], ctx);
                if (sVal.IsError) return sVal;
                if (!sVal.AsDouble(out double ds)) return CellValue.FromError(FormulaError.Value);
                start = (int)ds;
            }
            if (start < 1 || start > withinText.Length + 1) return CellValue.FromError(FormulaError.Value);
            if (findText.Length == 0) return CellValue.FromNumber(start);

            var comparison = name == "FIND" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int index = withinText.IndexOf(findText, start - 1, comparison);
            if (index < 0) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromNumber(index + 1);
        }

        if (name == "SUBSTITUTE")
        {
            if (func.Arguments.Count < 3 || func.Arguments.Count > 4) return CellValue.FromError(FormulaError.Value);
            var textVal = EvaluateNode(func.Arguments[0], ctx);
            if (textVal.IsError) return textVal;
            var oldVal = EvaluateNode(func.Arguments[1], ctx);
            if (oldVal.IsError) return oldVal;
            var newVal = EvaluateNode(func.Arguments[2], ctx);
            if (newVal.IsError) return newVal;

            string text = textVal.Format();
            string oldText = oldVal.Format();
            string newText = newVal.Format();
            if (oldText.Length == 0) return CellValue.FromText(text);

            if (func.Arguments.Count > 3)
            {
                var instVal = EvaluateNode(func.Arguments[3], ctx);
                if (instVal.IsError) return instVal;
                if (!instVal.AsDouble(out double dInst)) return CellValue.FromError(FormulaError.Value);
                int instance = (int)dInst;
                if (instance < 1) return CellValue.FromError(FormulaError.Value);

                int count = 0;
                int pos = 0;
                while ((pos = text.IndexOf(oldText, pos, StringComparison.Ordinal)) >= 0)
                {
                    count++;
                    if (count == instance)
                    {
                        text = text.Remove(pos, oldText.Length).Insert(pos, newText);
                        break;
                    }
                    pos += oldText.Length;
                }
                return CellValue.FromText(text);
            }

            return CellValue.FromText(text.Replace(oldText, newText));
        }

        // 6. Date & Time Functions
        if (name == "TODAY")
        {
            if (func.Arguments.Count != 0) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromNumber(CellDateSerial.ToSerial(DateTime.Today));
        }

        if (name == "NOW")
        {
            if (func.Arguments.Count != 0) return CellValue.FromError(FormulaError.Value);
            return CellValue.FromNumber(CellDateSerial.ToSerial(DateTime.Now));
        }

        if (name == "DATE")
        {
            if (func.Arguments.Count != 3) return CellValue.FromError(FormulaError.Value);
            var yVal = EvaluateNode(func.Arguments[0], ctx);
            if (yVal.IsError) return yVal;
            var mVal = EvaluateNode(func.Arguments[1], ctx);
            if (mVal.IsError) return mVal;
            var dVal = EvaluateNode(func.Arguments[2], ctx);
            if (dVal.IsError) return dVal;

            if (!yVal.AsDouble(out double dy) || !mVal.AsDouble(out double dm) || !dVal.AsDouble(out double dd))
                return CellValue.FromError(FormulaError.Value);

            int y = (int)dy;
            int m = (int)dm;
            int d = (int)dd;

            if (y < 0 || y > 9999) return CellValue.FromError(FormulaError.Num);
            if (y < 1900) y += 1900;

            try
            {
                var dt = new DateTime(y, 1, 1).AddMonths(m - 1).AddDays(d - 1);
                return CellValue.FromNumber(CellDateSerial.ToSerial(dt));
            }
            catch
            {
                return CellValue.FromError(FormulaError.Num);
            }
        }

        if (name is "YEAR" or "MONTH" or "DAY")
        {
            if (func.Arguments.Count != 1) return CellValue.FromError(FormulaError.Value);
            var val = EvaluateNode(func.Arguments[0], ctx);
            if (val.IsError) return val;
            if (!val.AsDouble(out double serial))
            {
                if (CellCoercion.TryCoerceToDateTime(val.Format(), out var parsedDt))
                    serial = CellDateSerial.ToSerial(parsedDt);
                else
                    return CellValue.FromError(FormulaError.Value);
            }

            var dt = CellDateSerial.FromSerial(serial);
            return name switch
            {
                "YEAR" => CellValue.FromNumber(dt.Year),
                "MONTH" => CellValue.FromNumber(dt.Month),
                "DAY" => CellValue.FromNumber(dt.Day),
                _ => CellValue.FromError(FormulaError.Name)
            };
        }

        // 7. Lookup & Reference Functions
        if (name == "INDEX")
        {
            if (func.Arguments.Count < 2 || func.Arguments.Count > 3)
                return CellValue.FromError(FormulaError.Value);

            FormulaError rangeError = GetRangeDimensions(func.Arguments[0], ctx, out int rowCount, out int colCount, out var getCell);

            if (rangeError != FormulaError.None)

                return CellValue.FromError(rangeError);

            var rowArg = EvaluateNode(func.Arguments[1], ctx);
            if (rowArg.IsError) return rowArg;
            if (!rowArg.AsDouble(out double dRow)) return CellValue.FromError(FormulaError.Value);
            int rowNum = (int)dRow;

            int colNum = 1;
            if (func.Arguments.Count > 2)
            {
                var colArg = EvaluateNode(func.Arguments[2], ctx);
                if (colArg.IsError) return colArg;
                if (!colArg.AsDouble(out double dCol)) return CellValue.FromError(FormulaError.Value);
                colNum = (int)dCol;
            }
            else if (rowCount == 1)
            {
                colNum = rowNum;
                rowNum = 1;
            }

            if (rowNum < 1 || rowNum > rowCount || colNum < 1 || colNum > colCount)
                return CellValue.FromError(FormulaError.Ref);

            return getCell(rowNum - 1, colNum - 1);
        }

        if (name == "MATCH")
        {
            if (func.Arguments.Count < 2 || func.Arguments.Count > 3)
                return CellValue.FromError(FormulaError.Value);

            var target = EvaluateNode(func.Arguments[0], ctx);
            if (target.IsError) return target;

            FormulaError rangeError = GetRangeDimensions(func.Arguments[1], ctx, out int rowCount, out int colCount, out var getCell);

            if (rangeError != FormulaError.None)

                return CellValue.FromError(rangeError);

            int matchType = 1;
            if (func.Arguments.Count > 2)
            {
                var mArg = EvaluateNode(func.Arguments[2], ctx);
                if (mArg.IsError) return mArg;
                if (!mArg.AsDouble(out double dMatch)) return CellValue.FromError(FormulaError.Value);
                matchType = (int)dMatch;
            }

            bool isRow = rowCount == 1;
            bool isCol = colCount == 1;
            if (!isRow && !isCol)
                return CellValue.FromError(FormulaError.NA);

            int length = isRow ? colCount : rowCount;
            CellValue GetItem(int idx) => isRow ? getCell(0, idx) : getCell(idx, 0);

            if (matchType == 0)
            {
                for (int i = 0; i < length; i++)
                {
                    var item = GetItem(i);
                    if (ValuesEqual(target, item))
                        return CellValue.FromNumber(i + 1);
                }
                return CellValue.FromError(FormulaError.NA);
            }
            else if (matchType > 0)
            {
                int lastMatch = -1;
                for (int i = 0; i < length; i++)
                {
                    var item = GetItem(i);
                    int comp = CompareValues(item, target);
                    if (comp <= 0)
                        lastMatch = i;
                    else if (comp > 0)
                        break;
                }
                if (lastMatch >= 0)
                    return CellValue.FromNumber(lastMatch + 1);
                return CellValue.FromError(FormulaError.NA);
            }
            else
            {
                int lastMatch = -1;
                for (int i = 0; i < length; i++)
                {
                    var item = GetItem(i);
                    int comp = CompareValues(item, target);
                    if (comp >= 0)
                        lastMatch = i;
                    else if (comp < 0)
                        break;
                }
                if (lastMatch >= 0)
                    return CellValue.FromNumber(lastMatch + 1);
                return CellValue.FromError(FormulaError.NA);
            }
        }

        if (name == "VLOOKUP")
        {
            if (func.Arguments.Count < 3 || func.Arguments.Count > 4)
                return CellValue.FromError(FormulaError.Value);

            var target = EvaluateNode(func.Arguments[0], ctx);
            if (target.IsError) return target;

            FormulaError rangeError = GetRangeDimensions(func.Arguments[1], ctx, out int rowCount, out int colCount, out var getCell);

            if (rangeError != FormulaError.None)

                return CellValue.FromError(rangeError);

            var colArg = EvaluateNode(func.Arguments[2], ctx);
            if (colArg.IsError) return colArg;
            if (!colArg.AsDouble(out double dCol)) return CellValue.FromError(FormulaError.Value);
            int colIndex = (int)dCol;

            if (colIndex < 1 || colIndex > colCount)
                return CellValue.FromError(FormulaError.Ref);

            bool rangeLookup = true;
            if (func.Arguments.Count > 3)
            {
                var rArg = EvaluateNode(func.Arguments[3], ctx);
                if (rArg.IsError) return rArg;
                if (!rArg.AsBoolean(out rangeLookup))
                {
                    if (rArg.AsDouble(out double dBool))
                        rangeLookup = dBool != 0;
                    else
                        return CellValue.FromError(FormulaError.Value);
                }
            }

            if (!rangeLookup)
            {
                for (int r = 0; r < rowCount; r++)
                {
                    var key = getCell(r, 0);
                    if (ValuesEqual(target, key))
                        return getCell(r, colIndex - 1);
                }
                return CellValue.FromError(FormulaError.NA);
            }
            else
            {
                int lastRow = -1;
                for (int r = 0; r < rowCount; r++)
                {
                    var key = getCell(r, 0);
                    int comp = CompareValues(key, target);
                    if (comp <= 0)
                        lastRow = r;
                    else if (comp > 0)
                        break;
                }
                if (lastRow >= 0)
                    return getCell(lastRow, colIndex - 1);
                return CellValue.FromError(FormulaError.NA);
            }
        }

        if (name == "HLOOKUP")
        {
            if (func.Arguments.Count < 3 || func.Arguments.Count > 4)
                return CellValue.FromError(FormulaError.Value);

            var target = EvaluateNode(func.Arguments[0], ctx);
            if (target.IsError) return target;

            FormulaError rangeError = GetRangeDimensions(func.Arguments[1], ctx, out int rowCount, out int colCount, out var getCell);

            if (rangeError != FormulaError.None)

                return CellValue.FromError(rangeError);

            var rowArg = EvaluateNode(func.Arguments[2], ctx);
            if (rowArg.IsError) return rowArg;
            if (!rowArg.AsDouble(out double dRow)) return CellValue.FromError(FormulaError.Value);
            int rowIndex = (int)dRow;

            if (rowIndex < 1 || rowIndex > rowCount)
                return CellValue.FromError(FormulaError.Ref);

            bool rangeLookup = true;
            if (func.Arguments.Count > 3)
            {
                var rArg = EvaluateNode(func.Arguments[3], ctx);
                if (rArg.IsError) return rArg;
                if (!rArg.AsBoolean(out rangeLookup))
                {
                    if (rArg.AsDouble(out double dBool))
                        rangeLookup = dBool != 0;
                    else
                        return CellValue.FromError(FormulaError.Value);
                }
            }

            if (!rangeLookup)
            {
                for (int c = 0; c < colCount; c++)
                {
                    var key = getCell(0, c);
                    if (ValuesEqual(target, key))
                        return getCell(rowIndex - 1, c);
                }
                return CellValue.FromError(FormulaError.NA);
            }
            else
            {
                int lastCol = -1;
                for (int c = 0; c < colCount; c++)
                {
                    var key = getCell(0, c);
                    int comp = CompareValues(key, target);
                    if (comp <= 0)
                        lastCol = c;
                    else if (comp > 0)
                        break;
                }
                if (lastCol >= 0)
                    return getCell(rowIndex - 1, lastCol);
                return CellValue.FromError(FormulaError.NA);
            }
        }

        // 8. Conditional Aggregates
        if (name == "COUNTIF")
        {
            if (func.Arguments.Count != 2) return CellValue.FromError(FormulaError.Value);
            FormulaError rangeError = GetRangeDimensions(func.Arguments[0], ctx, out int rowCount, out int colCount, out var getCell);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);

            var critVal = EvaluateNode(func.Arguments[1], ctx);
            if (critVal.IsError) return critVal;

            int count = 0;
            for (int r = 0; r < rowCount; r++)
            {
                for (int c = 0; c < colCount; c++)
                {
                    var cell = getCell(r, c);
                    if (MatchesCriteria(cell, critVal))
                        count++;
                }
            }
            return CellValue.FromNumber(count);
        }

        if (name == "SUMIF")
        {
            if (func.Arguments.Count < 2 || func.Arguments.Count > 3) return CellValue.FromError(FormulaError.Value);
            FormulaError rangeError = GetRangeDimensions(func.Arguments[0], ctx, out int rowCount, out int colCount, out var getCell);
            if (rangeError != FormulaError.None)
                return CellValue.FromError(rangeError);

            var critVal = EvaluateNode(func.Arguments[1], ctx);
            if (critVal.IsError) return critVal;

            Func<int, int, CellValue> getSumCell = getCell;
            if (func.Arguments.Count > 2)
            {
                FormulaError sumRangeError = GetRangeDimensions(func.Arguments[2], ctx, out _, out _, out var sumCellFunc);
                if (sumRangeError != FormulaError.None)
                    return CellValue.FromError(sumRangeError);
                getSumCell = sumCellFunc;
            }

            double sum = 0;
            for (int r = 0; r < rowCount; r++)
            {
                for (int c = 0; c < colCount; c++)
                {
                    var cell = getCell(r, c);
                    if (MatchesCriteria(cell, critVal))
                    {
                        var sumVal = getSumCell(r, c);
                        if (sumVal.IsNumber) sum += sumVal.Number;
                        else if (sumVal.AsDouble(out double d)) sum += d;
                    }
                }
            }
            return CellValue.FromNumber(sum);
        }

        return CellValue.FromError(FormulaError.Name);
    }

    private static FormulaError GetRangeDimensions(
        FormulaNode node,
        FormulaContext ctx,
        out int rowCount,
        out int colCount,
        out Func<int, int, CellValue> getCell)
    {
        if (node is CellRangeNode cr)
        {
            (int r1, int c1, rowCount, colCount) = cr.Range.ClipTo(ctx.TotalRows, ctx.TotalCols);
            getCell = (r, c) => ctx.GetCellValue(new CellAddress(r1 + r, c1 + c));
            return FormulaError.None;
        }
        if (node is SheetRangeNode sr)
        {
            FormulaError error = ctx.GetSheetRangeSize(sr.SheetName, sr.Range, out rowCount, out colCount);
            getCell = (r, c) => ctx.GetSheetCellValue(sr.SheetName, new CellAddress(sr.Range.StartRow + r, sr.Range.StartCol + c));
            return error;
        }
        if (node is CellRefNode cellRef)
        {
            rowCount = 1;
            colCount = 1;
            getCell = (r, c) => r == 0 && c == 0 ? ctx.GetCellValue(cellRef.Address) : CellValue.FromError(FormulaError.Ref);
            return FormulaError.None;
        }
        if (node is SheetRefNode sheetRef)
        {
            rowCount = 1;
            colCount = 1;
            getCell = (r, c) => r == 0 && c == 0 ? ctx.GetSheetCellValue(sheetRef.SheetName, sheetRef.Address) : CellValue.FromError(FormulaError.Ref);
            return FormulaError.None;
        }
        rowCount = 0;
        colCount = 0;
        getCell = null!;
        return FormulaError.Value;
    }

    private static bool ValuesEqual(CellValue a, CellValue b)
    {
        if (a.IsEmpty && b.IsEmpty) return true;
        if (a.IsNumber && b.IsNumber) return Math.Abs(a.Number - b.Number) < 1e-9;
        if (a.IsBoolean && b.IsBoolean) return a.Boolean == b.Boolean;
        if (a.IsNumber && b.AsDouble(out double bn)) return Math.Abs(a.Number - bn) < 1e-9;
        if (b.IsNumber && a.AsDouble(out double an)) return Math.Abs(an - b.Number) < 1e-9;
        return string.Equals(a.Format(), b.Format(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesCriteria(CellValue cellVal, CellValue critVal)
    {
        string crit = critVal.Format().Trim();
        if (crit.StartsWith(">="))
        {
            if (double.TryParse(crit[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                return cellVal.IsNumber && cellVal.Number >= n;
            return false;
        }
        if (crit.StartsWith("<="))
        {
            if (double.TryParse(crit[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                return cellVal.IsNumber && cellVal.Number <= n;
            return false;
        }
        if (crit.StartsWith("<>"))
        {
            string expected = crit[2..];
            if (double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                return !cellVal.IsNumber || cellVal.Number != n;
            return !string.Equals(cellVal.Format(), expected, StringComparison.OrdinalIgnoreCase);
        }
        if (crit.StartsWith('>'))
        {
            if (double.TryParse(crit[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                return cellVal.IsNumber && cellVal.Number > n;
            return false;
        }
        if (crit.StartsWith('<'))
        {
            if (double.TryParse(crit[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                return cellVal.IsNumber && cellVal.Number < n;
            return false;
        }
        if (crit.StartsWith('='))
        {
            crit = crit[1..];
        }

        if (critVal.IsNumber && cellVal.IsNumber)
            return Math.Abs(cellVal.Number - critVal.Number) < 1e-9;

        if (double.TryParse(crit, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedN))
            return cellVal.IsNumber && Math.Abs(cellVal.Number - parsedN) < 1e-9;

        return string.Equals(cellVal.Format(), crit, StringComparison.OrdinalIgnoreCase);
    }

    private static List<(CellValue Value, bool FromCell)> FlattenArguments(
        IReadOnlyList<FormulaNode> args,
        FormulaContext ctx,
        out FormulaError rangeError)
    {
        rangeError = FormulaError.None;
        var list = new List<(CellValue Value, bool FromCell)>();

        foreach (var arg in args)
        {
            if (arg is CellRangeNode rangeNode)
            {
                foreach (var addr in rangeNode.Range.EnumerateCells(ctx.TotalRows, ctx.TotalCols))
                    list.Add((ctx.GetCellValue(addr), true));
            }
            else if (arg is SheetRangeNode sheetRange)
            {
                rangeError = ctx.GetSheetRangeSize(sheetRange.SheetName, sheetRange.Range, out int rows, out int columns);
                if (rangeError != FormulaError.None)
                    return list;
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < columns; c++)
                    {
                        var address = new CellAddress(sheetRange.Range.StartRow + r, sheetRange.Range.StartCol + c);
                        list.Add((ctx.GetSheetCellValue(sheetRange.SheetName, address), true));
                    }
                }
            }
            else if (arg is SheetRefNode sheetRef)
            {
                list.Add((ctx.GetSheetCellValue(sheetRef.SheetName, sheetRef.Address), true));
            }
            else if (arg is DirectionalRangeNode dirNode)
            {
                foreach (var addr in EnumerateDirectionalCells(dirNode.Kind, ctx.CurrentCell, ctx.TotalRows, ctx.TotalCols))
                    list.Add((ctx.GetCellValue(addr), true));
            }
            else if (arg is CellRefNode cellRef)
            {
                list.Add((ctx.GetCellValue(cellRef.Address), true));
            }
            else
            {
                list.Add((EvaluateNode(arg, ctx), false));
            }
        }

        return list;
    }
}
