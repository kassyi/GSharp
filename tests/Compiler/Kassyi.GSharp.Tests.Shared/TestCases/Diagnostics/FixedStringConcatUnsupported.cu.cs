using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// The string of fixed (char* p = text) is the view that the device holds: a concatenation is a string that the device
// cannot make, which is GSH0002 at the expression
[SkipSnapshotConsistency("Diagnostics case")]
public static unsafe partial class FixedStringConcatKernels
{
    [GpuDeviceFunction]
    public static int FirstOfTwice(string text)
    {
        fixed (char* p = text + text)
        {
            return p[0];
        }
    }

    [GpuDeviceFunction]
    public static int FirstOfParameter(string text)
    {
        fixed (char* p = text)
        {
            return p[0];
        }
    }

    [GpuKernel]
    public static void FixedStringConcatKernel(int[] data)
    {
        data[0] = FirstOfTwice("ab") + FirstOfParameter("cd");
    }
}
