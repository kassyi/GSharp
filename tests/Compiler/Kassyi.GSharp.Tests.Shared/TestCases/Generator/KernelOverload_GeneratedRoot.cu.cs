using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class GeneratedRootKernels
    {
        // The root class that holds the generated error site table, function and module fields is reserved
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_host(int[] data, int index) { data[index] = 1; }
    }
}
