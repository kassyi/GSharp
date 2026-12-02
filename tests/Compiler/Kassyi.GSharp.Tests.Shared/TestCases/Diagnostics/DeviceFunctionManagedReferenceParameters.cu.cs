#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public sealed class ManagedBox
{
    public int Value;
}

public interface IManagedShape
{
    int Area();
}

public struct PlainValue
{
    public int Value;
}

// GSH0112: a device function parameter that holds a reference to a managed object; no diagnostic for the delegate, the
// array, the user struct, and GSH0003 alone for object
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DeviceFunctionManagedReferenceKernels
{
    [GpuDeviceFunction]
    public static int TakeEnumerable(IEnumerable<int> values) => 1;

    [GpuDeviceFunction]
    public static int TakeClass(ManagedBox box) => 1;

    [GpuDeviceFunction]
    public static int TakeInterface(IManagedShape shape) => 1;

    [GpuDeviceFunction]
    public static int TakeInterfaceArray(IManagedShape[] shapes) => 1;

    [GpuDeviceFunction]
    public static int TakeTuple((int, ManagedBox) pair) => 1;

    [GpuDeviceFunction]
    public static int TakeNullableClass(ManagedBox? box) => 1;

    [GpuDeviceFunction]
    public static int TakeDelegate(Func<int, int> f) => 1;

    [GpuDeviceFunction]
    public static int TakeArray(int[] a) => 1;

    [GpuDeviceFunction]
    public static int TakeStruct(PlainValue v) => v.Value;

    [GpuDeviceFunction]
    public static int TakeObject(object o) => 1;

    [GpuKernel]
    public static void CallKernel(int[] output)
    {
        output[0] = TakeStruct(default);
    }
}
