using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class ErrorSiteKernels
    {
        // A class whose kernels have run-time checks gets the table in __gsharp.Sites: a former name, no GSH0059
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_sites(int[] data, int index) { data[index] = 1; }
    }
}
