using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers.BarrierUsage;

public struct AliasMixedSlots
{
    public int[] Other;

    public int[] Mixed { get => Other; set => field = value; }
}

public interface IAliasRepoint
{
    void Repoint();
}

public struct AliasRepointPair : IAliasRepoint
{
    public int[] First;
    public int[] Second;

    public void Repoint()
    {
        First = Second;
    }
}

public struct AliasSetterPair
{
    public int[] First;
    public int[] Second;

    public int Repoint
    {
        set => First = Second;
    }
}

public struct AliasKeyedSetterPair
{
    public int[] First;
    public int[] Second;

    public int[] Data { get => field; set => Second = value; }
}

public struct AliasParenthesizedSlots
{
    public int[] Other;

    public int[] Data { get => (field); set; }
}

public struct AliasOperatorPair
{
    public int[] First;
    public int[] Second;

    public static AliasOperatorPair operator +(AliasOperatorPair left, AliasOperatorPair right) =>
        new() { First = left.Second, Second = right.Second };
}

public struct AliasSwapPair
{
    public int[] First;
    public int[] Second;

    public readonly AliasSwapPair Swapped => new() { First = Second, Second = First };
}

// A callee whose summary keeps each field apart must leave the memory of every field written when a member it calls
// (a property accessor, an interface member, a user-defined operator) may make a field refer to the memory of
// another field: the caller reads that other field
public static partial class MemoryUniformityAliasMemberKernels
{
    // The caller reads a property whose getter returns the field the callee writes
    [GpuDeviceFunction]
    public static void FillOther(AliasMixedSlots slots)
    {
        slots.Other[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void GetterOfOtherFieldKernel(AliasMixedSlots slots)
    {
        Gpu.SyncThreads();
        FillOther(slots);
        if (slots.Mixed[0] > 0)
        {
            Gpu.SyncThreads(); // Getter of other field
        }

        Gpu.SyncThreads();
    }

    // A member reached through an interface constraint repoints a field
    [GpuDeviceFunction]
    public static void RepointGeneric<T>(ref T slots)
        where T : struct, IAliasRepoint
    {
        slots.Repoint();
    }

    [GpuDeviceFunction]
    public static void RepointGenericThenFillFirst(AliasRepointPair pair)
    {
        RepointGeneric(ref pair);
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void GenericRepointKernel(AliasRepointPair pair)
    {
        Gpu.SyncThreads();
        RepointGenericThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Generic repoint
        }

        Gpu.SyncThreads();
    }

    // A property setter that repoints a field
    [GpuDeviceFunction]
    public static void RepointBySetterThenFillFirst(AliasSetterPair pair)
    {
        pair.Repoint = 0;
        pair.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRepointKernel(AliasSetterPair pair)
    {
        Gpu.SyncThreads();
        RepointBySetterThenFillFirst(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Setter repoints
        }

        Gpu.SyncThreads();
    }

    // A user-defined operator that returns a struct whose First is the operand's Second
    [GpuDeviceFunction]
    public static void FillFirstOfSum(AliasOperatorPair pair)
    {
        var sum = pair + pair;
        sum.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void OperatorResultKernel(AliasOperatorPair pair)
    {
        Gpu.SyncThreads();
        FillFirstOfSum(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Operator result
        }

        Gpu.SyncThreads();
    }

    // A readonly getter that returns a copy with the fields swapped
    [GpuDeviceFunction]
    public static void FillFirstOfSwapped(AliasSwapPair pair)
    {
        var swapped = pair.Swapped;
        swapped.First[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ReadonlyGetterResultKernel(AliasSwapPair pair)
    {
        Gpu.SyncThreads();
        FillFirstOfSwapped(pair);
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Readonly getter result
        }

        Gpu.SyncThreads();
    }

    // A setter that repoints a field of its receiver, in the method that then writes First and reads Second
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void SetterRepointFlowKernel(AliasSetterPair pair)
    {
        Gpu.SyncThreads();
        pair.Repoint = 0;
        pair.First[ThreadIndex.X] = 1;
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Setter repoints in the kernel
        }

        Gpu.SyncThreads();
    }

    // A getter that returns its backing field does not make the setter store there: this one stores into Second
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void KeyedGetterOtherSetterKernel(AliasKeyedSetterPair pair)
    {
        Gpu.SyncThreads();
        pair.Data = pair.First;
        pair.First[ThreadIndex.X] = 1;
        if (pair.Second[0] > 0)
        {
            Gpu.SyncThreads(); // Setter stores into another field
        }

        Gpu.SyncThreads();
    }

    // Not reported: a getter that returns its backing field in parentheses keeps the property a field of its own
    [GpuDeviceFunction]
    public static void FillParenthesizedData(AliasParenthesizedSlots slots)
    {
        slots.Data[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer case")]
    public static void ParenthesizedGetterKernel(AliasParenthesizedSlots slots)
    {
        Gpu.SyncThreads();
        FillParenthesizedData(slots);
        if (slots.Other[0] > 0)
        {
            Gpu.SyncThreads(); // Parenthesized backing field
        }

        Gpu.SyncThreads();
    }
}
