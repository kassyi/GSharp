using System;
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

    [GpuDeviceFunction]
    public static ref RefTargetInlineHolder SelectInlineHolder(RefTargetInlineHolder[] holders, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref holders[i];
    }

    [GpuDeviceFunction]
    public static ref RefTargetSetter GetSetter(RefTargetSetter[] setters, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref setters[i];
    }

    [GpuDeviceFunction]
    public static bool Pick(int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return true;
    }

    [GpuDeviceFunction]
    public static int ReduceRef(ref int target, int value)
    {
        Gpu.SyncThreads();
        target += value;
        return target;
    }

    [GpuDeviceFunction]
    public static int Apply(Func<int> body) => body();

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void TupleTargetKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        int other;
        // GSH0062: an element of a deconstruction target is selected before the value is evaluated
        (GetSlotInt(values, log, i), other) = (ReduceLog(log, i), 1);
        values[i] += other;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void InlineArrayTargetKernel(RefTargetInlineHolder[] holders, int[] log)
    {
        int j = ThreadIndex.X;
        // GSH0062: an element of an inline array that a call returns by reference
        SelectInlineHolder(holders, log, j).Buffer[0] = ReduceLog(log, j);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalTargetKernel(int[] values, int[] other, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: a ref conditional selects its variable before the value is evaluated
        (Pick(log, i) ? ref values[i] : ref other[i]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SetterTargetKernel(RefTargetSetter[] setters, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: the setter of a variable that a call selects by reference
        GetSetter(setters, log, i).Prop = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ArgumentAndTargetKernel(int[] values, RefTargetHolder[] holders, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062 once, at the by-reference argument; the target is not reported on top of it
        GetSlotInt(values, log, i) = ReduceRef(ref GetHolder(holders, log, i).X, 1);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void LambdaValueKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062 once, at the call in the lambda; the target is not reported on top of it
        GetSlotInt(values, log, i) = Apply(() => ReduceLog(log, i));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalBranchCallKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: a branch of the ref conditional is selected by a call
        (c ? ref GetSlotInt(values, log, i) : ref other[i]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalPlainBranchesKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // Not reported: the condition and the branch places read only variables that the value does not write
        (c ? ref values[i] : ref other[i]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalBothCallsKernel(int[] values, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: both branches are selected by a call
        (c ? ref GetSlotInt(values, log, i) : ref GetSlotInt(values, log, i)) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalIndexCallKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: the index of an element in a branch holds a call
        (c ? ref values[Pick(log, i) ? 0 : 1] : ref other[0]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalFalseBranchCallKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: only the false branch is selected by a call
        (c ? ref other[i] : ref GetSlotInt(values, log, i)) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalTrueBranchPropertyKernel(RefTargetCursor cursor, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: only the true branch is selected by a ref returning property
        (c ? ref cursor.Current : ref other[i]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalFalseBranchPropertyKernel(RefTargetCursor cursor, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: only the false branch is selected by a ref returning property
        (c ? ref other[i] : ref cursor.Current) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalMemoryConditionKernel(int[] values, int[] other, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: the condition reads memory that the value writes, and it is read again after the split
        (log[i] > 0 ? ref values[i] : ref other[i]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalWrittenLocalKernel(int[] values, int[] other, int[] log)
    {
        int i = ThreadIndex.X;
        bool c = true;
        // GSH0062: the value writes the local that the condition reads
        (c ? ref values[i] : ref other[i]) = (c = false) ? 0 : ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalBranchIndexMemoryKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: the index of a branch reads memory that the value writes
        (c ? ref values[log[i]] : ref other[0]) = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalInPlaceKernel(int[] values, int[] other, int[] log)
    {
        const bool useValues = true;
        int i = ThreadIndex.X;
        bool flag = i > 0;
        // Not reported: a constant, and a local and a by-value parameter that the value does not write
        (useValues ? ref values[i] : ref other[i]) = ReduceLog(log, i);
        (flag ? ref values[i] : ref other[i]) = ReduceLog(log, i);
        (i > 1 && flag ? ref values[i + 1] : ref other[i]) = ReduceLog(log, i);
    }

    [GpuDeviceFunction]
    public static RefTargetBox MakeBox(int[] values, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return new RefTargetBox(values.AsSpan(i, 1));
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefStructSetterKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        // GSH0062: the ref struct receiver of the setter is made before the value and the frame cannot keep it
        MakeBox(values, log, i).Prop = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefStructVariableSetterKernel(int[] values, int[] log)
    {
        int i = ThreadIndex.X;
        var box = new RefTargetBox(values.AsSpan(i, 1));
        // Not reported by GSH0062: the receiver is a variable (GSH0039 handles a ref struct variable)
        box.Prop = ReduceLog(log, i);
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefConditionalFalseBranchIndexMemoryKernel(int[] values, int[] other, int[] log, bool c)
    {
        int i = ThreadIndex.X;
        // GSH0062: the index of the false branch reads memory that the value writes
        (c ? ref values[i] : ref other[log[i]]) = ReduceLog(log, i);
    }
}

[System.Runtime.CompilerServices.InlineArray(4)]
public struct RefTargetInlineArray
{
    private int _element;
}

public struct RefTargetInlineHolder
{
    public RefTargetInlineArray Buffer;
}

public struct RefTargetSetter
{
    public int X;

    public int Prop
    {
        set => X = value;
    }
}

public readonly ref struct RefTargetBox
{
    private readonly Span<int> _s;

    public RefTargetBox(Span<int> s) => _s = s;

    public int Prop
    {
        set => _s[0] = value;
    }
}
