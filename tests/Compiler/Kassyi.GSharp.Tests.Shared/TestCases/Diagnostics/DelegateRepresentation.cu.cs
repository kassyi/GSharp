using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// GSH0003: an array of delegates, a delegate that is reassigned or merged from closures, a
// delegate local without an initial value, a ref delegate parameter
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuDeviceFunction]
    private static int Negate(int x) => -x;

    [GpuDeviceFunction]
    private static void SetTo(ref Func<int, int> target) => target = Negate;

    [GpuKernel]
    public static void ArrayOfDelegatesKernel(int[] dst)
    {
        Func<int, int>[] table = new Func<int, int>[2];
        dst[0] = table.Length;
    }

    [GpuKernel]
    public static void ReassignedDelegateKernel(int[] dst, int k)
    {
        Func<int, int> closure = x => x + k;
        closure = x => x - k;
        Func<int, int> group = Square;
        group = Negate;
        Func<int, int> merged = k > 0 ? Square : Negate;
        Func<int, int> mixed = k > 0 ? (x => x) : (x => -x);
        Func<int, int> coalesced = group ?? Square;
        Func<int, int> noInitialValue;
        noInitialValue = Square;
        dst[0] = closure(1) + group(2) + merged(3) + mixed(4) + coalesced(5) + noInitialValue(6);
    }

    [GpuKernel]
    public static void ReferenceToDelegateKernel(int[] dst)
    {
        Func<int, int> f = Square;
        SetTo(ref f);
        dst[0] = f(2);
    }
}
