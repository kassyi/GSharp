// ReSharper disable All
#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

public delegate int IrNullByRefFn(ref int total, out int doubled, in int step);

/// <summary>
/// The forms of null that the IR route spells by their type, in device functions that hold nothing else, so that a
/// build that asks for the IR route writes them from the IR: a delegate (<c>default(T)</c> and a cast of
/// <c>null</c>), two nullables (a cast of <c>null</c>) and an array (<c>default(T)</c> and a cast of <c>null</c>).
/// An interface is not among them: the native build of the syntax route does not declare the C++ type of one.
/// </summary>
/// <remarks>
/// A value can be returned only from a device function that returns an unmanaged type, so only the nullables are
/// observed through the device functions. The locals of a delegate and of an array cannot be tested for null in a
/// function the IR route writes (the comparison and the assignment of a flag have no row of the writer yet), so the
/// kernel tests the same forms itself, by the syntax route.
/// </remarks>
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
    public static void NullDelegates()
    {
        Comparison<int>? comparison = default(Comparison<int>);
        IrNullByRefFn? byRef = (IrNullByRefFn?)null;
    }

    [GpuDeviceFunction]
    public static void NullArrays()
    {
        int[]? expression = default(int[]);
        int[]? cast = (int[]?)null;
    }

    [GpuKernel]
    public static void NullSpellingKernel(int[] flags)
    {
        flags[0] = NullableInt().HasValue ? 1 : 0;
        flags[1] = NullableDouble().HasValue ? 1 : 0;
        NullDelegates();
        NullArrays();
        Comparison<int>? defaultDelegate = default(Comparison<int>);
        IrNullByRefFn? castDelegate = (IrNullByRefFn?)null;
        int[]? defaultArray = default(int[]);
        int[]? castArray = (int[]?)null;
        flags[2] = defaultDelegate == null ? 1 : 0;
        flags[3] = castDelegate == null ? 1 : 0;
        flags[4] = defaultArray == null ? 1 : 0;
        flags[5] = castArray == null ? 1 : 0;
        flags[6] = 1;
    }
}
