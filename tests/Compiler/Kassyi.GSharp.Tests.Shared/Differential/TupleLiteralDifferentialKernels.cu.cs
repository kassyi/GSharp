#nullable enable
using Kassyi.GSharp.Core;

using IntPair = (int A, int B);

namespace Kassyi.GSharp.Tests.Shared.Differential;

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

        int o = tid * 10;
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
    }
}
