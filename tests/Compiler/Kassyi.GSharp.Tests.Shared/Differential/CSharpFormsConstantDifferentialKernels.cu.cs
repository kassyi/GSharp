#nullable enable
using Kassyi.GSharp.Core;
using static Kassyi.GSharp.Tests.Shared.Differential.FormsColor;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: a constant named in an
/// <c>is</c> test, the omitted argument of an optional parameter, and a pointer in a switch expression.
/// </summary>
public static unsafe partial class CSharpFormsConstantDifferentialKernels
{
    public const int FieldTwo = 2;

    public const int OptionalScale = 7;

    public const string EmptyText = "";

    public const string TextA = "a";

    public static readonly string[] IsConstantColumns =
    [
        "local", "field", "enum", "long", "char", "nullable", "nan", "operand_once", "bool", "negative", "min_value",
        "byte", "float", "operand_order"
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

        int col = t * 14;
        dst[col + 0] = w is Two ? 1 : 0;
        dst[col + 1] = w is FieldTwo ? 1 : 0;
        dst[col + 2] = (FormsColor)(w % 3) is FormsColor.Green ? 1 : 0;
        dst[col + 3] = l is LongThree ? 1 : 0;
        dst[col + 4] = ch is CharB ? 1 : 0;
        dst[col + 5] = maybe is Two ? 1 : 0;
        dst[col + 6] = d is NotANumber ? 1 : 0;
        // The operand is evaluated once, as in C#
        int once = Step(ref k) is Two ? 100 : 0;
        dst[col + 7] = once + k;
        dst[col + 8] = b is BoolTrue ? 1 : 0;
        dst[col + 9] = (w - 4) is MinusTwo ? 1 : 0;
        dst[col + 10] = (w == 5 ? int.MinValue : w) is Lowest ? 1 : 0;
        dst[col + 11] = by is ByteTwo ? 1 : 0;
        dst[col + 12] = f is OneAndAHalf ? 1 : 0;
        // The operand is evaluated before the k that is added to it, as in C#
        int order = w;
        dst[col + 13] = (Step(ref order) is Two ? 100 : 0) + order;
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

    public static readonly string[] PointerSwitchColumns = ["null_arm", "discard_arm", "pointer_arms"];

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

    // The arms are a void* and an int*: the switch has the type void*, which the int* arm converts to
    [GpuDeviceFunction]
    public static int PointerArmsSwitch(int v)
    {
        int local = v;
        int* p = (v & 1) == 0 ? null : &local;
        void* q = p switch
        {
            null => (void*)null,
            _ => p
        };
        return q == null ? 100 : 200 + *(int*)q;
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
        int col = t * 3;
        dst[col + 0] = PointerSwitch(x);
        dst[col + 1] = PointerSwitch(x + 1);
        dst[col + 2] = PointerArmsSwitch(x);
    }

    public static readonly string[] OptionalExtraColumns =
    [
        "nullable_enum_omitted", "nullable_enum_null", "negative_zero", "ulong_max", "local_function", "other_file",
        "not_a_number", "positive_infinity", "negative_infinity_float", "float_epsilon", "long_min_exact",
        "local_long_min_exact", "default_with_field_initializer", "local_default_struct", "local_default_initializer",
        "other_file_using_static", "overload_with_default"
    ];

    [GpuDeviceFunction]
    public static int OptionalNullableEnum(int t, FormsColor? e = FormsColor.Green) => e.HasValue ? t + (int)e.Value : -t;

    [GpuDeviceFunction]
    public static int OptionalNullableNull(int t, FormsColor? e = null) => e.HasValue ? t + (int)e.Value : -t;

    [GpuDeviceFunction]
    public static int OptionalNegativeZero(double d = -0.0) => 1 / d < 0 ? 1 : 0;

    [GpuDeviceFunction]
    public static int OptionalUnsignedMax(int t, ulong u = ulong.MaxValue) => u == ulong.MaxValue ? t : -t;

    [GpuDeviceFunction]
    public static int OptionalNotANumber(double d = double.NaN) => d != d ? 1 : 0;

    [GpuDeviceFunction]
    public static int OptionalPositiveInfinity(double d = double.PositiveInfinity) => d > double.MaxValue ? 1 : 0;

    [GpuDeviceFunction]
    public static int OptionalNegativeInfinityFloat(float f = float.NegativeInfinity) => f < float.MinValue ? 1 : 0;

    [GpuDeviceFunction]
    // 2e-45f is float.Epsilon itself (1.4e-45), so the upper bound is a few steps above it: below float.MinNormal (1.2e-38)
    // by far, which a stand-in such as FLT_MIN would not be
    public static int OptionalFloatEpsilon(float f = float.Epsilon) => f > 0f && f < 1e-44f ? 1 : 0;

    [GpuDeviceFunction]
    public static int OptionalLongMinimum(long c = long.MinValue) => (ulong)c == 1UL << 63 ? 1 : 0;

    // default is the all-zero value even for a struct whose field has an initializer
    [GpuDeviceFunction]
    public static int OptionalDefaultWithFieldInitializer(int t, FormsInitialized p = default) => t + p.A;

    // The omitted argument is written as {}: another overload with the same name and a second parameter that {} also
    // initializes must not make the call ambiguous in C++
    [GpuDeviceFunction]
    public static int OverloadWithDefault(int t, FormsPair p = default) => t + p.A;

    [GpuDeviceFunction]
    public static int OverloadWithDefault(int t, int n) => (t * 1000) + n;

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
        int LocalLongMinimum(long c = long.MinValue) => (ulong)c == 1UL << 63 ? 1 : 0;
        int LocalDefaultStruct(int v, FormsPair p = default) => v + p.A + p.B;
        int LocalDefaultInitialized(int v, FormsInitialized p = default) => v + p.A;

        int col = t * 17;
        dst[col + 0] = OptionalNullableEnum(x);
        dst[col + 1] = OptionalNullableNull(x);
        dst[col + 2] = OptionalNegativeZero();
        dst[col + 3] = OptionalUnsignedMax(x);
        dst[col + 4] = Local(x);
        dst[col + 5] = FormsOptionalLibrary.Combine(x) + FormsOptionalLibrary.Combine(x, FormsColor.Red);
        dst[col + 6] = OptionalNotANumber();
        dst[col + 7] = OptionalPositiveInfinity();
        dst[col + 8] = OptionalNegativeInfinityFloat();
        dst[col + 9] = OptionalFloatEpsilon();
        dst[col + 10] = OptionalLongMinimum();
        dst[col + 11] = LocalLongMinimum();
        dst[col + 12] = OptionalDefaultWithFieldInitializer(x);
        dst[col + 13] = LocalDefaultStruct(x);
        dst[col + 14] = LocalDefaultInitialized(x);
        dst[col + 15] = FormsOptionalLibrary.CombineStatic(x);
        dst[col + 16] = OverloadWithDefault(x) + OverloadWithDefault(x, 2);
    }

