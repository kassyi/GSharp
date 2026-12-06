#nullable enable
using Kassyi.GSharp.Core;
using System;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

// C# 8 switch expression on an enum (constant arms and a discard arm)
public enum SwColor : byte
{
    Red = 0,
    Green = 1,
    Blue = 2
}

public static partial class SwitchExprEnumKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        SwColor c = (SwColor)(v & 3);
        return c switch
        {
            SwColor.Red => 10,
            SwColor.Green => 20,
            SwColor.Blue => 30,
            _ => 40
        };
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        SwColor c = (SwColor)(v & 3);
        o[t] = c switch
        {
            SwColor.Red => 10,
            SwColor.Green => 20,
            SwColor.Blue => 30,
            _ => 40
        };
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 switch expression and switch statement with const-field arms
public static partial class SwitchExprNamedConstKernels
{
    private const int Five = 5;
    private const int Limit = int.MaxValue;

    [GpuDeviceFunction]
    public static int Dev(int v) => v switch { Five => 1, Limit => 2, -Five => 3, _ => 0 };

    [GpuDeviceFunction]
    public static int DevStmt(int v)
    {
        switch (v)
        {
            case Five:
                return 1;
            case Limit:
                return 2;
            default:
                return 0;
        }
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        o[t] = v switch { Five => 1, Limit => 2, -Five => 3, _ => 0 };
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void StmtKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevStmt(i[t]);
    }
}

// C# 8 switch expression with a throw-expression arm (not reached for the inputs)
public static partial class SwitchExprThrowArmKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        return (v & 1) switch
        {
            0 => v,
            1 => -v,
            _ => throw new InvalidOperationException("never")
        };
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        o[t] = (v & 1) switch
        {
            0 => v,
            1 => -v,
            _ => throw new InvalidOperationException("never")
        };
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 switch expression arms of mixed types (long with int arms, int? with a null arm) and in a local function
public static partial class SwitchExprMixedArmsKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        long a = (v & 3) switch { 0 => 1, 1 => 2L, _ => long.MaxValue };
        int? b = (v & 1) switch { 0 => 5, _ => null };
        int Local(int x) => x switch { 0 => 7, _ => x };
        return (int)(a >> 1) + (b ?? -1) + Local(v & 1);
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 switch expression on a Nullable<int> input with a null arm
public static partial class SwitchExprNullableKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        int? n = (v & 1) == 0 && v != int.MinValue ? null : v;
        return n switch { null => 1, 1 => 2, -1 => 3, int.MinValue => 4, _ => 5 };
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int? n = (v & 1) == 0 && v != int.MinValue ? null : v;
        o[t] = n switch { null => 1, 1 => 2, -1 => 3, int.MinValue => 4, _ => 5 };
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 switch expression on other input types (long, ulong, byte, char, bool, float)
public static partial class SwitchExprTypesKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        long l = v == int.MinValue ? long.MinValue : (v == int.MaxValue ? 2147483648L : v);
        ulong u = (ulong)(long)v;
        byte b = (byte)v;
        char c = (char)(v & 0xFF);
        bool q = (v & 1) == 0;
        float f = v == 0 ? 0.0f : (v < 0 ? float.NaN : 1.5f);
        int r = 0;
        r += l switch { 0L => 1, -1L => 2, long.MinValue => 3, 2147483648L => 4, _ => 5 };
        r += u switch { 0UL => 10, ulong.MaxValue => 20, 1UL => 30, _ => 40 };
        r += b switch { 0 => 100, 255 => 200, 1 => 300, _ => 400 };
        r += c switch { '' => 1000, '\0' => 2000, '\u00FF' => 3000, _ => 4000 };
        r += q switch { true => 10000, false => 20000 };
        r += f switch { 0.0f => 100000, 1.5f => 200000, float.NaN => 300000, _ => 400000 };
        return r;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 @$"..." and $@"..." as a constant exception message (the throws are not reached)
public static partial class InterpolatedVerbatimThrowKernels
{
    private const string Tag = "tag";

    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        if (v == 777)
        {
            throw new InvalidOperationException(@$"bad {Tag}\path");
        }

        if (v == 778)
        {
            throw new InvalidOperationException($@"bad {Tag}\path");
        }

        return v + 1;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        if (v == 777)
        {
            throw new InvalidOperationException(@$"bad {Tag}\path");
        }

        o[t] = v + 1;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// The is-pattern forms that the analyzer accepts (null, not null, declaration on a nullable), decided per thread
public static partial class IsPatternBasicKernels
{
    [GpuDeviceFunction]
    public static int DevWith(int v, int[] src)
    {
        int? n = (v & 1) == 0 ? null : v;
        int[]? a = (v & 2) == 0 ? null : src;
        int r = 0;
        r += n is null ? 1 : 0;
        r += n is not null ? 2 : 0;
        r += a is null ? 4 : 0;
        r += a is not null ? 8 : 0;
        r += n is int m ? m * 128 : 0;
        return r;
    }

    public static int Dev(int v) => DevWith(v, [v]);

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int? n = (v & 1) == 0 ? null : v;
        int[]? a = (v & 2) == 0 ? null : i;
        int r = 0;
        r += n is null ? 1 : 0;
        r += n is not null ? 2 : 0;
        r += a is null ? 4 : 0;
        r += a is not null ? 8 : 0;
        r += n is int m ? m * 128 : 0;
        o[t] = r;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevWith(i[t], i);
    }
}

// C# 8 empty property pattern without a designation (x is {}, x is not {}) on Nullable<int> and an array
public static partial class IsPatternEmptyKernels
{
    [GpuDeviceFunction]
    public static int DevWith(int v, int[] src)
    {
        int? n = (v & 1) == 0 ? null : v;
        int[]? a = (v & 2) == 0 ? null : src;
        int r = 0;
        r += n is { } ? 1 : 0;
        r += n is not { } ? 2 : 0;
        r += a is { } ? 4 : 0;
        r += a is not { } ? 8 : 0;
        return r;
    }

    public static int Dev(int v) => DevWith(v, [v]);

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int? n = (v & 1) == 0 ? null : v;
        int[]? a = (v & 2) == 0 ? null : i;
        int r = 0;
        r += n is { } ? 1 : 0;
        r += n is not { } ? 2 : 0;
        r += a is { } ? 4 : 0;
        r += a is not { } ? 8 : 0;
        o[t] = r;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = DevWith(i[t], i);
    }
}
