using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// The CPU state machine moves a local that lives across a barrier into a context struct, and flattens a switch with a
// barrier in a section into labels. Two forms have no translation there yet: a constant-size local array in the
// context struct, and a switch on a Nullable value. Both are reported as GSH0003 naming the form; the CUDA dialect and
// the Stack barrier model translate them.
[SkipSnapshotConsistency("Diagnostics case")]
public static partial class StateMachineBarrierFormsKernels
{
    [GpuKernel]
    public static void TupleArrayAcrossBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        var arr = new (int, int)[3];
        arr[0].Item1 = tid;
        Gpu.SyncThreads();
        o[tid] = arr[0].Item1;
    }

    [GpuKernel]
    public static void IntArrayAcrossBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        int[] arr = new int[3];
        arr[0] = tid;
        Gpu.SyncThreads();
        o[tid] = arr[0];
    }

    // Declared after the last barrier: a local of one state, written as a stack array
    [GpuKernel]
    public static void ArrayAfterTheBarrier(int[] o)
    {
        int tid = ThreadIndex.X;
        Gpu.SyncThreads();
        int[] arr = new int[3];
        arr[0] = tid;
        o[tid] = arr[0];
    }

    [GpuKernel]
    public static void NullableSwitchAcrossBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        int? value = a[tid] > 0 ? a[tid] : null;
        switch (value)
        {
            case 1:
                Gpu.SyncThreads();
                o[tid] = 10;
                break;
            case null:
                o[tid] = -1;
                break;
            default:
                o[tid] = 0;
                break;
        }
    }

    // A switch on a plain int with the same barrier is flattened
    [GpuKernel]
    public static void IntSwitchAcrossBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        switch (a[tid])
        {
            case 1:
                Gpu.SyncThreads();
                o[tid] = 10;
                break;
            default:
                o[tid] = 0;
                break;
        }
    }

    // A Nullable switch without a barrier is not flattened and is translated
    [GpuKernel]
    public static void NullableSwitchWithoutBarrier(int[] a, int[] o)
    {
        int tid = ThreadIndex.X;
        int? value = a[tid] > 0 ? a[tid] : null;
        switch (value)
        {
            case 1:
                o[tid] = 10;
                break;
            case null:
                o[tid] = -1;
                break;
        }

        Gpu.SyncThreads();
    }
}
