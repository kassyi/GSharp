#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// String forms that the device cannot hold: a string parameter is a read-only view, so it is not assigned, passed as
// out, matched against a constant pattern or switched on; a value the device cannot make is GSH0002 wherever it reaches
// a null test or IsNullOrEmpty
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DeviceStringFormsKernels
{
    [GpuDeviceFunction]
    public static int Assign(string text)
    {
        text = "a";
        return text.Length;
    }

    [GpuDeviceFunction]
    public static int CoalesceAssign(string? text)
    {
        text ??= "x";
        return text.Length;
    }

    [GpuDeviceFunction]
    public static void OutParameter(out string text)
    {
        text = "a";
    }

    [GpuDeviceFunction]
    public static int ConstantPattern(string text) => text is "abc" ? 1 : 0;

    [GpuDeviceFunction]
    public static int SwitchStatement(string text)
    {
        switch (text)
        {
            case "a":
                return 1;
            default:
                return 0;
        }
    }

    [GpuDeviceFunction]
    public static int SwitchExpression(string text) => text switch { "a" => 1, _ => 0 };

    [GpuDeviceFunction]
    public static int NullOrEmptyOfConcatenation(int x) => string.IsNullOrEmpty("n" + x) ? 1 : 0;

    [GpuDeviceFunction]
    public static int NullTestOfConcatenation(int x) => ("n" + x) is null ? 1 : 0;

    [GpuKernel]
    public static void DummyKernel(int[] o)
    {
        o[0] = 1;
    }
}
