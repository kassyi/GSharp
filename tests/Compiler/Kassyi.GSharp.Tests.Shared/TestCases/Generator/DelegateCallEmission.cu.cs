using System;
using Kassyi.GSharp.Core;

namespace DelegateCallEmissionTest
{
    public static partial class Kernels
    {
        [GpuDeviceFunction]
        private static int ApplyParameter(Func<int, int> f, int v) => f(v);

        [GpuDeviceFunction]
        private static int Square(int x) => x * x;

        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void CallsKernel(int[] dst, int k)
        {
            int t = ThreadIndex.X;
            Func<int, int> closure = x => x + k;
            Func<int, int> group = Square;
            dst[t] = ApplyParameter(closure, t) + closure(t) + group(t);
        }

        [GpuDeviceFunction]
        private static int ApplyIn(in Func<int, int> f, int v) => f(v);

        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void InArgumentKernel(int[] dst)
        {
            int t = ThreadIndex.X;
            Func<int, int> f = Square;
            dst[t] = ApplyIn((f = Square), t);
        }

        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void ParameterTypeKernel(float[] dst)
        {
            int t = ThreadIndex.X;
            Func<float, float> half = x => x / 2;
            dst[t] = half(3);
        }
    }
}
