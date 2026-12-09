#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace IrCppCases;

public delegate int IrNullFn(int value);

public struct IrPair
{
    public int First;
    public int Second;
}

public static partial class IrCppDeviceFunctions
{
    [GpuDeviceFunction] public static void Empty(bool flag) { }
    [GpuDeviceFunction] public static void Declarations(bool flag) { int x = 3; bool b = flag; int y = x; }
    [GpuDeviceFunction] public static int ReturnsConstant(bool flag) { return 7; }
    [GpuDeviceFunction] public static int ReturnsLocal(bool flag) { int x = 3; return x; }
    [GpuDeviceFunction] public static int ExpressionBody(int v) => v;
    [GpuDeviceFunction] public static void IfElse(bool flag) { if (flag) { int y = 1; } else { int z = 2; } }
    [GpuDeviceFunction] public static void IfWithoutBraces(bool flag) { if (flag) return; int y = 1; }
    [GpuDeviceFunction] public static void EarlyReturn(bool flag) { if (flag) { return; } int y = 1; }
    [GpuDeviceFunction] public static void WhileFlag(bool flag) { while (flag) { int y = 1; } }
    [GpuDeviceFunction] public static void NestedBlock(bool flag) { { int y = 1; } int z = 2; }
    [GpuDeviceFunction] public static void MultiDeclarator(bool flag) { int a = 1, b = a; int c = b; }

    // Sibling blocks declare the same names: the writer puts them into one C++ scope, so the plan of names must tell
    // them apart
    [GpuDeviceFunction]
    public static void SiblingBlocks(bool flag) { { int y = 1; int z = y; } { int y = 2; int z = y; } }

    [GpuDeviceFunction]
    public static void ConstantForms(bool flag)
    {
        char c = '_'; int n = 1_000; bool t = true; long l = 5L; float f = 1.5f;
    }

    [GpuDeviceFunction] public static void VarDeclaration(bool flag) { var x = 3; var b = flag; }
    [GpuDeviceFunction] public static void NullArray(bool flag) { int[]? a = null; }

    // A struct local is spelled from a parameter: a default or a creation has no row of the writer yet
    [GpuDeviceFunction] public static void StructLocal(IrPair pair) { IrPair copy = pair; var again = copy; }

    // The IR holds null, default and default(T) as one constant that the writer spells by its type: the syntax route
    // spells each by the shape of the syntax, so this method differs from it in these locals only
    [GpuDeviceFunction]
    public static void NullForms(bool flag)
    {
        Comparison<int>? a = default(Comparison<int>);
        IrNullFn? b = (IrNullFn?)null;
        int? c = (int?)null;
        double? d = (double?)null;
        IComparer<int>? e = (IComparer<int>?)null;
        int[]? f = (int[]?)null;
        int[]? g = default(int[]);
    }

    // Operators, conversions and the places of the checks, without a split and without an assignment statement
    [GpuDeviceFunction]
    public static int Arithmetic(int x, int y, uint u, long l, float f, bool flag)
    {
        int a = x + y * 2; long b = u + x; float c = f % 2.5f; int d = -x; int e = ~y;
        bool g = !(x < y) && (u >= 3u) || flag; uint s = u << y; int w = x >> 33;
        int h = a + d - e; long k = b + l; bool m = g ^ flag;
        return h;
    }

    [GpuDeviceFunction]
    public static int Division(int x, int y, long p)
    {
        int q = x / y; long r = p % x; int ok = x / 7; int v = (x / y) / (y / x); int z = q + ok + v;
        return z;
    }

    [GpuDeviceFunction]
    public static int Conversions(int x, float f, double dd, bool flag)
    {
        int i = (int)f; byte n = (byte)x; long m = (long)x; float o = (float)x; double p = x; int j = (int)dd;
        int c = flag ? x : i; long mixed = flag ? (uint)x : x;
        int z = i + n; return z;
    }

    // Each initializer is a value C# folds: nothing below it is written
    [GpuDeviceFunction] public static bool FoldedStringComparison() { bool same = "a" == "a"; return same; }
    [GpuDeviceFunction] public static int FoldedShiftCast() { int wrapped = (int)(3L << 65); return wrapped; }
    [GpuDeviceFunction] public static float FoldedFloatCast() { float infinity = (float)(1.0 / 0.0); return infinity; }

    [GpuDeviceFunction]
    public static uint UnsignedShifts(int x, uint u, int y)
    {
        int a = x >>> y; int b = x >>> 3; uint c = u >>> y; uint d = u >>> 40; uint e = u << (x | y);
        return c + d + e + (uint)(a + b);
    }

    [GpuDeviceFunction] public static int RefParameterRead(ref int r, int x) { int t = r + x; int w = r; return t + w; }
    [GpuDeviceFunction] public static void WhileCondition(int n, bool flag) { while (n > 3 && flag) { } }

    // A recursive device function that reaches a barrier (GSH0061) is a plain device function of the emission plan,
    // since a frame of no static size cannot be a state machine; its barrier keeps it off the IR route
    [GpuDeviceFunction]
    public static void RecursiveBarrier(int depth)
    {
        if (depth <= 0) return;
        Gpu.SyncThreads();
        RecursiveBarrier(depth - 1);
    }
}
