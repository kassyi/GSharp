using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

// A struct whose members wait between reading and writing it, so that another thread writes a field the member does not
// assign while it runs
public partial struct RaceInner
{
    // About 2 ms on current GPUs: far longer than the other thread's wait
    private const long SlowCycles = 4_000_000;

    public int X;
    public int Y;

    public int SlowScaled
    {
        get => X;
        set
        {
            Spin(SlowCycles);
            X = value / 3;
        }
    }

    public int SlowCounted
    {
        get
        {
            Spin(SlowCycles);
            X += 1;
            return X;
        }
    }

    [GpuDeviceFunction]
    public void SlowBump()
    {
        Spin(SlowCycles);
        X += 1;
    }

    [GpuDeviceFunction]
    public void SetY(int value) => Y = value;

    // The fence keeps the loads before the wait (the copy of the receiver) before it: without it, the compiler may move
    // them after the wait, where they would see the other thread's write and hide a store back of the whole struct
    [GpuDeviceFunction]
    public static void Spin(long cycles)
    {
        Gpu.ThreadFenceBlock();
        ulong start = Gpu.Clock64();
        while ((long)(Gpu.Clock64() - start) < cycles)
        {
        }
    }
}

// RaceInner at offset 1
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RaceOuter
{
    public byte A;
    public RaceInner Inner;
}

public static partial class UnalignedReceiverRaceKernels
{
    // Thread 0 calls a member that assigns X and waits inside the call; thread 32, in another warp, writes Y in the
    // meantime (form 0: a field store, form 1: a call of another member). In C# the two writes touch different fields and
    // do not race, so both stay
    [GpuKernel]
    public static void SiblingWriteDuringCallKernel(RaceOuter[] d, int[] r, int call, int form)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            switch (call)
            {
                case 0:
                    d[0].Inner.SlowBump();
                    break;
                case 1:
                    d[0].Inner.SlowScaled = 30;
                    break;
                default:
                    r[0] = d[0].Inner.SlowCounted;
                    break;
            }
        }
        else if (tid == 32)
        {
            RaceInner.Spin(400_000);
            if (form == 0)
            {
                d[0].Inner.Y = 5;
            }
            else
            {
                d[0].Inner.SetY(5);
            }
        }
    }
}
