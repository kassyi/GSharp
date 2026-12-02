using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// GSH0002: a string argument that the device cannot make. A constant, a constant interpolation, nameof and a conditional
// of constants are device strings.
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DeviceStringValueKernels
{
    public const string Text = "k";

    [GpuDeviceFunction]
    public static int Take(string text) => 1;

    [GpuKernel]
    public static void StringArgumentsKernel(int[] o, int x)
    {
        o[0] = Take("n" + x);
        o[1] = Take(x.ToString());
        o[2] = Take($"{x}");
        o[3] = Take($"{Text}");
        o[4] = Take(nameof(x));
        o[5] = Take(x > 0 ? "a" : "b");
        o[6] = Take(x > 0 ? "a" : "b" + x);
    }
}
