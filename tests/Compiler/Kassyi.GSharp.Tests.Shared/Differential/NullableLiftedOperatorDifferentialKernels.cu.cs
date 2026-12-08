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
}
