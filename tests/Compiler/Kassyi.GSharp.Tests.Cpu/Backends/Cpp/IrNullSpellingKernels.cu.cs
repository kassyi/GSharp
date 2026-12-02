// ReSharper disable All
#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

public delegate int IrNullByRefFn(ref int total, out int doubled, in int step);

/// <summary>
/// The seven forms of null that the IR route spells by their type (a delegate, a nullable, an interface, an array),
/// in device functions that hold nothing else, so that a build that asks for the IR route writes them from the IR.
/// </summary>
[SkipSnapshotConsistency("Covered by IrNullSpellingTests; runs the native build of null forms")]
public static partial class IrNullSpellingKernels
{
    [GpuDeviceFunction]
    public static int? NullableInt()
    {
        int? value = (int?)null;
        return value;
    }

    [GpuDeviceFunction]
    public static double? NullableDouble()
    {
        double? value = (double?)null;
        return value;
    }

    [GpuDeviceFunction]
    public static void NullReferenceTypes()
    {
        Comparison<int>? comparison = default(Comparison<int>);
        IrNullByRefFn? byRef = (IrNullByRefFn?)null;
    }

    [GpuDeviceFunction]
    public static void NullArrays()
    {
        int[] literal = default;
        int[]? expression = default(int[]);
    }

    [GpuKernel]
    public static void NullSpellingKernel(int[] flags)
    {
        flags[0] = NullableInt().HasValue ? 1 : 0;
        flags[1] = NullableDouble().HasValue ? 1 : 0;
        NullReferenceTypes();
        NullArrays();
        int[]? missing = default(int[]);
        flags[2] = missing == null ? 1 : 0;
        flags[3] = 1;
    }
}
