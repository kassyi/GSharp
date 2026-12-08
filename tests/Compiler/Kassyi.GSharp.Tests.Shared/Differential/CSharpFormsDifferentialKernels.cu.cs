#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A struct whose constructor initializer and field initializer declare a variable with <c>out var</c>.
/// </summary>
public struct FormsPoint
{
    public int X;
    public int Y;
    public int Z = CSharpFormsDifferentialKernels.Half(7, out var half) ? half : 0;

    public FormsPoint(int value) : this(
        CSharpFormsDifferentialKernels.Half(value, out var half) ? half : 0,
        half + 1)
    {
    }

    public FormsPoint(int x, int y)
    {
        X = x;
        Y = y;
    }
}

/// <summary>A struct whose field initializer declares a variable named as the parameter of its constructor.</summary>
public struct FormsNamed
{
    public int W = CSharpFormsDifferentialKernels.Half(9, out var value) ? value : 0;

    public FormsNamed(int value)
    {
        W += value;
    }
}

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: <c>fixed</c> over a string,
/// a ref local declared in a <c>for</c> statement, and an <c>out var</c> in a constructor initializer and in a
/// field initializer.
/// </summary>
public static unsafe partial class CSharpFormsDifferentialKernels
{
    public const string Greeting = "aéz";

    [GpuDeviceFunction]
    public static bool Half(int v, out int h)
    {
        h = v / 2;
        return true;
    }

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

    public static readonly string[] OutVarInitializerColumns = ["constructor_initializer", "field_initializer"];

    /// <summary>
    /// An <c>out var</c> of a constructor initializer is in scope in its other arguments, and one of a field
    /// initializer in that initializer.
    /// </summary>
    [GpuKernel]
    public static void OutVarInitializerKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        var point = new FormsPoint(a[t] & 255);
        int col = t * 2;
        dst[col + 0] = (point.X * 100) + point.Y;
        dst[col + 1] = point.Z;
    }

    public static readonly string[] ConstructorColumns = ["field_initializer_and_parameter"];

    /// <summary>A variable of a field initializer does not clash with the parameter of the constructor.</summary>
    [GpuKernel]
    public static void FieldInitializerNameKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        var named = new FormsNamed(a[t] & 255);
        dst[t] = named.W;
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
