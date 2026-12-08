#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // A struct with a fixed-size buffer, passed by value and as an array element
    public unsafe struct BufferedParameter
    {
        public int Tag;
        public fixed int V[4];
    }

    public struct FieldPair
    {
        public int X;
        public int Y;
    }

    public partial struct AccumulatorElement
    {
        public int X;
        public int Y;

        [GpuDeviceFunction]
        public void Add(int d)
        {
            X += d;
            Y += d;
        }

        [GpuDeviceFunction]
        public int Sum() => X + Y;
    }

    public static unsafe partial class KernelShapesKernels
    {
        [GpuKernel]
        public static void FixedBufferParameterKernel(BufferedParameter s, BufferedParameter[] arr, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = s.V[t & 3] + s.Tag * 100 + arr[t].V[1] * 10000;
            arr[t].V[2] = t;
        }

        // fixed over the address of a field of a struct array element, with two declarators
        [GpuKernel]
        public static void FixedFieldDeclaratorsKernel(FieldPair[] arr, int[] o)
        {
            int t = ThreadIndex.X;
            fixed (int* p = &arr[t].X, q = &arr[t].Y)
            {
                *p = t;
                *q += 7;
            }

            o[t] = arr[t].X + arr[t].Y;
        }

        [GpuKernel]
        public static void NullableParameterKernel(int?[] xs, int? scalar, int[] o)
        {
            int t = ThreadIndex.X;
            int? v = xs[t];
            o[t] = (v.HasValue ? v.Value : -1) + (scalar ?? 1000);
        }

        [GpuDeviceFunction]
        public static int ElementBody(AccumulatorElement[] vs, int t)
        {
            vs[t].Add(t);
            vs[t].X += 1;
            AccumulatorElement copy = vs[t];
            copy.Y = 1000;
            vs[t].Y++;
            return vs[t].Sum() * 10 + copy.Y;
        }

        [GpuKernel]
        public static void StructArrayParameterKernel(AccumulatorElement[] vs, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ElementBody(vs, t);
        }
    }

    // The kernel class is declared in two files; each part holds its own helper, constant and kernel
    public static partial class PartialClassKernels
    {
        [GpuDeviceFunction]
        public static int FirstPartHelper(int t) => t * 3 + FirstOffset;

        private const int FirstOffset = 5;

        [GpuKernel]
        public static void FirstPartKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = FirstPartHelper(t) + FirstOffset;
        }
    }
}
