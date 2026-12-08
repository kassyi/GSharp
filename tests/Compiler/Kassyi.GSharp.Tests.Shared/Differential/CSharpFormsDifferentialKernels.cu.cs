#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: <c>fixed</c> over a string.
/// </summary>
public static unsafe partial class CSharpFormsDifferentialKernels
{
    public const string Greeting = "aéz";

    public static readonly string[] FixedStringColumns = ["literal", "constant", "parameter", "terminator"];

    [GpuDeviceFunction]
    public static int FixedStringLiteral(int t)
    {
        int r = 0;
        fixed (char* p = "abc")
        {
            r = p[t % 3];
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int FixedStringConstant(int t)
    {
        int r = 0;
        fixed (char* p = Greeting)
        {
            r = p[t % 3];
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int FixedStringParameter(string s, int t)
    {
        int r = 0;
        fixed (char* p = s)
        {
            r = p[t % 2];
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int FixedStringTerminator()
    {
        int r = -1;
        fixed (char* p = "xy")
        {
            r = p[2];
        }

        return r;
    }

    /// <summary><c>fixed</c> over a string reads its UTF-16 code units and a terminating zero.</summary>
    [GpuKernel]
    public static void FixedStringKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] & 255;
        int col = t * 4;
        dst[col + 0] = FixedStringLiteral(x);
        dst[col + 1] = FixedStringConstant(x);
        dst[col + 2] = FixedStringParameter("hi", x);
        dst[col + 3] = FixedStringTerminator();
    }
}
