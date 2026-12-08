#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>An enum whose members are the constants of a constant pattern and the default of an optional parameter.</summary>
public enum FormsColor
{
    Red,
    Green,
    Blue
}

/// <summary>A narrow flags enum, whose default value is a constant expression.</summary>
[Flags]
public enum FormsFlags : byte
{
    None = 0,
    First = 1,
    Second = 2,
    Third = 4
}

/// <summary>A struct that an optional parameter takes the default of.</summary>
public struct FormsPair
{
    public int A;
    public int B;
}

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: a constant named in an
/// <c>is</c> test, the omitted argument of an optional parameter, and a pointer in a switch expression.
/// </summary>
public static unsafe partial class CSharpFormsConstantDifferentialKernels
{
    public const int FieldTwo = 2;

    public const int OptionalScale = 7;

    public static readonly string[] IsConstantColumns =
    [
        "local", "field", "enum", "long", "char", "nullable", "nan", "operand_once", "bool", "negative", "min_value",
        "byte", "float"
    ];

    /// <summary>
    /// <c>x is K</c> where <c>K</c> is a constant written as a name is the constant pattern <c>x == K</c>, not a test
    /// of the type of <c>x</c>: the result depends on the value of <c>x</c>.
    /// </summary>
    [GpuKernel]
    public static void IsConstantNameKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        const int Two = 2;
        const long LongThree = 3;
        const char CharB = 'b';
        const bool BoolTrue = true;
        const int MinusTwo = -2;
        const byte ByteTwo = 2;
        const float OneAndAHalf = 1.5f;
        const double NotANumber = double.NaN;
        const int Lowest = int.MinValue;
        int w = a[t] & 7;
        long l = w * 1L;
        char ch = (char)('a' + (w % 3));
        int? maybe = (w & 1) == 0 ? w : null;
        double d = w == 3 ? double.NaN : w;
        int k = w;
        bool b = (w & 1) == 0;
        byte by = (byte)w;
        float f = w == 7 ? 1.5f : w;

