using ExtensionBlockCase;
using Kassyi.GSharp.Core;

namespace ExtensionBlockImportCase;

public static partial class ImportKernels
{
    [GpuKernel]
    public static void ImportKernel(int[] data)
    {
        data[0] = int.Twice(data[1]);
        data[2] = int.Twice((long)data[1]);
        data[3] = long.Twice((short)data[1]);
        data[4] = Ext.Twice((byte)data[1]);
        data[5] = Ext.Chain(data[1]);
    }
}
