#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A <see cref="ValueTuple"/> kernel argument carries its elements on every path as C# does: the element names, the
/// elements past the seventh (in <c>Rest</c>), a tuple whose CLR layout reorders the elements, arrays of tuples, a
/// <c>ref</c> tuple written back, tuples inside a struct and a tuple passed to a device function. The oracle is C#:
/// each expectation is what the kernel's body computes.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class TupleArgumentDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Tuple_UnnamedAndNamedPair_ReadsBothElements()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var unnamed = new int[2];
            var named = new int[2];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchTupleKernel((7, -3), unnamed, blockDimX: 1));
            path.Run(() => TupleArgumentDifferentialKernels.LaunchNamedTupleKernel((A: 7, B: -3), named, blockDimX: 1));
            Assert.Equal([7, -3], unnamed);
            Assert.Equal([7, -3], named);
        }
    }

    // The CLR places Large first and Small last ((byte, long, short) is LayoutKind.Auto): the device reads the elements
    // in their declaration order, so a copy of the host bytes would read them shifted
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Reordered_AutoLayoutTuple_ReadsEachElement()
    {
        var probe = (Small: (byte)1, Large: 2L, Middle: (short)3);
        Assert.True(Unsafe.ByteOffset(ref Unsafe.As<(byte, long, short), byte>(ref probe),
                ref Unsafe.As<byte, byte>(ref probe.Small)) != 0,
            "the CLR keeps the declaration order of this tuple, so the case shows nothing");
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new long[3];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchReorderedKernel(((byte)200, -5_000_000_000L, (short)-7),
                o, blockDimX: 1));
            Assert.Equal([200L, -5_000_000_000L, -7L], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Nine_ElementsInRest_ReadsItem8AndItem9()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new int[4];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchNineKernel((1, 2, 3, 4, 5, 6, 7, 8, 9), o,
                blockDimX: 1));
            Assert.Equal([1, 7, 8, 9], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Array_TupleElements_WrittenBackInPlace()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            (int Key, long Value)[] a = [(1, 10L), (2, 20L), (3, 1L << 40)];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchArrayKernel(a, blockDimX: 4));
            Assert.Equal([(-1, 21L), (-2, 42L), (-3, (1L << 41) + 3)], a);
        }
    }

    // The kernel combines X and Y asymmetrically and reads X after writing it, so each element must travel in its
    // own place both ways
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Ref_TupleWrittenByTheKernel_CallerGetsTheWrites()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            (int X, int Y) p = (4, 5);
            path.Run(() => TupleArgumentDifferentialKernels.LaunchRefKernel(ref p, blockDimX: 2));
            // Swapped elements give (54, -50) on the way in and (-40, 45) on the way back, a stale X gives Y = 1
            Assert.Equal((45, -40), p);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Vector_TupleWithAVector3_ReadsEachComponent()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new float[4];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchVectorKernel((3, new Vector3(1.5f, -2f, 4f)), o,
                blockDimX: 1));
            Assert.Equal([3f, 1.5f, -2f, 4f], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayElement_TupleHoldingAnArray_WritesTheCallersArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 2, 3];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchArrayElementKernel((3, items), blockDimX: 4));
            Assert.Equal([3, 6, 9], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Holder_StructWithATupleField_ReadsTheTuple()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new long[3];
            var holder = new TupleHolder { T = (A: -4, B: 1L << 35), Tag = 11 };
            path.Run(() => TupleArgumentDifferentialKernels.LaunchHolderKernel(holder, o, blockDimX: 1));
            Assert.Equal([-4L, 1L << 35, 11L], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DeviceFunction_TuplePassedOn_ReadsTheNamedElements()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new int[1];
            path.Run(() => TupleArgumentDifferentialKernels.LaunchDeviceFunctionKernel((A: 10, B: 3), o, blockDimX: 1));
            Assert.Equal(7, o[0]);
        }
    }
}
