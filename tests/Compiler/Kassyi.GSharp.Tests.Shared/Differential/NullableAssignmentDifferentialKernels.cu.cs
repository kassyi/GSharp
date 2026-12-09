#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential
{
    /// <summary>
    /// Differential kernels for the lifted unary operators, increments and compound assignments of
    /// <c>Nullable&lt;T&gt;</c> variables: the operand is null on some rows of the input.
    /// </summary>
    public static partial class NullableAssignmentDifferentialKernels
    {
        [GpuDeviceFunction]
        public static int Code(int? value) => value.HasValue ? value.Value : int.MinValue;

        [GpuDeviceFunction]
        public static int BoolCode(bool? value) => value.HasValue ? (value.Value ? 1 : 0) : 2;

        [GpuDeviceFunction]
        public static int? ChangeTarget(ref int? target)
        {
            target = 100;
            return 1;
        }

        [GpuKernel]
        public static void LiftedUnaryKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? p = (x & 1) == 0 ? null : x;
            short? sp = (x & 2) == 0 ? null : (short)x;
            uint? up = (x & 4) == 0 ? null : (uint)x;
            bool? b = (x & 8) == 0 ? null : (x & 16) != 0;
            double? d = (x & 32) == 0 ? null : x * 0.5;

            int col = t * 7;
            dst[col + 0] = Code(-p);
            dst[col + 1] = Code(+p);
            dst[col + 2] = Code(~p);
            dst[col + 3] = BoolCode(!b);
            dst[col + 4] = Code(-sp);
            dst[col + 5] = d.HasValue ? (int)(-d).Value : int.MinValue;
            dst[col + 6] = (-up).HasValue ? 1 : 0;
        }

        // The old value, the new value and the variable after ++ and -- on int?, short? and byte?
        [GpuKernel]
        public static void LiftedIncrementKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? p = (x & 1) == 0 ? null : x;
            int? old = p++;
            int? increased = ++p;
            int? q = (x & 2) == 0 ? null : x;
            int? decreasedOld = q--;
            int? decreased = --q;
            short? s = (x & 4) == 0 ? null : short.MaxValue;
            s++;
            byte? bt = (x & 8) == 0 ? null : (byte)0;
            bt--;

            int col = t * 8;
            dst[col + 0] = Code(old);
            dst[col + 1] = Code(increased);
            dst[col + 2] = Code(p);
            dst[col + 3] = Code(decreasedOld);
            dst[col + 4] = Code(decreased);
            dst[col + 5] = Code(q);
            dst[col + 6] = Code(s);
            dst[col + 7] = Code(bt);
        }

        [GpuKernel]
        public static void LiftedCompoundAssignmentKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? q = (x & 2) == 0 ? null : (x & 62) + 1;
            int? add = (x & 1) == 0 ? null : x;
            add += q;
            int? subtract = (x & 1) == 0 ? null : x;
            subtract -= 1;
            int? multiply = (x & 1) == 0 ? null : x;
            multiply *= q;
            int? divide = (x & 1) == 0 ? null : x;
            divide /= q;
            int? remainder = (x & 1) == 0 ? null : x;
            remainder %= q;
            int? shift = (x & 1) == 0 ? null : x;
            shift <<= 2;
            int? bitwise = (x & 1) == 0 ? null : x;
            bitwise &= q;
            bitwise |= 16;
            bitwise ^= q;
            short? narrow = (x & 4) == 0 ? null : short.MaxValue;
            narrow += 1;
            int? withNull = (x & 1) == 0 ? null : x;
            withNull += null;
            int? oldFirst = (x & 1) == 0 ? null : x;
            oldFirst += ChangeTarget(ref oldFirst);
            bool? p1 = (x & 8) == 0 ? null : (x & 16) != 0;
            bool? p2 = (x & 32) == 0 ? null : (x & 64) != 0;
            bool? conjunction = p1;
            conjunction &= p2;
            bool? disjunction = p1;
            disjunction |= p2;
            double? real = (x & 4) == 0 ? null : 2.5;
            real += 1.5;

            int col = t * 12;
            dst[col + 0] = Code(add);
            dst[col + 1] = Code(subtract);
            dst[col + 2] = Code(multiply);
            dst[col + 3] = Code(divide);
            dst[col + 4] = Code(remainder);
            dst[col + 5] = Code(shift);
            dst[col + 6] = Code(bitwise);
            dst[col + 7] = Code(narrow);
            dst[col + 8] = Code(withNull);
            dst[col + 9] = Code(oldFirst);
            dst[col + 10] = BoolCode(conjunction) * 10 + BoolCode(disjunction);
            dst[col + 11] = real.HasValue ? (int)(real.Value * 2) : int.MinValue;
        }
    }
}
