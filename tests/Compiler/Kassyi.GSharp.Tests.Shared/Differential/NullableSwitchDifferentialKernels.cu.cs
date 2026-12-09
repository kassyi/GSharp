#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential
{
    /// <summary>
    /// Differential kernels for the switch statement on a <c>Nullable&lt;T&gt;</c>: a null goes to <c>case null</c>,
    /// else to <c>default</c>, else past the switch.
    /// </summary>
    public static partial class NullableSwitchDifferentialKernels
    {
        [GpuKernel]
        public static void CasesAndDefaultKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result;
            switch (subject)
            {
                case 1:
                    result = 10;
                    break;
                case 2:
                    result = 20;
                    break;
                case 0:
                    result = 5;
                    break;
                default:
                    result = -1;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void CaseNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result;
            switch (subject)
            {
                case null:
                    result = -100;
                    break;
                case 1:
                    result = 10;
                    break;
                default:
                    result = 7;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void NeitherDefaultNorNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result = -5;
            switch (subject)
            {
                case 1:
                    result = 10;
                    break;
                case 2:
                    result = 20;
                    break;
            }

            dst[t] = result;
        }

        [GpuKernel]
        public static void GotoCaseNullKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            int result = 0;
            switch (subject)
            {
                case 1:
                    result = 10;
                    goto case null;
                case null:
                    result += 1;
                    break;
                case 2:
                    result = 30;
                    goto default;
                default:
                    result += 99;
                    break;
            }

            dst[t] = result;
        }

        // case null shares a section with a value, and a bool? and a long? subject
        [GpuKernel]
        public static void SharedSectionsKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            int? subject = (x & 1) == 0 ? null : (x >> 1) % 5 - 2;
            bool? flag = (x & 2) == 0 ? null : (x & 4) != 0;
            long? wide = (x & 8) == 0 ? null : (x >> 4) % 3;
            int shared;
            switch (subject)
            {
                case null:
                case 2:
                    shared = 3;
                    break;
                default:
                    shared = 4;
                    break;
            }

            int boolean;
            switch (flag)
            {
                case true:
                    boolean = 1;
                    break;
                case false:
                    boolean = 0;
                    break;
                case null:
                    boolean = 2;
                    break;
                default:
                    boolean = 9;
                    break;
            }

            int wideResult = -1;
            switch (wide)
            {
                case 0:
                    wideResult = 100;
                    break;
                case 1:
                    wideResult = 101;
                    break;
                case null:
                    wideResult = 102;
                    break;
            }

            int col = t * 3;
            dst[col + 0] = shared;
            dst[col + 1] = boolean;
            dst[col + 2] = wideResult;
        }

        /// <summary>A struct that a switch on a nullable value of it can only test against null.</summary>
        public struct SwitchCell
        {
            public int Field;
        }

        [GpuDeviceFunction]
        public static SwitchCell MakeCell(int field)
        {
            SwitchCell cell = default;
            cell.Field = field;
            return cell;
        }

        // The value is not an integer, char, bool or enum: only case null and default can name it, and a C++ switch
        // cannot take it
        [GpuKernel]
        public static void NonIntegerSubjectKernel(int[] a, int[] dst, int n)
        {
            int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
            if (t >= n)
            {
                return;
            }

            int x = a[t];
            SwitchCell? cell = (x & 1) == 0 ? null : MakeCell(x);
            double? real = (x & 2) == 0 ? null : x * 0.5;
            float? single = (x & 4) == 0 ? null : x * 0.25f;

            int structResult;
            switch (cell)
            {
                case null:
                    structResult = -100;
                    break;
                default:
                    structResult = 7;
                    break;
            }

            int doubleResult = 3;
            switch (real)
            {
                case null:
                    doubleResult = -200;
                    break;
            }

            int singleResult = 4;
            switch (single)
            {
                default:
                    singleResult = 9;
                    break;
            }

            int col = t * 3;
            dst[col + 0] = structResult;
            dst[col + 1] = doubleResult;
            dst[col + 2] = singleResult;
        }
    }
}
