using System;
using Kassyi.GSharp.Core;

namespace IrInvariantFormCases;

[Flags]
public enum Permission
{
    None = 0,
    Read = 1,
    Write = 2
}

public struct Number
{
    public int V;

    public static Number operator +(Number a, Number b) => new Number { V = a.V + b.V };

    public static Number operator checked +(Number a, Number b) => new Number { V = a.V + b.V + 1 };

    public static Number operator >>>(Number a, int n) => new Number { V = a.V >>> n };

    public static Number operator <<(Number a, Number b) => new Number { V = a.V << b.V };
}

// Forms the analyzer reports but the IR still builds: its invariants and its classification hold for them
public static class IrInvariantForms
{
    [GpuDeviceFunction]
    public static int Twice(int x) => x * 2;

    [GpuDeviceFunction]
    public static unsafe int AddressOfMethod(int v)
    {
        delegate*<int, int> fp = &Twice;
        return fp(v) + 1;
    }

    [GpuDeviceFunction]
    public static bool EnumHasFlag(Permission p) => p.HasFlag(Permission.Read);

    [GpuDeviceFunction]
    public static object BoxEnum(Permission p) => p;

    [GpuDeviceFunction]
    public static Permission UnboxEnum(object o) => (Permission)o;

    [GpuDeviceFunction]
    public static int MemberOfBinaryOperatorResult(int t)
    {
        var a = new Number { V = t - 16 };
        var n = new Number { V = 2 };
        return (a + n).V;
    }

    [GpuDeviceFunction]
    public static int MemberOfShiftOperatorResult(int t)
    {
        var a = new Number { V = t - 16 };
        var n = new Number { V = 2 };
        return (a >>> 3).V + (a << n).V;
    }

    [GpuDeviceFunction]
    public static int MemberOfCheckedOperatorResult(int t)
    {
        var a = new Number { V = t - 16 };
        var n = new Number { V = 2 };
        return checked(a + n).V;
    }

    [GpuDeviceFunction]
    public static int CompoundUserOperator(int t)
    {
        var a = new Number { V = t - 16 };
        var n = new Number { V = 2 };
        a += n;
        return a.V;
    }
}
