#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// GSH0127 on the CPU state machine: a variable that the state machine keeps in its frame cannot be copied into the closure
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureStateMachineKernels
{
    // Reported unless both CPU paths run the kernel on stacks: the lambda is kept across a barrier in the loop, so its
    // delegate and its captured variable are in the frame
    [GpuKernel]
    public static void BarrierInLoopKernel(int[] src, int[] output)
    {
        int t = ThreadIndex.X;
        Func<int> k = () => 0;
        foreach (int e in src)
        {
            int j = e + t;
            k = () => j;
            Gpu.SyncThreads();
        }

        output[t] = k();
    }

    // Not reported: the loop has no barrier, and the delegate is read before the barrier that follows it
    [GpuKernel]
    public static void BarrierAfterLoopKernel(int[] src, int[] output)
    {
        int t = ThreadIndex.X;
        Func<int> k = () => 0;
        foreach (int e in src)
        {
            int j = e + t;
            k = () => j;
        }

        int result = k();
        Gpu.SyncThreads();
        output[t] = result;
    }
}
