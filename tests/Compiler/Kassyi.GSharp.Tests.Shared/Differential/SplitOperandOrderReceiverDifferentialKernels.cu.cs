#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct with a method that writes it and a method that does not.</summary>
public partial struct ReceiverOrderCounter
{
    public int X;

    public ReceiverOrderCounter(int x)
    {
        X = x;
    }

    [GpuDeviceFunction]
    public int AddGet(int v)
    {
        X += v;
        return X;
    }

    [GpuDeviceFunction]
    public readonly int ReadGet(int v) => X + v;

}

/// <summary>
/// Kernels whose statements evaluate the receiver of a location or of a call before a split point: C# evaluates the
/// array of an element, and the copy of a read-only struct that a method writes, before the operands after them, so
/// what those operands write does not reach the receiver. Every thread works on its own element and every barrier is
/// reached by every thread of the block, so the C# of each thread alone defines the result. Each kernel has a twin that
/// reads <c>Warp.ActiveMask()</c> first, which puts it on the structured passes of the stack models, and the transitive
/// one reaches it through a device function.
/// </summary>
public static partial class SplitOperandOrderReceiverDifferentialKernels
{
    public const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static uint Mask() => Warp.ActiveMask();

    [GpuDeviceFunction]
    public static int Reduce5()
    {
        Gpu.SyncThreads();
        return 5;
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
    public static int SetXAndReturn(ref ReceiverOrderCounter counter, int value)
    {
        counter.X = value;
        return 5;
    }

    [GpuDeviceFunction]
    public static int WaitAndReturn(int v)
    {
        Gpu.SyncThreads();
        return v;
    }

    [GpuDeviceFunction]
    public static void WriteOutBeforeBarrierThenRead(out int target, int first, int second, int dummy, int[] result)
    {
        target = 99;
        Gpu.SyncThreads();
        result[ThreadIndex.X] = first * 100 + second;
    }

    // The index of a ref element replaces the array of the element, in a call that splits
    [GpuKernel]
    public static void IndexCallReplacesArrayKernel(int[] data, int[] other)
    {
        int[] d = data;
        AddAfterBarrier(ref d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X], 1);
    }

