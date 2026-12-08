using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class FunctionHolderKernels
    {
        // The CUDA function fields are in the leaf __gsharp_host.__gsharp_functions (no GSH0059), but GSH0055 rejects it as a kernel name
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_functions(int[] data, int index) { data[index] = 1; }
    }
}
