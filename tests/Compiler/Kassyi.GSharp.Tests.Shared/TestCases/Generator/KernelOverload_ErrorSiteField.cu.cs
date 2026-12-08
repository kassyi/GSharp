using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class ErrorSiteKernels
    {
        // The table is in the leaf __gsharp_host.__gsharp_sites, not in the class (no GSH0059), but GSH0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_sites(int[] data, int index) { data[index] = 1; }
    }
}
