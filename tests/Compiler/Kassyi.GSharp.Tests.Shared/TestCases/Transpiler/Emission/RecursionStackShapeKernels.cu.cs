#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

public struct RecursionShapeDisposable : IDisposable
{
    public int[] Counts;

    public void Dispose() => Counts[0] = Counts[0] + 1;
}

public partial struct RecursionShapeWalker
{
    public int Step;

    [GpuDeviceFunction]
    public int Walk(int n) => n == 0 ? 0 : Step + Walk(n - 1);

    [GpuDeviceFunction]
    public int Once(int n) => n + Step;
}

public partial struct RecursionShapePrimary(int n)
{
    public int Value = n == 0 ? 0 : 1 + new RecursionShapePrimary(n - 1).Value;
}

// Which functions start with the stack check (__gsharp_ensure_stack): the ones that can call themselves
[SkipSnapshotConsistency("Stack checks checked by EmissionShapeTests")]
public static partial class RecursionStackShapeKernels
{
    [GpuDeviceFunction]
    public static int Direct(int n) => n == 0 ? 0 : 1 + Direct(n - 1);

    [GpuDeviceFunction]
    public static int PingA(int n) => n == 0 ? 0 : PingB(n - 1);

    [GpuDeviceFunction]
    public static int PingB(int n) => n == 0 ? 1 : PingA(n - 1);

    // Calls a function of a cycle without being in it
    [GpuDeviceFunction]
    public static int Entry(int n) => Direct(n);

    [GpuDeviceFunction]
    public static int Plain(int n) => n * 2;

    [GpuDeviceFunction]
    public static int Guarded(int n, int[] counts)
    {
        using (var guard = new RecursionShapeDisposable { Counts = counts })
        {
            return n == 0 ? 0 : 1 + Guarded(n - 1, counts);
        }
    }

    [GpuKernel]
    public static void ShapeKernel(int[] values, int[] counts, int[] o)
    {
        int Down(int k) => k == 0 ? 0 : 1 + Down(k - 1);
        int Twice(int k) => k * 2;

        // A recursive local function with a using keeps the exception in its catch
        int Guard(int k)
        {
            using (var guard = new RecursionShapeDisposable { Counts = counts })
            {
                return k == 0 ? 0 : 1 + Guard(k - 1);
            }
        }

        var walker = new RecursionShapeWalker { Step = 2 };
        o[0] = Direct(values[0]) + PingA(values[0]) + Entry(values[0]) + Plain(values[0]);
        o[1] = Guarded(values[0], counts) + Down(values[0]) + Twice(values[0]);
        o[2] = walker.Walk(values[0]) + walker.Once(values[0]) + new RecursionShapePrimary(values[0]).Value +
               Guard(values[0]);
    }
}