    public static readonly string[] IsConstantExtraColumns =
    [
        "string_empty", "string_a", "nullable_operand_once", "nan_operand_once", "nullable_nan", "double_from_int",
        "long_from_int", "byte_from_int", "enum_from_zero", "nullable_operand_order", "nan_operand_order",
        "string_conditional", "string_coalesce", "string_conditional_parameter"
    ];

    [GpuDeviceFunction]
    public static int StringIsEmpty(string? s) => s is EmptyText ? 1 : 0;

    [GpuDeviceFunction]
    public static int StringIsA(string? s) => s is TextA ? 1 : 0;

    [GpuDeviceFunction]
    public static int StringConditionalIsA(bool pick) => (pick ? "a" : "") is TextA ? 1 : 0;

    [GpuDeviceFunction]
    public static int StringCoalesceIsA(string? s) => (s ?? "a") is TextA ? 1 : 0;

    [GpuDeviceFunction]
    public static int StringConditionalParameterIsA(string? s, bool pick) => (pick ? s : "a") is TextA ? 1 : 0;

    [GpuDeviceFunction]
    public static int? StepNullable(ref int k)
    {
        k++;
        return k;
    }

    [GpuDeviceFunction]
    public static double StepNotANumber(ref int k)
    {
        k++;
        return double.NaN;
    }

