#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>A value that a barrier-waiting device function returns, to read or copy with <c>with</c>.</summary>
public struct ParenthesizedCallPair
{
    /// <summary>The first field.</summary>
    public int A;

    /// <summary>The second field.</summary>
    public int B;
}

/// <summary>
/// Kernels that write a warp collective or a barrier-waiting call in parentheses before a postfix operator:
/// <c>(call)!</c>, <c>(call)!.A</c> and <c>(call) with { ... }</c>. A CPU state machine moves the call out of the
/// expression into a temporary, and the printed <c>(temp)!</c> is read back as the cast of <c>!x</c> by the C#
/// compiler. Each kernel runs one block of 32 threads, one full warp, and writes one value per thread.
/// </summary>
public static partial class ParenthesizedSuspendingCallKernels
{
    /// <summary>The threads of one launch: one full warp.</summary>
    public const int Threads = 32;

    /// <summary>Waits at a barrier and returns <paramref name="v"/>.</summary>
    [GpuDeviceFunction]
    public static int WaitAndReturn(int v)
    {
        Gpu.SyncThreads();
        return v;
    }

    /// <summary>Waits at a barrier and returns a pair whose first field is <paramref name="v"/>.</summary>
    [GpuDeviceFunction]
    public static ParenthesizedCallPair WaitAndMakePair(int v)
    {
        Gpu.SyncThreads();
        return new ParenthesizedCallPair { A = v, B = 1 };
    }

    /// <summary>Returns <paramref name="v"/>.</summary>
    [GpuDeviceFunction]
    public static int Identity(int v) => v;

    /// <summary>Returns the value of the neighbor lane in a statement of the device function.</summary>
    [GpuDeviceFunction]
    public static int NeighborInReturn(int t)
    {
        return (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;
    }

    /// <summary>Returns the value of the neighbor lane as an expression body.</summary>
    [GpuDeviceFunction]
    public static int NeighborInExpressionBody(int t) => (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;

    /// <summary>The call is the right side of an assignment.</summary>
    [GpuKernel]
    public static void AssignedKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        x = (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;
        o[t] = x;
    }

    /// <summary>The call is the initializer of a declaration.</summary>
    [GpuKernel]
    public static void InitializerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int w = (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;
        o[t] = w;
    }

    /// <summary>The call is a device function that waits at a barrier.</summary>
    [GpuKernel]
    public static void WaitingCallKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        x = (WaitAndReturn(t * 3))!;
        o[t] = x;
    }

    /// <summary>The call is an argument of another call.</summary>
    [GpuKernel]
    public static void ArgumentKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        x = Identity((Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!);
        o[t] = x;
    }

    /// <summary>The call is the left operand of a comparison in a condition.</summary>
    [GpuKernel]
    public static void ConditionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        if ((Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))! % 2 == 0)
        {
            x = 100;
        }
        else
        {
            x = 200;
        }

        o[t] = x;
    }

    /// <summary>The call is the left operand of a binary operator.</summary>
    [GpuKernel]
    public static void BinaryOperandKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        x = (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))! + 100;
        x = (WaitAndReturn(x))! - 1;
        x = (Warp.ShuffleXorSync(0xFFFFFFFFu, x, 2))! * 2;
        o[t] = x;
    }

    /// <summary>The call is the operand of a compound assignment.</summary>
    [GpuKernel]
    public static void CompoundKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = 1000;
        x -= (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;
        x += -1 + (WaitAndReturn(t))!;
        o[t] = x;
    }

    /// <summary>The call is the receiver of a member access.</summary>
    [GpuKernel]
    public static void MemberKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        x = (WaitAndMakePair(t + 5))!.A;
        o[t] = x;
    }

    /// <summary>The call is the index of an element access.</summary>
    [GpuKernel]
    public static void IndexKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = data[(Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!];
    }

    /// <summary>The call is the right side of an assignment to the target of a conditional ref.</summary>
    [GpuKernel]
    public static void RefConditionalTargetKernel(int[] o)
    {
        int t = ThreadIndex.X;
        int x = -1;
        int y = -2;
        (o.Length == Threads ? ref x : ref y) = (Warp.ShuffleXorSync(0xFFFFFFFFu, t, 1))!;
        o[t] = (x * 10) + y;
    }

    /// <summary>The call is the receiver of a <c>with</c> expression that has no null-forgiving operator.</summary>
    [GpuKernel]
    public static void WithKernel(int[] o)
    {
        int t = ThreadIndex.X;
        ParenthesizedCallPair p = (WaitAndMakePair(t + 1)) with { B = 3 };
        o[t] = (p.A * 10) + p.B;
    }

    /// <summary>The call is the receiver of a <c>with</c> expression followed by the null-forgiving operator.</summary>
    [GpuKernel]
    public static void WithAfterNullForgivingKernel(int[] o)
    {
        int t = ThreadIndex.X;
        ParenthesizedCallPair p = ((WaitAndMakePair(t + 1))!) with { B = 4 };
        o[t] = (p.A * 10) + p.B;
    }

    /// <summary>The device function returns the call in parentheses followed by the null-forgiving operator.</summary>
    [GpuKernel]
    public static void ReturnedKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = NeighborInReturn(t);
    }

    /// <summary>The device function has the call in parentheses as its expression body.</summary>
    [GpuKernel]
    public static void ExpressionBodyKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = NeighborInExpressionBody(t);
    }
}