    [GpuKernel]
    public static void IndexCallReplacesArrayWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int[] d = data;
        AddAfterBarrier(ref d[ReplaceArrayAndReturnZero(ref d, other) + ThreadIndex.X], 1);
    }

    // The index assigns the array of the element
    [GpuKernel]
    public static void IndexAssignsArrayKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5);
    }

    [GpuKernel]
    public static void IndexAssignsArrayWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5);
    }

    // The mask is read in a device function, which the stack models find through the call
    [GpuKernel]
    public static void IndexAssignsArrayTransitiveKernel(int[] data, int[] other)
    {
        if (Mask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[(d = other).Length - other.Length + t], 5);
    }

    // The same index in the target of an assignment
    [GpuKernel]
    public static void IndexAssignsArrayOfTargetKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] = Reduce5();
    }

    [GpuKernel]
    public static void IndexAssignsArrayOfTargetWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] = Reduce5();
    }

    // The same index in the target of a compound assignment
    [GpuKernel]
    public static void IndexAssignsArrayOfCompoundKernel(int[] data, int[] other)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] += Reduce5();
    }

    [GpuKernel]
    public static void IndexAssignsArrayOfCompoundWithMaskKernel(int[] data, int[] other)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int[] d = data;
        d[(d = other).Length - other.Length + t] += Reduce5();
    }

    // An index that writes nothing
    [GpuKernel]
    public static void PureIndexKernel(int[] data)
    {
        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[t], 5);
    }

    [GpuKernel]
    public static void PureIndexWithMaskKernel(int[] data)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        int[] d = data;
        SetAfterBarrier(ref d[t], 5);
    }

    // An in receiver whose method writes it: C# calls it on a copy taken before the argument, which writes the
    // variable through the alias
    [GpuDeviceFunction]
    public static int AddOnInReceiver(in ReceiverOrderCounter p, ref ReceiverOrderCounter alias, bool c) =>
        p.AddGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref alias, 500), 0) : 0);

    [GpuDeviceFunction]
    public static int AddOnInReceiverWithMask(in ReceiverOrderCounter p, ref ReceiverOrderCounter alias, bool c)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return -1;
        }

        return p.AddGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref alias, 500), 0) : 0);
    }

    [GpuKernel]
    public static void CopiedInReceiverKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = AddOnInReceiver(in s, ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    [GpuKernel]
    public static void CopiedInReceiverWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = AddOnInReceiverWithMask(in s, ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    // The same call on a ref receiver, which C# does not copy: the method sees what the argument wrote
    [GpuDeviceFunction]
    public static int AddOnRefReceiver(ref ReceiverOrderCounter p, bool c) =>
        p.AddGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref p, 500), 0) : 0);

    [GpuDeviceFunction]
    public static int AddOnRefReceiverWithMask(ref ReceiverOrderCounter p, bool c)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return -1;
        }

        return p.AddGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref p, 500), 0) : 0);
    }

    [GpuKernel]
    public static void RefReceiverKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = AddOnRefReceiver(ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    [GpuKernel]
    public static void RefReceiverWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = AddOnRefReceiverWithMask(ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    // A readonly method on an in receiver: C# does not copy, the method sees what the argument wrote
    [GpuDeviceFunction]
    public static int ReadOnInReceiver(in ReceiverOrderCounter p, ref ReceiverOrderCounter alias, bool c) =>
        p.ReadGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref alias, 500), 0) : 0);

    [GpuDeviceFunction]
    public static int ReadOnInReceiverWithMask(in ReceiverOrderCounter p, ref ReceiverOrderCounter alias, bool c)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return -1;
        }

        return p.ReadGet(c ? Warp.ShuffleSync(Full, SetXAndReturn(ref alias, 500), 0) : 0);
    }

    [GpuKernel]
    public static void ReadonlyMethodKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = ReadOnInReceiver(in s, ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    [GpuKernel]
    public static void ReadonlyMethodWithMaskKernel(int[] result)
    {
        int t = ThreadIndex.X;
        var s = new ReceiverOrderCounter(4);
        int returned = ReadOnInReceiverWithMask(in s, ref s, t >= 0);
        result[t] = returned * 10000 + s.X;
    }

    // An out declaration that the arguments after it assign and read, before a call that splits
    [GpuKernel]
    public static void OutDeclarationReadByLaterArgumentsKernel(int[] result)
    {
        WriteOutBeforeBarrierThenRead(out int x, x = 7, x, WaitAndReturn(0), result);
    }

    [GpuKernel]
    public static void OutDeclarationReadByLaterArgumentsWithMaskKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        WriteOutBeforeBarrierThenRead(out int x, x = 7, x, WaitAndReturn(0), result);
    }

    [GpuDeviceFunction]
    public static int WriteTargetAndWaitWithOut(out int y, int[] result)
    {
        result[ThreadIndex.X] = 1000;
        y = 7;
        Gpu.SyncThreads();
        return 3;
    }

    [GpuDeviceFunction]
    public static int Pair(int a, int b) => a * 1000 + b;

    // The out variable has the name of a local that a lambda of the kernel declares
    [GpuKernel]
    public static void OutDeclarationNameShadowedByALambdaLocalKernel(int[] result)
    {
        int t = ThreadIndex.X;
        System.Func<int, int> twice = v =>
        {
            int y = v * 2;
            return y;
        };
        result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        result[t] += twice(1);
    }

    [GpuKernel]
    public static void OutDeclarationNameShadowedByALambdaLocalWithMaskKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        System.Func<int, int> twice = v =>
        {
            int y = v * 2;
            return y;
        };
        result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        result[t] += twice(1);
    }

    // The same, in a branch without braces, where the out variable has the scope of the branch
    [GpuKernel]
    public static void OutDeclarationInABranchWithoutBracesKernel(int[] result)
    {
        int t = ThreadIndex.X;
        System.Func<int, int> twice = v =>
        {
            int y = v * 2;
            return y;
        };
        if (result.Length != 0)
            result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        result[t] += twice(1);
    }

    [GpuKernel]
    public static void OutDeclarationInABranchWithoutBracesWithMaskKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        System.Func<int, int> twice = v =>
        {
            int y = v * 2;
            return y;
        };
        if (result.Length != 0)
            result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        result[t] += twice(1);
    }

    // The same, with a local of the name in the other branch: the out variable has the scope of its own branch only

    [GpuKernel]
    public static void OutDeclarationInABranchBesideALocalOfTheNameKernel(int[] result)
    {
        int t = ThreadIndex.X;
        if (result.Length != 0)
            result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        else
        {
            int y = 3;
            result[t] = y;
        }

        result[t] += 2;
    }

    [GpuKernel]
    public static void OutDeclarationInABranchBesideALocalOfTheNameWithMaskKernel(int[] result)
    {
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int t = ThreadIndex.X;
        if (result.Length != 0)
            result[t] = Pair(result[t], WriteTargetAndWaitWithOut(out int y, result) + y);
        else
        {
            int y = 3;
            result[t] = y;
        }

        result[t] += 2;
    }
}
