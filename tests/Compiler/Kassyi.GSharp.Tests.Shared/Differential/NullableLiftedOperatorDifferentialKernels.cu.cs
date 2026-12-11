#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for the lifted operators of <c>Nullable&lt;T&gt;</c>: each operand is null on some rows of
/// the input, so one launch covers a value and a null on either side.
/// </summary>
public static partial class NullableLiftedOperatorDifferentialKernels
{
    // A null is -2147483648 in the output: the same on every path, so a wrong null shows as a different column
    [GpuDeviceFunction]
    public static int Code(int? value) => value.HasValue ? value.Value : int.MinValue;

    [GpuDeviceFunction]
    public static int BoolCode(bool? value) => value.HasValue ? (value.Value ? 1 : 0) : 2;

    // The first operand is null on the rows whose bit 0 is clear, the second on those whose bit 1 is clear
    [GpuKernel]
    public static void LiftedArithmeticKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int? p = (x & 1) == 0 ? null : x;
        int? q = (x & 2) == 0 ? null : (x & 62) + 1;
        short? sp = (x & 4) == 0 ? null : (short)x;
        short? sq = (x & 8) == 0 ? null : (short)(x >> 3);

        int col = t * 12;
        dst[col + 0] = Code(p + q);
        dst[col + 1] = Code(p - 1);
        dst[col + 2] = Code(p * q);
        dst[col + 3] = Code(p / q);
        dst[col + 4] = Code(p % q);
        dst[col + 5] = Code(p & q);
        dst[col + 6] = Code(p | q);
        dst[col + 7] = Code(p ^ q);
        dst[col + 8] = Code(p << q);
        dst[col + 9] = Code(p >> 2);
        dst[col + 10] = Code(sp + sq);
        dst[col + 11] = Code(null + p);
    }

    // Every comparison, a null on either side, an operand of another type, a NaN and the mix of signs
    [GpuKernel]
    public static void LiftedComparisonKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int? p = (x & 1) == 0 ? null : (x & 7);
        int? q = (x & 2) == 0 ? null : ((x >> 3) & 7);
        double? d = (x & 4) == 0 ? null : ((x & 8) == 0 ? double.NaN : x);
        uint u = (uint)x;
        int? neg = (x & 16) == 0 ? null : -1;

        int col = t * 14;
        dst[col + 0] = p < q ? 1 : 0;
        dst[col + 1] = p <= q ? 1 : 0;
        dst[col + 2] = p > q ? 1 : 0;
        dst[col + 3] = p >= q ? 1 : 0;
        dst[col + 4] = p == q ? 1 : 0;
        dst[col + 5] = p != q ? 1 : 0;
        dst[col + 6] = p < 4 ? 1 : 0;
        dst[col + 7] = p == 2 ? 1 : 0;
        dst[col + 8] = p > null ? 1 : 0;
        dst[col + 9] = d == d ? 1 : 0;
        dst[col + 10] = d != d ? 1 : 0;
        dst[col + 11] = d < 1.0 ? 1 : 0;
        dst[col + 12] = neg == u ? 1 : 0;
        dst[col + 13] = neg < u ? 1 : 0;
    }

    // bool? & | ^ and the comparisons with a bool: every pair of null, false and true over the rows
    [GpuKernel]
    public static void LiftedBooleanLogicKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        bool? p = (x & 1) == 0 ? null : (x & 2) != 0;
        bool? q = (x & 4) == 0 ? null : (x & 8) != 0;

        int col = t * 8;
        dst[col + 0] = BoolCode(p & q);
        dst[col + 1] = BoolCode(p | q);
        dst[col + 2] = BoolCode(p ^ q);
        dst[col + 3] = p == true ? 1 : 0;
        dst[col + 4] = p != false ? 1 : 0;
        dst[col + 5] = p == q ? 1 : 0;
        dst[col + 6] = BoolCode(p & true);
        dst[col + 7] = BoolCode(false | q);
    }

    // The edges of the range wrap as C# does, and an operation on a null runs no division
    [GpuKernel]
    public static void LiftedArithmeticAtTheLimitsKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int zero = x * 0;
        int? high = (x & 1) == 0 ? null : int.MaxValue;
        int? low = (x & 1) == 0 ? null : int.MinValue;
        int? alwaysNull = null;
        short? shortMax = (x & 2) == 0 ? null : short.MaxValue;
        byte? byteMax = (x & 2) == 0 ? null : byte.MaxValue;

        int col = t * 7;
        dst[col + 0] = Code(high + 1);
        dst[col + 1] = Code(low - 1);
        dst[col + 2] = Code(high * 2);
        dst[col + 3] = Code(low * -1);
        dst[col + 4] = Code(alwaysNull / zero);
        dst[col + 5] = Code(shortMax + 1);
        dst[col + 6] = Code(byteMax + byteMax);
    }

    [GpuDeviceFunction]
    public static int? Step(ref int log, int digit, int value)
    {
        log = log * 10 + digit;
        int? result = null;
        if ((value & 1) != 0)
        {
            result = value;
        }

        return result;
    }

    // The operands are evaluated once, left to right, and the right one even when the left is null
    [GpuKernel]
    public static void LiftedOperandOrderKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int log = 0;
        int? sum = Step(ref log, 1, x) + Step(ref log, 2, x >> 1);
        int logCompare = 0;
        bool equal = Step(ref logCompare, 3, x) == Step(ref logCompare, 4, x >> 1);

        int col = t * 3;
        dst[col + 0] = Code(sum);
        dst[col + 1] = log;
        dst[col + 2] = logCompare * 10 + (equal ? 1 : 0);
    }

    // A call that reaches a barrier is an operand: the CPU state machine splits the expression around it
    [GpuDeviceFunction]
    public static int? AfterBarrier(int digit, int value)
    {
        Gpu.SyncThreads();
        int? result = null;
        if ((value & 1) != 0)
        {
            result = value + digit;
        }

        return result;
    }

    [GpuKernel]
    public static void LiftedOperandsSplitByBarrierKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = t < n ? a[t] : 0;
        int? sum = AfterBarrier(1, x) + AfterBarrier(2, x >> 1);
        bool less = AfterBarrier(3, x) < AfterBarrier(4, x >> 1);
        if (t >= n)
        {
            return;
        }

        int col = t * 2;
        dst[col + 0] = Code(sum);
        dst[col + 1] = less ? 1 : 0;
    }

    // An operand that is a value converted to T? is never null: (int?)x + 1 has a value on every row
    [GpuKernel]
    public static void LiftedConvertedOperandsKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int y = x >> 1;
        int? p = (x & 1) == 0 ? null : x;

        int col = t * 9;
        dst[col + 0] = Code((int?)x + 1);
        dst[col + 1] = (int?)x == 3 ? 1 : 0;
        dst[col + 2] = Code(1 - (int?)x);
        dst[col + 3] = (int?)x < (int?)y ? 1 : 0;
        dst[col + 4] = Code((int?)x * (int?)y);
        dst[col + 5] = (int?)x != 3 ? 1 : 0;
        dst[col + 6] = Code((int?)x + p);
        dst[col + 7] = Code(p - (int?)y);
        dst[col + 8] = (int?)x == p ? 1 : 0;
    }

    // An operand cast explicitly to T? keeps C#'s saturating conversion: (int?)double.NaN is 0 and (int?)1e10 is
    // int.MaxValue, so (int?)d + 1 is 1 and int.MinValue
    [GpuKernel]
    public static void LiftedCastOperandsKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        double d = (x & 3) == 0 ? double.NaN : (x & 3) == 1 ? 1e10 : (x & 3) == 2 ? -1e10 : x * 0.5;
        float f = (float)d;
        int? p = (x & 4) == 0 ? null : x;

        int col = t * 6;
        dst[col + 0] = Code((int?)d + 1);
        dst[col + 1] = (int?)d == 0 ? 1 : 0;
        dst[col + 2] = Code((int?)f + p);
        dst[col + 3] = (int)((uint?)d + 1u ?? 7u);
        dst[col + 4] = Code((int?)(long?)d - 1);
        dst[col + 5] = (int?)d < p ? 1 : 0;
    }

    // A lifted / and % on nint?: the managed path keeps the C# operator (no helper for nint?), so the generated C#
    // still compiles
    [GpuKernel]
    public static void LiftedNativeIntegerDivisionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        nint? p = (x & 1) == 0 ? null : (nint)x;
        nint? q = (x & 2) == 0 ? null : (nint)((x & 62) + 1);

        int col = t * 2;
        dst[col + 0] = Code((int?)(p / q));
        dst[col + 1] = Code((int?)(p % q));
    }

    // A lifted operator is an operand of another one, and the operands reach a barrier: the CPU state machine splits the
    // outer expression around the inner one, which it reads from a context temporary
    [GpuKernel]
    public static void LiftedNestedOperandsSplitByBarrierKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = t < n ? a[t] : 0;
        int? product = (AfterBarrier(1, x) + 1) * AfterBarrier(2, x >> 1);
        int? chain = (AfterBarrier(3, x) + AfterBarrier(4, x >> 1)) * AfterBarrier(5, x >> 2);
        bool less = (AfterBarrier(6, x) + 1) < AfterBarrier(7, x >> 1);
        if (t >= n)
        {
            return;
        }

        int col = t * 3;
        dst[col + 0] = Code(product);
        dst[col + 1] = Code(chain);
        dst[col + 2] = less ? 1 : 0;
    }

    // MinValue / -1 and MinValue % -1 give the GPU result (MinValue and 0) on every path, as the divisions that are not
    // lifted do (06_semantics.md); a null result is 7 here, which no division of these values gives
    [GpuDeviceFunction]
    public static int Quotient(int? value) => value.HasValue ? value.Value : 7;

    // 1 for long.MinValue, 2 for 0, 7 for null
    [GpuDeviceFunction]
    public static int LongQuotient(long? value) =>
        value.HasValue ? (value.Value == long.MinValue ? 1 : (value.Value == 0 ? 2 : 3)) : 7;

    [GpuKernel]
    public static void LiftedDivisionAtTheMinimumKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t];
        int? minimum = int.MinValue + (x & 0);
        int? minusOne = -1 - (x & 0);
        long? longMinimum = long.MinValue + (x & 0);
        long? longMinusOne = -1L - (x & 0);
        int? none = (x & 0) == 0 ? null : x;

        int col = t * 7;
        dst[col + 0] = Quotient(minimum / minusOne);
        dst[col + 1] = Quotient(minimum % minusOne);
        dst[col + 2] = LongQuotient(longMinimum / longMinusOne);
        dst[col + 3] = LongQuotient(longMinimum % longMinusOne);
        dst[col + 4] = Quotient(minimum / none);
        dst[col + 5] = Quotient(minimum / (int?)-1);
        dst[col + 6] = Quotient(minimum / (minusOne + 1 - 1));
    }
}