    /// <summary>
    /// <c>x is K</c> for a string input (null is not the empty string), for an operand that the test reads twice (it is
    /// evaluated once), for a nullable NaN, and for a constant of another type than the input (it is converted to the
    /// type of the input as C# does).
    /// </summary>
    [GpuKernel]
    public static void IsConstantExtraKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        const int Two = 2;
        const int ZeroValue = 0;
        const double NotANumber = double.NaN;
        int w = a[t] & 7;
        int k = w;
        int j = w;
        double? maybeNotANumber = w == 3 ? double.NaN : ((w & 1) == 0 ? null : w);
        double d = w;
        long l = w;
        byte by = (byte)w;
        var flags = (FormsFlags)(w & 7);

        int col = t * 14;
        dst[col + 0] = w % 3 == 0 ? StringIsEmpty(null) : (w % 3 == 1 ? StringIsEmpty("") : StringIsEmpty("a"));
        dst[col + 1] = w % 3 == 0 ? StringIsA(null) : (w % 3 == 1 ? StringIsA("") : StringIsA("a"));
        int onceNullable = StepNullable(ref k) is Two ? 100 : 0;
        dst[col + 2] = onceNullable + k;
        int onceNotANumber = StepNotANumber(ref j) is NotANumber ? 100 : 0;
        dst[col + 3] = onceNotANumber + j;
        dst[col + 4] = maybeNotANumber is NotANumber ? 1 : 0;
        dst[col + 5] = d is Two ? 1 : 0;
        dst[col + 6] = l is Two ? 1 : 0;
        dst[col + 7] = by is Two ? 1 : 0;
        dst[col + 8] = flags is ZeroValue ? 1 : 0;
        int orderK = w;
        int orderJ = w;
        dst[col + 9] = (StepNullable(ref orderK) is Two ? 100 : 0) + orderK;
        dst[col + 10] = (StepNotANumber(ref orderJ) is NotANumber ? 100 : 0) + orderJ;
        dst[col + 11] = StringConditionalIsA(w % 2 == 0);
        dst[col + 12] = StringCoalesceIsA(w % 3 == 0 ? null : (w % 3 == 1 ? "" : "a"));
        dst[col + 13] = StringConditionalParameterIsA(w % 3 == 0 ? null : (w % 3 == 1 ? "" : "a"), w % 2 == 0);
    }

    public static readonly string[] NullableSwitchColumns = ["struct_null_arm", "int_null_and_constant", "double_null_and_nan"];

    /// <summary>A switch expression on a <c>Nullable&lt;T&gt;</c> matches its <c>null</c> arm whatever <c>T</c> is.</summary>
    [GpuKernel]
    public static void NullableSwitchKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int w = a[t] & 7;
        FormsPair? pair = (w & 1) == 0 ? null : new FormsPair { A = w };
        int? number = (w & 1) == 0 ? null : w;
        double? real = w == 3 ? double.NaN : ((w & 1) == 0 ? null : w);

        int col = t * 3;
        dst[col + 0] = pair switch
        {
            null => 1,
            _ => 2
        };
        dst[col + 1] = number switch
        {
            null => 10,
            3 => 30,
            _ => 40
        };
        dst[col + 2] = real switch
        {
            null => 100,
            double.NaN => 200,
            _ => 300
        };
    }

    public static readonly string[] LauncherDefaultColumns = ["sum"];

    /// <summary>
    /// The generated launcher gives an omitted default of the kernel its bound value; <c>Blue</c> is bound by the
    /// <c>using static</c> of this file, which the generated launcher does not have.
    /// </summary>
    [GpuKernel]
    public static void LauncherDefaultKernel(int[] a, int[] dst, int n, FormsColor e = Blue,
        int k = OptionalScale * 2, long c = long.MinValue)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = (a[t] & 255) + ((int)e * 100) + k + ((ulong)c == 1UL << 63 ? 1000 : 0);
    }
}
