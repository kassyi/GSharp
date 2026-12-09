#nullable enable
using Kassyi.GSharp.Core;

using IntPair = (int A, int B);

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct with an implicit conversion to <c>long</c>, which a deconstruction applies to the element.</summary>
public struct TupleWrapped
{
    public int Value;

    public static implicit operator long(TupleWrapped wrapped) => wrapped.Value * 10L;
}

/// <summary>
/// Tuple literals with <c>Nullable</c> elements, a deconstruction of a tuple value, and the comparison of tuples:
/// <c>==</c> and <c>!=</c> evaluate every element of both sides, left to right, and compare the elements pairwise after
/// converting each pair to its common type.
/// </summary>
public static partial class TupleLiteralDifferentialKernels
{
    public static readonly string[] ComparisonColumns =
    [
        "equal_swapped",
        "not_equal_same_key",
        "mixed_sign_equal",
        "evaluation_order",
        "value_equal",
        "nested_equal",
        "literal_nullable_has",
        "literal_nullable_value",
        "function_result_sum",
        "tuple_alias_sum",
        "null_literal_equal",
        "null_literal_not_equal",
        "variable_mixed_sign_equal",
    ];

    [GpuDeviceFunction]
    public static int Tick(ref int trace, int digit)
    {
        trace = trace * 10 + digit;
        return digit;
    }

    [GpuDeviceFunction]
    public static (int, int) Pair(int x) => (x + 1, x * 2);

    [GpuKernel]
    public static void TupleComparison(NullablePairOperands operands, int[] results)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= operands.FirstPresence.Length)
        {
            return;
        }

        int? a = default;
        if (operands.FirstPresence[tid] != 0)
        {
            a = operands.FirstValues[tid];
        }

        int? b = default;
        if (operands.SecondPresence[tid] != 0)
        {
            b = operands.SecondValues[tid];
        }

        int x = operands.FirstValues[tid];
        int y = operands.SecondValues[tid];

        // Lifted element comparison: two nulls are equal, a null and a value are not
        bool equalSwapped = (a, b) == (b, a);
        bool notEqualSameKey = (a, 1) != (b, 1);

        // int and uint elements are compared as long, so that -1 and 4294967295 differ
        bool mixedSignEqual = (x, -1) == ((uint)y, -1L);

        // The same pair held in variables is not converted by Roslyn: the emitter promotes int and uint itself
        var intPair = (x, 1);
        var uintPair = ((uint)y, 1);
        bool variableMixedSignEqual = intPair == uintPair;

        // A null element of a literal has no type of its own: it takes the type of the element on the other side
        bool nullLiteralEqual = (a, 1) == (null, 1);
        bool nullLiteralNotEqual = (null, 1) != (a, 1);

        // Every element is evaluated even when the first pair already differs
        int trace = 0;
        bool order = (Tick(ref trace, 1), Tick(ref trace, 2)) == (Tick(ref trace, 3), Tick(ref trace, 4));

        // A value of a tuple type is evaluated once
        var left = (a, x);
        var right = (b, x);
        bool valueEqual = left == right;
        bool nestedEqual = ((a, 1), y) == ((a, 1), y);

        // A tuple literal keeps a Nullable element as it is
        var literal = (a, y);
        var (first, second) = literal;

        // A deconstruction takes the elements of a tuple that a device function returns, and of an alias of a tuple type
        var (pairFirst, pairSecond) = Pair(x);
        IntPair aliased = (a ?? 3, y);

        int o = tid * 13;
        results[o + 0] = equalSwapped ? 1 : 0;
        results[o + 1] = notEqualSameKey ? 1 : 0;
        results[o + 2] = mixedSignEqual ? 1 : 0;
        results[o + 3] = order ? 100000 + trace : trace;
        results[o + 4] = valueEqual ? 1 : 0;
        results[o + 5] = nestedEqual ? 1 : 0;
        results[o + 6] = first.HasValue ? 1 : 0;
        results[o + 7] = (first ?? -7) + second;
        results[o + 8] = pairFirst + pairSecond;
        results[o + 9] = aliased.A + aliased.B;
        results[o + 10] = nullLiteralEqual ? 1 : 0;
        results[o + 11] = nullLiteralNotEqual ? 1 : 0;
        results[o + 12] = variableMixedSignEqual ? 1 : 0;
    }

    [GpuDeviceFunction]
    public static (TupleWrapped, int) MakeWrappedPair(int x)
    {
        TupleWrapped wrapped = default;
        wrapped.Value = x;
        return (wrapped, x + 1);
    }

    // Each element of a deconstruction is converted to its variable as C# converts it: through the user-defined operator,
    // numerically, and by the explicit conversion of a tuple cast
    [GpuKernel]
    public static void ElementConversions(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        long wide;
        int count;
        (wide, count) = MakeWrappedPair(x);
        (long typedWide, int typedCount) = MakeWrappedPair(x + 1);

        var pair = (x, 2);
        var (castFirst, castSecond) = ((long, long))pair;
        long assignedFirst;
        long assignedSecond;
        (assignedFirst, assignedSecond) = ((long, long))pair;
        var (narrowFirst, narrowSecond) = ((byte, byte))pair;

        long widened;
        int kept;
        (widened, kept) = pair;

        int col = t * 12;
        dst[col + 0] = (int)wide;
        dst[col + 1] = (int)(wide >> 32);
        dst[col + 2] = count;
        dst[col + 3] = (int)typedWide;
        dst[col + 4] = typedCount;
        dst[col + 5] = (int)castFirst;
        dst[col + 6] = (int)castSecond;
        dst[col + 7] = (int)assignedFirst;
        dst[col + 8] = narrowFirst * 1000 + narrowSecond;
        dst[col + 9] = (int)widened;
        dst[col + 10] = kept;
        dst[col + 11] = (int)(castFirst >> 31);
    }
}
