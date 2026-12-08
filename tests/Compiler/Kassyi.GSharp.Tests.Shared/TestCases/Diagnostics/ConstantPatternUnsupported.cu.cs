using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// A constant pattern the device has no comparison for is GSH0003 at the pattern, on the `is` form and in a switch
// expression alike: the null constant on a string, and a constant against a Nullable of a type that is not a primitive or
// an enum
public static unsafe partial class ConstantPatternUnsupportedKernels
{
    [GpuDeviceFunction]
    public static int NullConstantOnAString(string? text)
    {
        const string Nothing = null;
        return text is Nothing ? 1 : 0;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DecimalIsKernel(int[] data)
    {
        const decimal Zero = 0m;
        decimal? value = data[0] > 0 ? 0m : null;
        data[0] = value is Zero ? 1 : 2;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DecimalSwitchKernel(int[] data)
    {
        decimal? value = data[0] > 0 ? 0m : null;
        data[0] = value switch
        {
            0m => 1,
            _ => 2
        };
    }
}
