#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public struct TuplePairBox
    {
        public (int A, int B) Pair;
    }

    public static partial class CSharp7TupleKernels
    {
        [GpuDeviceFunction]
        public static int Weigh((int A, int B) p) => p.A * 3 + p.B;

        [GpuDeviceFunction]
        public static (int A, int B) Make(int v)
        {
            (int A, int B) p = default;
            p.A = v;
            p.B = v + 1;
            return p;
        }

        [GpuDeviceFunction]
        public static void Bump(ref (int A, int B) p)
        {
            p.A += 1;
            p.B -= 1;
        }

        [GpuDeviceFunction]
        public static void MakeOut(int v, out (int A, int B) p)
        {
            p = default;
            p.A = v;
            p.B = v * 2;
        }

        // A tuple local created with default and filled element by element: Item names, declared names, a long and
        // an int element, and the elements past the seventh (Rest)
        [GpuKernel]
        public static void TupleDefaultFillKernel(int[] o)
        {
            int t = ThreadIndex.X;
            (int, int) plain = default;
            plain.Item1 = t;
            (int a, int b) named = default;
            named.a = t;
            named.b -= 1;
            (long a, int b) mixed = default;
            mixed.a = t - 16;
            mixed.b = 3;
            (int, int, int, int, int, int, int, int, int) wide = default;
            wide.Item8 = t;
            wide.Item9 = 9;
            Gpu.SyncThreads();
            o[t] = plain.Item1 * 10 + plain.Item2;
            o[t + 32] = named.a - named.b * 2;
            o[t + 64] = (int)(mixed.a * 1000) + mixed.b;
            o[t + 96] = wide.Item8 * 10 + wide.Item9;
        }

        // A tuple variable passed to a device function, returned from one, and passed by ref
        [GpuKernel]
        public static void TupleDeviceFunctionKernel(int[] o)
        {
            int t = ThreadIndex.X;
            (int A, int B) p = default;
            p.A = t;
            p.B = -t;
            Gpu.SyncThreads();
            o[t] = Weigh(p);
            var q = Make(t);
            o[t + 32] = q.A * 10 + q.B;
            Bump(ref p);
            Gpu.SyncThreads();
            Bump(ref p);
            o[t + 64] = p.A * 10 + p.B;
        }

        // An out tuple parameter; the local made by out var is used before any barrier
        [GpuKernel]
        public static void TupleOutParameterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            MakeOut(t, out var p);
            o[t] = p.A;
            o[t + 32] = p.B;
        }

        // A tuple field of a struct, assigned element by element
        [GpuKernel]
        public static void TupleStructFieldKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var box = new TuplePairBox();
            box.Pair.A = t;
            box.Pair.B = 2;
            Gpu.SyncThreads();
            box.Pair.A += 1;
            o[t] = box.Pair.A + box.Pair.B * 10;
        }
    }
}
