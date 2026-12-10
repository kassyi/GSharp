#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace IrManagedCases;

public static partial class IrManagedDeviceFunctions
{
    [GpuDeviceFunction] public static int ManagedReturnParameter(int x) { return x; }
    [GpuDeviceFunction] public static int ManagedReturnLiteral() { return 1; }
    [GpuDeviceFunction] public static int ManagedReturnKeywordParameter(int @class) { return @class; }
    [GpuDeviceFunction] public static void ManagedReturnNothing() { return; }
    [GpuDeviceFunction] public static int ManagedReturnParenthesized(int x) { return ((x)); }
    [GpuDeviceFunction] public static int ManagedReturnRefParameter(ref int r) { return r; }
    [GpuDeviceFunction] public static int ManagedReturnInNestedBlock(int x) { { return x; } }
    [GpuDeviceFunction] public static int ManagedReturnLocal(int x) { int y = x; return y; }
    [GpuDeviceFunction] public static int ManagedReturnVerbatimParameter(int @x) { return @x; }
    [GpuDeviceFunction] public static int ManagedReturnContextualKeywordParameter(int var) { return var; }
    [GpuDeviceFunction] public static int ManagedReturnKeywordLocal(int x) { int @int = x; return @int; }
    [GpuDeviceFunction] public static int ManagedExpressionBodied(int x) => x;
    [GpuDeviceFunction] public static int ManagedDivideParameters(int x, int y) { return x / y; }
    [GpuDeviceFunction] public static int ManagedRemainderParameters(int x, int y) { return x % y; }
    [GpuDeviceFunction] public static int ManagedDivideParenthesized(int x, int y) { return ((x) / y); }
    [GpuDeviceFunction] public static int ManagedDivideVerbatimParameter(int @x, int y) { return @x / y; }
    [GpuDeviceFunction] public static int ManagedDivideKeywordParameter(int @class, int y) { return @class / y; }
    [GpuDeviceFunction] public static int ManagedDivideExpressionBodied(int x, int y) => x / y;
    [GpuDeviceFunction] public static int ManagedDivideLocal(int x, int y) { int q = x / y; return q; }
    [GpuDeviceFunction] public static uint ManagedDivideUnsigned(uint x, uint y) { return x / y; }
}
