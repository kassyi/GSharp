using Kassyi.GSharp.Core;
namespace HolderTest
{
    // A plain kernel and a kernel with an in parameter, which also gets the by-address form of its function
    public static partial class HolderKernels
    {
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void FillKernel(int[] data) { data[ThreadIndex.X] = 1; }

        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void ReadKernel(in int first, ref int second, int[] observed)
        {
            second += 10;
            observed[0] = first;
        }
    }
}
