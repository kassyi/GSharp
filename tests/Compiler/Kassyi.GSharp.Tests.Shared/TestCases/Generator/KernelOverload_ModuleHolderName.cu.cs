using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class ModuleHolderNameKernels
    {
        // A class with [CudaImport] or YAML module launchers holds its module fields in __gsharp.Modules; the old
        // name __gsharp_modules is still rejected as a kernel name by GSH0055
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_modules(int[] data, int index) { data[index] = 1; }
    }
}
