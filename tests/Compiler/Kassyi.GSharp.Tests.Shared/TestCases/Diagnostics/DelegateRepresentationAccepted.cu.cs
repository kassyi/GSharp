using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// No diagnostic: delegates as the device represents them
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class DelegateRepresentationAcceptedKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuDeviceFunction]
    private static int Negate(int x) => -x;

    [GpuDeviceFunction]
    private static int Apply(Func<int, int> f, int v) => f(v);

    [GpuDeviceFunction]
    private static int Twice(this int x) => x * 2;

    // A variable whose first value is a choice of static methods takes another static method (all are function pointers),
    // also an extension method that is named through its class
    [GpuKernel]
    public static void StaticMethodValuesKernel(int[] dst, int k)
    {
        Func<int, int> picked = k > 0 ? Square : Negate;
        picked = Negate;
        picked = k > 1 ? Negate : k > 2 ? Square : Negate;
        picked = k switch { 0 => Square, _ => Negate };
        Func<int, int> extension = DelegateRepresentationAcceptedKernels.Twice;
        extension = Square;
        dst[0] = picked(1) + extension(2);
    }

    [GpuKernel]
    public static void AcceptedKernel(int[] dst, int k)
    {
        Func<int, int> closure = x => x + k;
        Func<int, int> group = Square;
        group = Negate;
        Func<int, int> merged = k > 0 ? Square : Negate;
        Func<int, int> created = new Func<int, int>(Square);
        Func<int, int> casted = (Func<int, int>)Negate;
        Func<int, int> pointer = Square;
        pointer = (Func<int, int>)Negate;
        Func<int, int> nothing = null;
        Action<int> counter = v => dst[0] += v;
        dst[0] = Apply(closure, 1) + Apply(group, 2) + Apply(merged, 3) + created(4) + casted(5) + pointer(6) +
                 (nothing == null ? 1 : 0);
        counter(1);
    }
}
