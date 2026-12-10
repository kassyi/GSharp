using System;
using Kassyi.GSharp.Core;
using ClassDelegate = System.Func<Kassyi.GSharp.Tests.TestCases.Diagnostics.NeighbourFormsClass, int>;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public class NeighbourFormsClass
{
}

public delegate int DelegateOnNeighbourClass(NeighbourFormsClass value);

// GSH0003 forms next to the reported ones: the declaration of a for statement, a span of delegates as a parameter, the
// Invoke method group of a closure returned from a lambda, a delegate type with a class named by an alias or by its own
// name outside a declaration; and a copy of an outer closure returned from a lambda, which is not reported
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationNeighbourFormsKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuDeviceFunction]
    private static int Count(Span<Func<int, int>> functions) => functions.Length;

    [GpuDeviceFunction]
    private static int CountReadOnly(ReadOnlySpan<Func<int, int>> functions) => functions.Length;

    [GpuKernel]
    public static void ForDeclarationKernel(int[] dst)
    {
        for (Func<int, int> f; ; )
        {
            f = Square;
            dst[0] = f(3);
            break;
        }

        for (Func<int, int> g = Square; dst[1] < 1; g = Square)
        {
            dst[1] = g(1) + Count(default) + CountReadOnly(default);
        }
    }

    [GpuKernel]
    public static void ClosureReturnedKernel(int[] dst, int offset)
    {
        Func<int, Func<int, int>> viaInvoke = k => ((Func<int, int>)(x => x + k)).Invoke;
        Func<int, Func<int, int>> viaLocalInvoke = k => { Func<int, int> inner = x => x + k; return inner.Invoke; };
        Func<int, int> existing = x => x + offset;
        Func<int, Func<int, int>> copy = k => { var held = existing; return held; };
        Func<int, Func<int, int>> copyOfInvoke = k => { Func<int, int> held = existing.Invoke; return held; };
        dst[0] = viaInvoke(1)(2) + viaLocalInvoke(1)(2) + copy(1)(2) + copyOfInvoke(1)(2);
    }

    [GpuKernel]
    public static void NamedDelegateTypeKernel(int[] dst)
    {
        dst[0] = ((ClassDelegate)(x => 1))(null);
        dst[1] = ((DelegateOnNeighbourClass)(x => 2))(null);
        dst[2] = ((Diagnostics.DelegateOnNeighbourClass)(x => 3))(null);
        dst[3] = default(ClassDelegate) == null ? 1 : 0;
        ClassDelegate declared = x => 4;
        dst[4] = declared(null);
    }
}
