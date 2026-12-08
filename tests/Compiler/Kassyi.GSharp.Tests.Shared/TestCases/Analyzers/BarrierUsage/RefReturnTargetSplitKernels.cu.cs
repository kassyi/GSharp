using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct RefTargetHolder
{
    public int X;
}

public struct RefTargetCursor
{
    public int[] Data;
    public int Index;

    public ref int Current => ref Data[Index];

    public ref int this[int offset] => ref Data[Index + offset];
}

public static partial class RefReturnTargetSplitKernels
{
    [GpuDeviceFunction]
    public static ref bool GetSlot(bool[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static ref int GetSlotInt(int[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref values[i];
    }

    [GpuDeviceFunction]
    public static ref RefTargetHolder GetHolder(RefTargetHolder[] holders, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref holders[i];
    }

    [GpuDeviceFunction]
    public static bool Left(int[] log, int i)
    {
        log[i] = log[i] * 10 + 2;
        return true;
    }

    [GpuDeviceFunction]
    public static bool Right(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 3;
        return true;
    }

    [GpuDeviceFunction]
    public static int ReduceLog(int[] log, int i)
    {
        Gpu.SyncThreads();
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    [GpuDeviceFunction]
    public static int Plain(int[] log, int i)
    {
        log[i] = log[i] * 10 + 2;
        return 7;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CallTargetKernel(bool[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: C# selects the slot before it evaluates the right side, which holds a split
        GetSlot(values, log, i) = Left(log, i) && Right(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void FieldOfCallTargetKernel(RefTargetHolder[] holders, int[] log)
    {
        int t = ThreadIndex.X;
        // GSH0062: a field of the variable that a call selects
        GetHolder(holders, log, t).X = ReduceLog(log, t);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void CompoundCallTargetKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: a compound assignment reads and writes the variable that the call selects
        GetSlotInt(values, log, i) += ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void PropertyTargetKernel(int[] data, int[] log)
    {
        int i = ThreadIndex.X;
        RefTargetCursor cursor = default;
        cursor.Data = data;
        cursor.Index = i;
        // GSH0062: a property and an indexer that return by reference select the variable before the right side
        cursor.Current = ReduceLog(log, i);
        cursor[1] += ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ParenthesizedTargetKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: parentheses do not change what the target is
        (GetSlotInt(values, log, i)) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ShuffleValueKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062 on the CPU dialects: a warp shuffle splits the state machine too
        GetSlotInt(values, log, i) = Warp.ShuffleSync(0xFFFFFFFFu, i, 0);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void AllowedTargetsKernel(int[] values, RefTargetHolder[] holders, int[] log)
    {
        int i = ThreadIndex.X;
        // An array element, a field of one and a local are variables that the lowering keeps
        values[i] = ReduceLog(log, i);
        holders[i].X = ReduceLog(log, i);
        int local = 0;
        local += ReduceLog(log, i);
        RefTargetCursor cursor = default;
        cursor.Index = ReduceLog(log, i);
        // A call that selects the target is fine while the right side holds no split
        GetSlotInt(values, log, i) = 5;
        GetSlotInt(values, log, i) += Plain(log, i);
        GetHolder(holders, log, i).X = Plain(log, i);
        values[i] += local;
    }
}
