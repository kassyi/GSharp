#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: <c>fixed</c> over a string
/// and a ref local declared in a <c>for</c> statement.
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

    public static readonly string[] RefLocalForColumns = ["rebound", "readonly", "two_declarators"];

    /// <summary>A ref local declared in a <c>for</c> statement is rebound by its iterator.</summary>
    [GpuKernel]
    public static void RefLocalForKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int p = a[t] & 255;
        int q = 2;
        int i = 0;
        for (ref int x = ref p; i < 2; i++, x = ref q)
        {
            x += 10;
        }

        int sum = 0;
        for (ref readonly int y = ref p; i < 4; i++)
        {
            sum += y;
        }

        int u = 5;
        int v = 6;
        for (ref int first = ref u, second = ref v; i < 5; i++)
        {
            first += 100;
            second += 1000;
        }

        int col = t * 3;
        dst[col + 0] = (p * 100) + q;
        dst[col + 1] = sum;
        dst[col + 2] = u + v;
    }

    public static readonly string[] ScopedRefForColumns = ["scoped_ref"];

    /// <summary>A <c>scoped ref</c> local declared in a <c>for</c> statement.</summary>
    [GpuKernel]
    public static void ScopedRefForKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int p = a[t] & 255;
        for (scoped ref int x = ref p; x < 1000; x += 300)
        {
            x += 1;
        }

        dst[t] = p;
    }
}
