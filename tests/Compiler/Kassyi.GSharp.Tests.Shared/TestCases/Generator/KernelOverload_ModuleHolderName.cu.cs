using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class ModuleHolderNameKernels
    {
        // __gsharp_modules is the nested class of a class with [CudaImport] or YAML module launchers, not of a kernel
        // class; the name is still rejected as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_modules(int[] data, int index) { data[index] = 1; }
    }
}
