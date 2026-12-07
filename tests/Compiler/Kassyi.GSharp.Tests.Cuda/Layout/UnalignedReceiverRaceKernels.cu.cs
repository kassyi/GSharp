using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

// A struct whose members wait between reading and writing it, so that another thread writes a field the member does not
// assign while it runs
public partial struct RaceInner
{
    // About 2 ms on current GPUs: far longer than the other thread's wait
    private const long SlowCycles = 4_000_000;

    // The wait of a member, which reads every byte of the receiver first (X ^ Y is small, so the shift gives 0): the
    // compiler cannot move the copy of the receiver after the wait, where it would see the other thread's write and
    // hide a store back of the whole struct. A fence would do the same, but a member that fences is not called on a copy
    private readonly long Slow => SlowCycles + ((X ^ Y) >> 30);

    public int X;
    public int Y;

    public int SlowScaled
    {
        get => X;
        set
        {
            Spin(Slow);
            X = value / 3;
        }
    }

    public int SlowCounted
    {
        get
        {
            Spin(Slow);
            X += 1;
            return X;
        }
    }

    [GpuDeviceFunction]
    public void SlowBump()
    {
        Spin(Slow);
        X += 1;
    }

    [GpuDeviceFunction]
    public void SetY(int value) => Y = value;

    [GpuDeviceFunction]
    public static void Spin(long cycles)
    {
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
    // do not race, so both stay. t gets the clock (one block runs on one multiprocessor, whose clock both threads read)
    // before and after the call and after the write, so the test can check that the write landed inside the call
    [GpuKernel]
    public static void SiblingWriteDuringCallKernel(RaceOuter[] d, int[] r, long[] t, int call, int form)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            t[0] = (long)Gpu.Clock64();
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

            t[1] = (long)Gpu.Clock64();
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

            t[2] = (long)Gpu.Clock64();
        }
    }
}
