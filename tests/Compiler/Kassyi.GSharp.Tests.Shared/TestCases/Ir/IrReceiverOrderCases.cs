using System;
using Kassyi.GSharp.Core;

namespace IrReceiverOrderCases;

public struct Counter
{
    public int X;

    public Counter(int x)
    {
        X = x;
    }

    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    public readonly int ReadGet(int v) => X + v;

    public int this[int i]
    {
        get
        {
            X += i;
            return X;
        }
    }

    public int SuspendingAdd(int v)
    {
        Gpu.SyncThreads();
        X += v;
        return X;
    }

    public int SuspendingCombine(ref Counter other)
    {
        Gpu.SyncThreads();
        X += other.X;
        return X;
    }
}

public struct Holder
{
    public readonly Counter Inner;

    public Holder(Counter inner)
    {
        Inner = inner;
    }
}

// A readonly field that the constructor of its own struct writes is not read-only there: the call needs no copy
public struct ConstructorHolder
{
    public readonly Counter Inner;
    public int Result;

    public ConstructorHolder(Counter inner, int[] data)
    {
        Inner = inner;
        Result = Inner.AddGet(data[0] + Cases.SuspendValue(Cases.SetXAndReturn(ref inner, 500)));
    }
}

// The receiver of a location or of a call is evaluated before the operands after it: each kernel ends with the
// statement the test plans; the split points are device functions that suspend (they reach a barrier)
public static class Cases
{
    [GpuDeviceFunction]
    public static int Suspend()
    {
        Gpu.SyncThreads();
        return 5;
    }

    [GpuDeviceFunction]
    public static int SuspendValue(int v)
    {
        Gpu.SyncThreads();
        return v;
    }

    [GpuDeviceFunction]
    public static void SetAfterBarrier(ref int target, int v)
    {
        Gpu.SyncThreads();
        target = v;
    }

    [GpuDeviceFunction]
    public static void AddAfterBarrier(ref int target, int v)
    {
        Gpu.SyncThreads();
        target += 1000 + v;
    }

    [GpuDeviceFunction]
    public static int ReplaceArrayAndReturnZero(ref int[] target, int[] replacement)
    {
        Gpu.SyncThreads();
        target = replacement;
        return 0;
    }

    [GpuDeviceFunction]
    public static int SetXAndReturn(ref Counter counter, int value)
    {
        counter.X = value;
        return 5;
    }

    [GpuDeviceFunction]
    public static void WriteOutThenRead(out int target, int first, int second, int third, int[] result)
    {
        target = 99;
        Gpu.SyncThreads();
        result[ThreadIndex.X] = first * 100 + second + third;
    }