        int col = t * 13;
        dst[col + 0] = w is Two ? 1 : 0;
        dst[col + 1] = w is FieldTwo ? 1 : 0;
        dst[col + 2] = (FormsColor)(w % 3) is FormsColor.Green ? 1 : 0;
        dst[col + 3] = l is LongThree ? 1 : 0;
        dst[col + 4] = ch is CharB ? 1 : 0;
        dst[col + 5] = maybe is Two ? 1 : 0;
        dst[col + 6] = d is NotANumber ? 1 : 0;
        // The operand is evaluated once, as in C#
        dst[col + 7] = (Step(ref k) is Two ? 100 : 0) + k;
        dst[col + 8] = b is BoolTrue ? 1 : 0;
        dst[col + 9] = (w - 4) is MinusTwo ? 1 : 0;
        dst[col + 10] = (w == 5 ? int.MinValue : w) is Lowest ? 1 : 0;
        dst[col + 11] = by is ByteTwo ? 1 : 0;
        dst[col + 12] = f is OneAndAHalf ? 1 : 0;
    }

    [GpuDeviceFunction]
    public static int Step(ref int k)
    {
        k++;
        return k;
    }

    public static readonly string[] OptionalColumns =
    [
        "enum_omitted", "enum_given", "long_omitted", "long_given", "expression_omitted", "expression_given",
        "new_struct", "default_struct", "default_of_struct", "flags_omitted", "flags_given"
    ];

    [GpuDeviceFunction]
    public static int OptionalEnum(int t, FormsColor e = FormsColor.Blue) => (t * 10) + (int)e;

    [GpuDeviceFunction]
    public static long OptionalLong(int t, long c = long.MinValue) => c + t;

    [GpuDeviceFunction]
    public static int OptionalExpression(int t, int k = OptionalScale * 2) => t + k;

    [GpuDeviceFunction]
    public static int OptionalNewStruct(int t, FormsPair p = new FormsPair()) => t + p.A + p.B;

    [GpuDeviceFunction]
    public static int OptionalDefaultStruct(int t, FormsPair p = default) => t + p.A + p.B;

    [GpuDeviceFunction]
    public static int OptionalDefaultOfStruct(int t, FormsPair p = default(FormsPair)) => t + p.A + p.B;

    [GpuDeviceFunction]
    public static int OptionalFlags(int t, FormsFlags f = FormsFlags.First | FormsFlags.Third) => t + (int)f;

    /// <summary>An omitted optional argument has the value of the default clause, whatever its form.</summary>
    [GpuKernel]
    public static void OptionalDefaultKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] & 255;
        var given = new FormsPair { A = 3, B = 4 };
        int col = t * 11;
        dst[col + 0] = OptionalEnum(x);
        dst[col + 1] = OptionalEnum(x, FormsColor.Green);
        dst[col + 2] = (int)(OptionalLong(x) >> 62);
        dst[col + 3] = (int)(OptionalLong(x, 5) >> 62);
        dst[col + 4] = OptionalExpression(x);
        dst[col + 5] = OptionalExpression(x, 1);
        dst[col + 6] = OptionalNewStruct(x) + (OptionalNewStruct(x, given) * 1000);
        dst[col + 7] = OptionalDefaultStruct(x) + (OptionalDefaultStruct(x, given) * 1000);
        dst[col + 8] = OptionalDefaultOfStruct(x) + (OptionalDefaultOfStruct(x, given) * 1000);
        dst[col + 9] = OptionalFlags(x);
        dst[col + 10] = OptionalFlags(x, FormsFlags.Second);
    }

    public static readonly string[] PointerSwitchColumns = ["null_arm", "discard_arm"];

    [GpuDeviceFunction]
    public static int PointerSwitch(int v)
    {
        int local = v;
        int* p = (v & 1) == 0 ? null : &local;
        return p switch
        {
            null => 100,
            _ => 200 + *p
        };
    }

    /// <summary>A switch expression on a pointer matches its <c>null</c> arm only for a null pointer.</summary>
    [GpuKernel]
    public static void PointerSwitchKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] & 255;
        int col = t * 2;
        dst[col + 0] = PointerSwitch(x);
        dst[col + 1] = PointerSwitch(x + 1);
    }

    public static readonly string[] OptionalExtraColumns =
    [
        "nullable_enum_omitted", "nullable_enum_null", "negative_zero", "ulong_max", "local_function", "other_file"
    ];

    [GpuDeviceFunction]
    public static int OptionalNullableEnum(int t, FormsColor? e = FormsColor.Green) => e.HasValue ? t + (int)e.Value : -t;

    [GpuDeviceFunction]
    public static int OptionalNullableNull(int t, FormsColor? e = null) => e.HasValue ? t + (int)e.Value : -t;

    [GpuDeviceFunction]
    public static int OptionalNegativeZero(double d = -0.0) => 1 / d < 0 ? 1 : 0;

    [GpuDeviceFunction]
    public static int OptionalUnsignedMax(int t, ulong u = ulong.MaxValue) => u == ulong.MaxValue ? t : -t;

    /// <summary>An omitted optional argument has the value of the default clause, whatever its form (more forms).</summary>
    [GpuKernel]
    public static void OptionalExtraKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = (a[t] & 255) + 1;
        int Local(int v, FormsColor e = FormsColor.Blue, long c = long.MinValue) => v + (int)e + (int)(c >> 62);

        int col = t * 6;
        dst[col + 0] = OptionalNullableEnum(x);
        dst[col + 1] = OptionalNullableNull(x);
        dst[col + 2] = OptionalNegativeZero();
        dst[col + 3] = OptionalUnsignedMax(x);
        dst[col + 4] = Local(x);
        dst[col + 5] = FormsOptionalLibrary.Combine(x) + FormsOptionalLibrary.Combine(x, FormsColor.Red);
    }
}
