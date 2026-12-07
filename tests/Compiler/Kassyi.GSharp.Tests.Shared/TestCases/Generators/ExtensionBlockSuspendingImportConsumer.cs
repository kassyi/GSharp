using ExtensionBlockSuspendingCase;
using Kassyi.GSharp.Core;

namespace ExtensionBlockSuspendingImportCase;

public static partial class ImportKernels
{
    [GpuKernel]
    public static void ImportKernel(int[] data)
    {
        int t = ThreadIndex.X;
        data[t] = int.SyncAdd(data[t]);
    }
}
