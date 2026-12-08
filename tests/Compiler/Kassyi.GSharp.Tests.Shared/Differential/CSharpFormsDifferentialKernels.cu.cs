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
/// A struct with three initializers, two of which declare the same name.
/// </summary>
public struct FormsTwice
{
    public int A = CSharpFormsDifferentialKernels.Half(3, out var h) ? h : 0;
    public int B = CSharpFormsDifferentialKernels.Half(5, out var h) ? h : 0;
    public int C = CSharpFormsDifferentialKernels.Half(7, out var g) ? g : 0;

    public FormsTwice(int v)
    {
        A += v;
    }
}

/// <summary>A struct whose chained constructor declares two variables, one of which the other argument uses.</summary>
public struct FormsChained
{
    public int X;
    public int Y;

    public FormsChained(int v) : this(
        CSharpFormsDifferentialKernels.Half(v, out var k) ? k : 0,
        CSharpFormsDifferentialKernels.Half(v + 1, out var m) ? m + k : 0)
    {
    }

    public FormsChained(int x, int y)
    {
        X = x;
        Y = y;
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

    public static readonly string[] FixedStringColumns =
    [
        "literal", "constant", "parameter", "terminator", "derived_reads", "null_string", "empty_string", "one_char",
        "parameter_end", "read_only_callee", "recursive_callee"
    ];

    // Callees that only read the pointer take it; the second one calls itself
    [GpuDeviceFunction]
    public static int ReadAt(char* source, int index) => source[index];

    [GpuDeviceFunction]
    public static int SumTo(char* source, int count) => count == 0 ? 0 : source[count - 1] + SumTo(source, count - 1);

    [GpuDeviceFunction]
    public static int FixedStringCallees(int t, bool recursive)
    {
        int r = 0;
        fixed (char* p = "abc")
        {
            r = recursive ? SumTo(p, 3) : ReadAt(p + 1, t % 2);
        }

        return r;
    }

    // The pointer is read through locals that hold values derived from it, a cast pointer and the address of an element
    [GpuDeviceFunction]
    public static int FixedStringDerivedReads(int t)
    {
        int r = 0;
        fixed (char* p = "abc")
        {
            char* q = p + 1;
            char* e = &p[2];
            r = *q;
            q++;
            r += *q;
            r += *e;
            r += *(short*)p;
            r += (int)(q - p) * 1000;
            r += p == null ? 0 : 5;
            r += p[t % 3];
        }

        return r;
    }

    // null gives a null pointer, "" a pointer to the terminating zero
    [GpuDeviceFunction]
    public static int FixedStringProbe(string s)
    {
        int r = -2;
        fixed (char* p = s)
        {
            r = p == null ? -1 : p[0];
        }

        return r;
    }

    // The terminating zero of a string that is a parameter
    [GpuDeviceFunction]
    public static int FixedStringParameterEnd(string s)
    {
        int r = -2;
        fixed (char* p = s)
        {
            r = p[s.Length];
        }

        return r;
    }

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
        int col = t * 11;
        dst[col + 0] = FixedStringLiteral(x);
        dst[col + 1] = FixedStringConstant(x);
        dst[col + 2] = FixedStringParameter("hi", x);
        dst[col + 3] = FixedStringTerminator();
        dst[col + 4] = FixedStringDerivedReads(x);
        dst[col + 5] = FixedStringProbe(null);
        dst[col + 6] = FixedStringProbe("");
        dst[col + 7] = FixedStringProbe("a");
        dst[col + 8] = FixedStringParameterEnd("hi");
        dst[col + 9] = FixedStringCallees(x, false);
        dst[col + 10] = FixedStringCallees(x, true);
    }

    public static readonly string[] RefLocalForColumns = ["rebound", "readonly", "two_declarators", "stack_array"];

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

        int[] stack = new int[2];
        stack[1] = 7;
        int j = 0;
        for (ref int s = ref stack[0]; j < 2; j++, s = ref stack[1])
        {
            s += 5;
        }

        int col = t * 4;
        dst[col + 0] = (p * 100) + q;
        dst[col + 1] = sum;
        dst[col + 2] = u + v;
        dst[col + 3] = (stack[0] * 100) + stack[1];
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

    public static readonly string[] InitializerNamesColumns = ["same_name_a", "same_name_b", "third_initializer", "chained"];

    /// <summary>
    /// Several initializers of one struct declare the same name, and a chained constructor declares variables of its
    /// own, one of which its other argument uses.
    /// </summary>
    [GpuKernel]
    public static void InitializerNamesKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t] & 255;
        var twice = new FormsTwice(v);
        var chained = new FormsChained(v);
        int col = t * 4;
        dst[col + 0] = twice.A;
        dst[col + 1] = twice.B;
        dst[col + 2] = twice.C;
        dst[col + 3] = (chained.X * 1000) + chained.Y;
    }

    public static readonly string[] ScopedRefStatementColumns = ["scoped_ref", "scoped_ref_readonly"];

    /// <summary>A <c>scoped ref</c> local declared by a declaration statement.</summary>
    [GpuKernel]
    public static void ScopedRefStatementKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int p = a[t] & 255;
        scoped ref int x = ref p;
        x += 1;
        scoped ref readonly int y = ref p;
        int col = t * 2;
        dst[col + 0] = p;
        dst[col + 1] = y + 1000;
    }

    public static readonly string[] FieldInitializerNameColumns = ["field_initializer_and_parameter"];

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
