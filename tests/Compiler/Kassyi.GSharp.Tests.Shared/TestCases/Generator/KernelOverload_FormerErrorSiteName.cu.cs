using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class FormerErrorSiteNameKernels
    {
        // The error site table used to be the field s_errorSites, a name that every kernel class reserved; it is now
        // the leaf class __gsharp_host.__gsharp_sites, so a kernel may have the old name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void s_errorSites(int[] data, int index) { data[index] = 1; }
    }
}
