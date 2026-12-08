using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class ModuleHolderNameKernels
    {
        // A class with [CudaImport] or YAML module launchers holds its module fields in __gsharp_host.__gsharp_modules;
        // the leaf name is free in the class, but GSH0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_modules(int[] data, int index) { data[index] = 1; }
    }
}
