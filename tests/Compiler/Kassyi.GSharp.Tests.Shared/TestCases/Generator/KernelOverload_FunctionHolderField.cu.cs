using Kassyi.GSharp.Core;
namespace OverloadTest
{
    public static partial class FunctionHolderKernels
    {
        // A class whose kernels have launchers gets the nested class __gsharp_functions (CUDA)
        [GpuKernel]
        [SkipSnapshotConsistency("Generator case")]
        public static void __gsharp_functions(int[] data, int index) { data[index] = 1; }
    }
}
