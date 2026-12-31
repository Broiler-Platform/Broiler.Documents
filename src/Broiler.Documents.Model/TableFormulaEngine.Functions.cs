using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Broiler.Documents.Model;

// The functions a formula can call, and what they share.
public static partial class TableFormulaEngine
{
    private delegate CellValue FormulaFunction(FunctionCallNode func, FormulaContext ctx);

    /// <summary>
    /// The functions by name, in any case. Each is handed its arguments unevaluated,
    /// so one that chooses between them evaluates only what it needs.
    /// </summary>
    private static readonly Dictionary<string, FormulaFunction> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Short-circuiting functions
        ["IF"] = If,
        ["IFERROR"] = IfError,

        // Statistical & Aggregates
        ["SUM"] = static (func, ctx) => Aggregate("SUM", func, ctx),
        ["AVERAGE"] = static (func, ctx) => Aggregate("AVERAGE", func, ctx),
        ["AVG"] = static (func, ctx) => Aggregate("AVG", func, ctx),
        ["COUNT"] = static (func, ctx) => Aggregate("COUNT", func, ctx),
        ["COUNTA"] = static (func, ctx) => Aggregate("COUNTA", func, ctx),
        ["MIN"] = static (func, ctx) => Aggregate("MIN", func, ctx),
        ["MAX"] = static (func, ctx) => Aggregate("MAX", func, ctx),
        ["PRODUCT"] = static (func, ctx) => Aggregate("PRODUCT", func, ctx),
        ["MEDIAN"] = Median,

        // Math Functions
        ["ABS"] = OfNumber(static number => CellValue.FromNumber(Math.Abs(number))),
        ["ROUND"] = Round,
        ["INT"] = static (func, ctx) => Truncate("INT", func, ctx),
        ["TRUNC"] = static (func, ctx) => Truncate("TRUNC", func, ctx),
        ["MOD"] = Modulo,
        ["SQRT"] = OfNumber(static number => number < 0 ? CellValue.FromError(FormulaError.Num) : CellValue.FromNumber(Math.Sqrt(number))),
        ["POWER"] = Power,
        ["SIGN"] = OfNumber(static number => CellValue.FromNumber(Math.Sign(number))),

        // Logical Functions
        ["AND"] = And,
        ["OR"] = Or,
        ["NOT"] = OfValue(static value => value.AsBoolean(out bool given) ? CellValue.FromBoolean(!given) : CellValue.FromError(FormulaError.Value)),
        ["ISNUMBER"] = OfAnything(static value => CellValue.FromBoolean(value.IsNumber)),
        ["ISTEXT"] = OfAnything(static value => CellValue.FromBoolean(value.IsText)),
        ["ISBLANK"] = OfAnything(static value => CellValue.FromBoolean(value.IsEmpty)),
        ["ISERROR"] = OfAnything(static value => CellValue.FromBoolean(value.IsError)),

        // Text Functions
        ["CONCAT"] = Concatenate,
        ["CONCATENATE"] = Concatenate,
        ["LEN"] = OfValue(static value => CellValue.FromNumber(value.Format().Length)),
        ["UPPER"] = OfValue(static value => CellValue.FromText(value.Format().ToUpperInvariant())),
        ["LOWER"] = OfValue(static value => CellValue.FromText(value.Format().ToLowerInvariant())),
        ["TRIM"] = OfValue(static value => CellValue.FromText(value.Format().Trim())),
        ["LEFT"] = static (func, ctx) => End(func, ctx, static (text, length) => text[..length]),
        ["RIGHT"] = static (func, ctx) => End(func, ctx, static (text, length) => text[^length..]),
        ["MID"] = Middle,
        ["FIND"] = static (func, ctx) => Find("FIND", func, ctx),
        ["SEARCH"] = static (func, ctx) => Find("SEARCH", func, ctx),
        ["SUBSTITUTE"] = Substitute,

        // Date & Time Functions
        ["TODAY"] = Today,
        ["NOW"] = Now,
        ["DATE"] = Date,
        ["YEAR"] = OfDate(static date => date.Year),
        ["MONTH"] = OfDate(static date => date.Month),
        ["DAY"] = OfDate(static date => date.Day),

