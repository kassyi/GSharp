using Kassyi.GSharp.Core;
namespace HolderTest
{
    // A [CudaImport] method in the kernel class of CudaFunctionHolder.cu.cs: the kernel part and the [CudaImport] part
    // of the class both declare the root class of the generated static fields
    public static partial class HolderKernels
    {
        [CudaImport("holder.fatbin")]
        public static partial void Imported(int[] data);
    }
}
