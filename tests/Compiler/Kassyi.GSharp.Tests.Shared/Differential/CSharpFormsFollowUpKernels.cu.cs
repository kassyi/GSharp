#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct that declares a pattern variable in a constructor initializer and in a field initializer.</summary>
public struct FormsPattern
{
    public int X;
    public int W = CSharpFormsFollowUpKernels.Identity(4) is int k ? k + 1 : 0;

    public FormsPattern(int x, bool unused) : this(x is int k ? k + 1 : 0)
    {
    }

    public FormsPattern(int x)
    {
        X = x;
    }
}

/// <summary>A struct of two shorts, the element that the pointer of <c>fixed</c> over a string is read as.</summary>
public struct FormsShortPair
{
    public short A;
    public short B;
}

/// <summary>
/// Differential kernels for the follow-up of the C# forms of <see cref="CSharpFormsDifferentialKernels"/>: a member of
/// an element of the pointer of <c>fixed</c> over a string, a ref local of a pointer type (alone, <c>ref readonly</c>,
/// several in a <c>for</c> statement) and a pattern variable in a constructor and a field initializer.
/// </summary>
public static unsafe partial class CSharpFormsFollowUpKernels
{
    [GpuDeviceFunction]
    public static int Identity(int v) => v;

    public static readonly string[] FixedStringMemberColumns = ["member_reads", "member_address", "indexed_member"];

    /// <summary>A member of an element of the string pointer is read, and its address is taken and read.</summary>
    [GpuKernel]
    public static void FixedStringMemberKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] & 255;
        int r0 = 0;
        int r1 = 0;
        int r2 = 0;
        fixed (char* p = "abcd")
        {
            FormsShortPair* pair = (FormsShortPair*)p;
            r0 = pair[0].A + (*pair).B;
            short* q = &pair[1].A;
            r1 = *q + (*(&(*pair).B));
            r2 = ((FormsShortPair*)p)[x % 2].B;
        }

        int col = t * 3;
        dst[col + 0] = r0;
        dst[col + 1] = r1;
        dst[col + 2] = r2;
    }

    public static readonly string[] RefPointerLocalColumns =
        ["rebound_through", "readonly_pointer", "two_declarators", "for_readonly", "local_function"];

    /// <summary>A ref local of a pointer type refers to the pointer, not to what the pointer points at.</summary>
    [GpuKernel]
    public static void RefPointerLocalKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t] & 255;
        int w = 7;
        int* p = &v;
        int* q = &w;
        ref int* r = ref p;
        r = q;
        int rebound = *p;

        int* s = &v;
        ref readonly int* ro = ref s;
        int readonlyPointer = *ro + 1;

        int i = 0;
        int two = 0;
        for (ref int* x = ref s, y = ref q; i < 1; i++)
        {
            two = *x + (*y * 1000);
        }

        int forReadonly = 0;
        for (ref readonly int* z = ref s; i < 2; i++)
        {
            forReadonly = *z + 2;
        }

        ref readonly int* Pick() => ref s;
        int fromFunction = *Pick() + 3;

        int col = t * 5;
        dst[col + 0] = rebound;
        dst[col + 1] = readonlyPointer;
        dst[col + 2] = two;
        dst[col + 3] = forReadonly;
        dst[col + 4] = fromFunction;
    }

    public static readonly string[] PatternInitializerColumns = ["constructor_initializer", "field_initializer"];

    /// <summary>A pattern variable of a constructor initializer and of a field initializer is declared before the call.</summary>
    [GpuKernel]
    public static void PatternInitializerKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        var value = new FormsPattern(a[t] & 255, true);
        int col = t * 2;
        dst[col + 0] = value.X;
        dst[col + 1] = value.W;
    }
}