        // Lookup & Reference Functions
        ["INDEX"] = Index,
        ["MATCH"] = Match,
        ["VLOOKUP"] = static (func, ctx) => Lookup(func, ctx, down: true),
        ["HLOOKUP"] = static (func, ctx) => Lookup(func, ctx, down: false),

        // Conditional Aggregates
        ["COUNTIF"] = CountIf,
        ["SUMIF"] = SumIf,
    };

    private static CellValue EvaluateFunction(FunctionCallNode func, FormulaContext ctx) =>
        Functions.TryGetValue(func.Name, out FormulaFunction? function)
            ? function(func, ctx)
            : CellValue.FromError(FormulaError.Name);

    // Functions of one value

    /// <summary>A function of one value, whatever it is.</summary>
    private static FormulaFunction OfAnything(Func<CellValue, CellValue> function) => (func, ctx) =>
        func.Arguments.Count == 1 ? function(EvaluateNode(func.Arguments[0], ctx)) : CellValue.FromError(FormulaError.Value);

    /// <summary>A function of one value, which gives an error it is handed back.</summary>
    private static FormulaFunction OfValue(Func<CellValue, CellValue> function) =>
        OfAnything(value => value.IsError ? value : function(value));

    private static FormulaFunction OfNumber(Func<double, CellValue> function) =>
        OfValue(value => value.AsDouble(out double number) ? function(number) : CellValue.FromError(FormulaError.Value));

    /// <summary>A part of a date, given as a serial number or as text that reads as one.</summary>
    private static FormulaFunction OfDate(Func<DateTime, int> part) => OfValue(value =>
    {
        if (!value.AsDouble(out double serial))
        {
            if (!CellCoercion.TryCoerceToDateTime(value.Format(), out DateTime date))
                return CellValue.FromError(FormulaError.Value);
            serial = CellDateSerial.ToSerial(date);
        }

        return CellValue.FromNumber(part(CellDateSerial.FromSerial(serial)));
    });

    // Short-circuiting functions

    private static CellValue If(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue IfError(FunctionCallNode func, FormulaContext ctx)
    {
        if (func.Arguments.Count != 2)
            return CellValue.FromError(FormulaError.Value);

        var val = EvaluateNode(func.Arguments[0], ctx);
        if (val.IsError)
            return EvaluateNode(func.Arguments[1], ctx);
        return val;
    }

    // Statistical & Aggregates

    private static CellValue Aggregate(string name, FunctionCallNode func, FormulaContext ctx)
    {
        RangeAggregate total = AggregateArguments(func.Arguments, ctx, out FormulaError rangeError);
        if (rangeError != FormulaError.None)
            return CellValue.FromError(rangeError);
        if (name == "COUNT")
            return CellValue.FromNumber(total.Numbers);
        if (name == "COUNTA")
            return CellValue.FromNumber(total.NonEmpty);
        if (total.Error is CellValue error)
            return error;
        if (total.Numbers == 0)
            return name is "AVERAGE" or "AVG" ? CellValue.FromError(FormulaError.Div0) : CellValue.FromNumber(0);
        return CellValue.FromNumber(name switch
        {
            "SUM" => total.Sum,
            "MIN" => total.Min,
            "MAX" => total.Max,
            "PRODUCT" => total.Product,
            _ => total.Sum / total.Numbers,
        });
    }

    private static CellValue Median(FunctionCallNode func, FormulaContext ctx)
    {
        var items = FlattenArguments(func.Arguments, ctx, out FormulaError rangeError);
        if (rangeError != FormulaError.None)
            return CellValue.FromError(rangeError);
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

    // Math Functions

    private static CellValue Round(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Truncate(string name, FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Modulo(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Power(FunctionCallNode func, FormulaContext ctx)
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

    // Logical Functions

    private static CellValue And(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Or(FunctionCallNode func, FormulaContext ctx)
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

    // Text Functions

    private static CellValue Concatenate(FunctionCallNode func, FormulaContext ctx)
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

    /// <summary>As many characters of a text's start or end as are asked for: one, where nothing is said.</summary>
    private static CellValue End(FunctionCallNode func, FormulaContext ctx, Func<string, int, string> cut)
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
        return numChars < 0
            ? CellValue.FromError(FormulaError.Value)
            : CellValue.FromText(numChars >= text.Length ? text : cut(text, numChars));
    }

    private static CellValue Middle(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Find(string name, FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Substitute(FunctionCallNode func, FormulaContext ctx)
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

    // Date & Time Functions

    private static CellValue Today(FunctionCallNode func, FormulaContext ctx)
    {
        if (func.Arguments.Count != 0) return CellValue.FromError(FormulaError.Value);
        return CellValue.FromNumber(CellDateSerial.ToSerial(DateTime.Today));
    }

    private static CellValue Now(FunctionCallNode func, FormulaContext ctx)
    {
        if (func.Arguments.Count != 0) return CellValue.FromError(FormulaError.Value);
        return CellValue.FromNumber(CellDateSerial.ToSerial(DateTime.Now));
    }

    private static CellValue Date(FunctionCallNode func, FormulaContext ctx)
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

    // Lookup & Reference Functions

    private static CellValue Index(FunctionCallNode func, FormulaContext ctx)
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

    private static CellValue Match(FunctionCallNode func, FormulaContext ctx)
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

        int found = FindAmong(target, isRow ? colCount : rowCount, i => isRow ? getCell(0, i) : getCell(i, 0), Math.Sign(matchType));
        return found < 0 ? CellValue.FromError(FormulaError.NA) : CellValue.FromNumber(found + 1);
    }

    /// <summary>
    /// Where a value is among <paramref name="count"/> others: with no
    /// <paramref name="order"/>, the first that equals it, and otherwise the last
    /// before they pass it, ascending (1) or descending (-1). Negative for nowhere.
    /// </summary>
    private static int FindAmong(CellValue target, int count, Func<int, CellValue> valueAt, int order)
    {
        int last = -1;
        for (int i = 0; i < count; i++)
        {
            CellValue value = valueAt(i);
            if (order == 0)
            {
                if (ValuesEqual(target, value))
                    return i;
                continue;
            }

            if (Math.Sign(CompareValues(value, target)) == order)
                break;
            last = i;
        }

        return last;
    }

    /// <summary>
    /// VLOOKUP, which looks <paramref name="down"/> the first column of a range and
    /// gives a cell of the row it finds, and HLOOKUP, which looks along the first
    /// row and gives one of the column.
    /// </summary>
    private static CellValue Lookup(FunctionCallNode func, FormulaContext ctx, bool down)
    {
        if (func.Arguments.Count < 3 || func.Arguments.Count > 4)
            return CellValue.FromError(FormulaError.Value);

        var target = EvaluateNode(func.Arguments[0], ctx);
        if (target.IsError) return target;

        FormulaError rangeError = GetRangeDimensions(func.Arguments[1], ctx, out int rowCount, out int colCount, out var getCell);
        if (rangeError != FormulaError.None)
            return CellValue.FromError(rangeError);

        var indexArg = EvaluateNode(func.Arguments[2], ctx);
        if (indexArg.IsError) return indexArg;
        if (!indexArg.AsDouble(out double dIndex)) return CellValue.FromError(FormulaError.Value);
        int index = (int)dIndex;

        if (index < 1 || index > (down ? colCount : rowCount))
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

        int found = FindAmong(target, down ? rowCount : colCount, i => down ? getCell(i, 0) : getCell(0, i), rangeLookup ? 1 : 0);
        return found < 0 ? CellValue.FromError(FormulaError.NA)
            : down ? getCell(found, index - 1) : getCell(index - 1, found);
    }

    // Conditional Aggregates

    private static CellValue CountIf(FunctionCallNode func, FormulaContext ctx)
    {
        if (func.Arguments.Count != 2) return CellValue.FromError(FormulaError.Value);
        FormulaError rangeError = GetRangeDimensions(func.Arguments[0], ctx, out int rowCount, out int colCount, out var getCell);
        if (rangeError != FormulaError.None)
            return CellValue.FromError(rangeError);

        var critVal = EvaluateNode(func.Arguments[1], ctx);
        if (critVal.IsError) return critVal;

        Func<CellValue, bool> matches = Criterion(critVal);
        int count = 0;
        for (int r = 0; r < rowCount; r++)
        {
            for (int c = 0; c < colCount; c++)
            {
                if (matches(getCell(r, c)))
                    count++;
            }
        }
        return CellValue.FromNumber(count);
    }

    private static CellValue SumIf(FunctionCallNode func, FormulaContext ctx)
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

        Func<CellValue, bool> matches = Criterion(critVal);
        double sum = 0;
        for (int r = 0; r < rowCount; r++)
        {
            for (int c = 0; c < colCount; c++)
            {
                if (matches(getCell(r, c)))
                {
                    var sumVal = getSumCell(r, c);
                    if (sumVal.IsNumber) sum += sumVal.Number;
                    else if (sumVal.AsDouble(out double d)) sum += d;
                }
            }
        }
        return CellValue.FromNumber(sum);
    }

    // Shared by the functions above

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

    /// <summary>
    /// What COUNTIF and SUMIF ask of a cell, "&gt;=5" or "apple", read once for all
    /// the cells it is asked of.
    /// </summary>
    private static Func<CellValue, bool> Criterion(CellValue criterion)
    {
        string text = criterion.Format().Trim();
        string comparison = text switch
        {
            ['>' or '<', '=', ..] or ['<', '>', ..] => text[..2],
            ['>' or '<' or '=', ..] => text[..1],
            _ => string.Empty,
        };
        string operand = text[comparison.Length..];
        double? number = double.TryParse(operand, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : null;
        switch (comparison)
        {
            case ">=":
                return cell => cell.IsNumber && cell.Number >= number;
            case "<=":
                return cell => cell.IsNumber && cell.Number <= number;
            case ">":
                return cell => cell.IsNumber && cell.Number > number;
            case "<":
                return cell => cell.IsNumber && cell.Number < number;
            case "<>":
                return number is null
                    ? cell => !string.Equals(cell.Format(), operand, StringComparison.OrdinalIgnoreCase)
                    : cell => !cell.IsNumber || cell.Number != number;
        }

        if (number is null)
            return cell => string.Equals(cell.Format(), operand, StringComparison.OrdinalIgnoreCase);

        // A number is taken as it is, not as it is written, which rounds it.
        double equal = criterion.IsNumber ? criterion.Number : number.Value;
        return cell => cell.IsNumber && Math.Abs(cell.Number - equal) < 1e-9;
    }

    /// <summary>The aggregate of every value the arguments name, each range taken from what is already known of it.</summary>
    private static RangeAggregate AggregateArguments(
        IReadOnlyList<FormulaNode> args,
        FormulaContext ctx,
        out FormulaError rangeError)
    {
        rangeError = FormulaError.None;
        var total = new RangeAggregate();
        foreach (FormulaNode arg in args)
        {
            switch (arg)
            {
                case CellRangeNode or DirectionalRangeNode:
                    total.Add(ctx.Aggregate(null, ctx.BlockOf(arg)));
                    break;
                case SheetRangeNode sheetRange:
                    rangeError = ctx.GetSheetRangeSize(sheetRange.SheetName, sheetRange.Range, out int rows, out int columns);
                    if (rangeError != FormulaError.None)
                        return total;
                    total.Add(ctx.Aggregate(sheetRange.SheetName,
                        new CellBlock(sheetRange.Range.StartRow, sheetRange.Range.StartCol, rows, columns)));
                    break;
                default:
                    total.Add(EvaluateNode(arg, ctx), fromCell: arg is CellRefNode or SheetRefNode);
                    break;
            }
        }

        return total;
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
                foreach (var addr in ctx.BlockOf(dirNode).Cells())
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
