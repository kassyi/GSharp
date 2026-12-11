using Kassyi.GSharp.Core;

[SkipSnapshotConsistency("Analyzer test input; the diagnostics are the subject")]
public static partial class GenericDeviceFunctionExplicitCall
{
    [GpuDeviceFunction]
    public static int Twice<T>(int n) => n * 2;

    [GpuKernel]
    public static void Kernel(int[] r)
    {
        r[0] = Twice<int>(r[0]);
    }
}
