using System;
using Kassyi.GSharp.Core;

namespace ManagedRaceWaitingValueGeneratorCases;

public struct Cell
{
    public int Value;
}

public struct WaitingBox
{
    public int V;

    public WaitingBox(int v)
    {
        Gpu.SyncThreads();
        V = v;
    }

    public int Waited
    {
        get
        {
            Gpu.SyncThreads();
            return V;
        }
    }

    public static WaitingBox operator +(WaitingBox left, WaitingBox right)
    {
        Gpu.SyncThreads();
        return new WaitingBox { V = left.V + right.V };
    }
}

[SkipSnapshotConsistency("Input for ManagedRaceRangeGeneratorTests")]
public static partial class WaitingValueKernels
{
    // Writes whose value waits for the other threads but that the assignment form does not cover: the compound
    // assignment of a field and of an element, the deconstruction and the out parameter are marked as not checked; the
    // simple assignments of a call that waits and the ones whose value does not wait are not
    [GpuKernel]
    public static void MarksKernel(Span<Cell> cells, Span<int> s, out int x, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value += WaitFor(1);
        s[t] += WaitFor(1);
        (cells[t].Value, s[t]) = (WaitFor(1), 2);
        x = WaitFor(1);
        cells[t].Value = WaitFor(1);
        cells[t].Value = 5;
        s[t] += 3;
        a[t] = WaitFor(2);
    }

    // The wait is behind an operator, a constructor and a property getter of the user's code, where the syntax of the
    // value shows no call (the barrier at the end puts the kernel in the stack form)
    [GpuKernel]
    public static void ImplicitMarksKernel(Span<Cell> cells, WaitingBox box, int[] a)
    {
        int t = ThreadIndex.X;
        cells[t].Value = (box + box).V;
        cells[t].Value = new WaitingBox(t).V;
        cells[t].Value = box.Waited;
        a[t] = 1;
        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    private static int WaitFor(int value)
    {
        Gpu.SyncThreads();
        return value;
    }
}
