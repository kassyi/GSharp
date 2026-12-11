#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace IrTrapCases;

public static class Traps
{
    public static void DivideByAny(int a, int b) { var result = a / b; }
    public static void DivideByPositive(int a) { var result = a / BlockDimension.X; }
    public static void CheckedAdd(int a, int b) { var result = checked(a + b); }
    public static void ElementRead(int[] data, int i) { var result = data[i]; }
    public static void LengthRead(int[] data) { var result = data.Length; }
    public static void UnwrapNullable(int? n) { var result = (int)n; }
    public static void NullableValue(int? n) { var result = n.Value; }
    public static void ElementAtNullableValue(int[] data, int? n) { var result = data[n.Value]; }
    public static unsafe void PointerRead(int* p) { var result = *p; }
    public static unsafe void PointerElementRead(int* p, int i) { var result = p[i]; }
    public static void SharedMemoryElementRead(SharedMemory<int> s, int i) { var result = s[i]; }
    public static unsafe void PointerAtElement(int* p, int[] data) { var result = p[data[0]]; }
    public static void SharedMemoryAtElement(SharedMemory<int> s, int[] data) { var result = s[data[0]]; }
    public static void FloatMath(float x) { var result = MathF.Sqrt(x); }
    public static void IsNullTest(int[] data) { var result = data is null; }
    public static void QuietCall(int x) { var result = Quiet(x); }
    public static void ThrowingCall(int a, int b) { var result = Divide(a, b); }
    public static void ArrayArgumentCall(int[] data) { var result = IgnoresArray(data); }
    public static void ElementStore(int[] data, int i, int v) { data[i] = v; }
    public static void ElementStoreAtULong(int[] data, ulong i, int v) { data[i] = v; }
    public static void ThrowingUserConversion(ThrowingWrap t) { int result = t; }

    // A call is a check only when its callee may throw (DeviceFunctionTraps), or the call checks an array argument
    [GpuDeviceFunction]
    public static int Quiet(int x) => x * 2;

    [GpuDeviceFunction]
    public static int Divide(int a, int b) => a / b;

    [GpuDeviceFunction]
    public static int IgnoresArray(int[] data) => 0;

    public static void TakesArray(int[] data) { }
    public static void TakesNullableArray(int[]? data) { }
    public static void PassesNew() { int[] a = new int[4]; TakesArray(a); }
}

public struct ThrowingWrap
{
    public int V;

    public static implicit operator int(ThrowingWrap t) => 10 / t.V;
}