    // The index replaces the array that the element belongs to, in a call that splits
    [GpuKernel]
    public static void IndexCallReplacesArray(int[] data, int[] other)
    {
        int[] d = data;
        AddAfterBarrier(ref d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X], 1);
    }

    // The index assigns the array that the element belongs to
    [GpuKernel]
    public static void IndexWritesReceiver(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5);
    }

    // The same index, in the target of an assignment
    [GpuKernel]
    public static void IndexWritesReceiverOfAssignment(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] = Suspend();
    }

    // The same index, in the target of a compound assignment
    [GpuKernel]
    public static void IndexWritesReceiverOfCompound(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] += Suspend();
    }

    // An index that writes nothing: the plan is the one without the later parts
    [GpuKernel]
    public static void PureIndex(int[] data)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[t], 5);
    }

    // The index writes another variable than the array of the element
    [GpuKernel]
    public static void IndexWritesAnotherVariable(int[] data)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        int u = 0;
        SetAfterBarrier(ref d[u = t], 5);
    }

    // The receiver is read-only (an in parameter), the method is not: C# calls it on a copy taken before the argument
    [GpuDeviceFunction]
    public static int InReceiverOfASplitArgument(in Counter p, ref Counter alias, bool c) =>
        p.AddGet(c ? SuspendValue(SetXAndReturn(ref alias, 500)) : 0);

    // The same call without the copy: the receiver is a reference
    [GpuDeviceFunction]
    public static int RefReceiverOfASplitArgument(ref Counter p, bool c) =>
        p.AddGet(c ? SuspendValue(SetXAndReturn(ref p, 500)) : 0);

    // The method is readonly: C# calls it on the variable
    [GpuDeviceFunction]
    public static int ReadonlyMethodOnInReceiver(in Counter p, ref Counter alias, bool c) =>
        p.ReadGet(c ? SuspendValue(SetXAndReturn(ref alias, 500)) : 0);

    // The call that splits is the argument itself
    [GpuDeviceFunction]
    public static int InReceiverOfASplitCall(in Counter p, ref Counter alias) =>
        p.AddGet(SuspendValue(SetXAndReturn(ref alias, 500)));

    // An argument that does not split before the one that does
    [GpuDeviceFunction]
    public static int InReceiverWithEarlierArgument(in Counter p, ref Counter alias, int[] data) =>
        p.AddGet(data[0] + SuspendValue(SetXAndReturn(ref alias, 500)));

    // A readonly field of a struct, read through this in a method
    [GpuDeviceFunction]
    public static int ReadonlyFieldReceiver(in Holder h, ref Counter alias) =>
        h.Inner.AddGet(SuspendValue(SetXAndReturn(ref alias, 500)));

    // The method that is called on the copy splits itself
    [GpuDeviceFunction]
    public static int InReceiverOfASuspendingMethod(in Counter p, ref Counter alias) =>
        p.SuspendingAdd(SuspendValue(SetXAndReturn(ref alias, 500)));

    // The method that is called on the copy splits itself, and no argument holds a split: the argument that writes the
    // variable is still evaluated after the copy. G# reports the method itself (GSH0066 and GSH0107), so no kernel
    // runs this form; the case pins the plan, which stays right when such a method is accepted
    [GpuDeviceFunction]
    public static int InReceiverOfASuspendingMethodWithAPlainArgument(in Counter p, ref Counter alias) =>
        p.SuspendingAdd(SetXAndReturn(ref alias, 500));

    // The variable is passed by ref to the argument: the planner takes it as written where the argument is evaluated, as
    // the comparison of the tests does
    [GpuDeviceFunction]
    public static int InReceiverOfASuspendingMethodWithARefArgument(in Counter p, ref Counter alias) =>
        p.SuspendingCombine(ref alias);

    // The accessor of an indexer is called on a copy too, which the IR leaves to the syntax passes
    [GpuDeviceFunction]
    public static int InReceiverOfAnIndexer(in Counter p, ref Counter alias) =>
        p[SuspendValue(SetXAndReturn(ref alias, 500))];

    // One call on the copy, then a readonly one on the variable
    [GpuDeviceFunction]
    public static int TwoCallsOnTheSameInReceiver(in Counter p, ref Counter alias) =>
        p.AddGet(Suspend()) + p.ReadGet(SuspendValue(SetXAndReturn(ref alias, 500)));

    // Both calls are copied and both are planned: each takes the copy of its own receiver
    [GpuDeviceFunction]
    public static int TwoCopiedCallsOnTheSameInReceiver(in Counter p, ref Counter alias) =>
        Pair(p.AddGet(Suspend()), p.AddGet(SuspendValue(SetXAndReturn(ref alias, 500))));

    // An out declaration that the arguments after it assign and read, before a call that splits
    [GpuKernel]
    public static void OutDeclarationReadByLaterArguments(int[] result)
    {
        WriteOutThenRead(out int x, x = 7, x, SuspendValue(0), result);
    }

    // An out declaration in the branch of a conditional argument that splits
    [GpuKernel]
    public static void OutDeclarationInAConditionalArgument(bool c, int[] result)
    {
        result[0] = c ? SuspendWithOut(out int y) + y : 0;
    }

    [GpuDeviceFunction]
    public static int SuspendWithOut(out int y)
    {
        Gpu.SyncThreads();
        y = 5;
        return 1;
    }

    // An out declaration of a call that splits, after an earlier argument that does not read it
    [GpuKernel]
    public static void OutDeclarationAfterEarlierArgument(int[] data, int[] result)
    {
        int l = ThreadIndex.X;
        result[l] = Pair(data[l], SuspendWithOut(out int z) + z);
    }

    [GpuDeviceFunction]
    public static int Pair(int a, int b) => a * 1000 + b;

    // The statement of an expression body, which the preparation writes as a statement of its own
    [GpuDeviceFunction]
    public static int OutDeclarationInAnExpressionBody(int[] data) =>
        Pair(data[0], SuspendWithOut(out int z) + z);

    // The statement is the branch of an if without braces: its out variable belongs to the branch
    [GpuKernel]
    public static void OutDeclarationInABranchWithoutBraces(bool c, int[] data)
    {
        if (c)
            data[0] = Pair(data[0], SuspendWithOut(out int z) + z);
    }

    // The out variable of one branch has that branch as its scope: the other branch may declare a local of the name
    [GpuKernel]
    public static void OutDeclarationInABranchBesideALocalOfTheName(bool c, int[] data)
    {
        if (c)
            data[0] = Pair(data[0], SuspendWithOut(out int z) + z);
        else
        {
            int z = 3;
            data[0] = z;
        }
    }

    // The out variable has the name of a local of a lambda in the same statement list, which C# lets shadow it: the
    // declaration at the head of the list is as valid as the source, so the IR writes the statement
    [GpuKernel]
    public static void OutDeclarationNameShadowedByALambdaLocal(int[] data)
    {
        int l = ThreadIndex.X;
        Func<int, int> twice = v =>
        {
            int y = v * 2;
            return y;
        };
        data[l] = Pair(data[l], SuspendWithOut(out int y) + y);
        data[l] += twice(1);
    }
}
