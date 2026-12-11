using Kassyi.GSharp.Core;

namespace RecursionCycleCases;

public interface IStep
{
    static abstract int Next(int n);
}

// Next calls back into Walker.Run<Down>: Run<Down> -> Down.Next -> Run<Down>
public struct Down : IStep
{
    public static int Next(int n) => n == 0 ? 0 : Walker.Run<Down>(n - 1);
}

// Next ends the walk: Run<Stop> -> Stop.Next
public struct Stop : IStep
{
    public static int Next(int n) => n;
}

public static class Walker
{
    [GpuDeviceFunction]
    public static int Run<T>(int n) where T : IStep => T.Next(n);
}

public struct Counter
{
    public int Step;

    public int Count(int n) => n == 0 ? 0 : Step + Count(n - 1);

    public int Plain(int n) => n + Step;
}

public struct Box<T>
{
    public T Value;
}

public static class Cycles
{
    // Makes a new construction at every turn: Grow<int> -> Grow<Box<int>> -> Grow<Box<Box<int>>> ...
    [GpuDeviceFunction]
    public static int Grow<T>(int n) => n == 0 ? 0 : Grow<Box<T>>(n - 1);

    // Calls into that cycle without being in it
    [GpuDeviceFunction]
    public static int GrowEntry(int n) => Grow<int>(n);

    [GpuKernel]
    public static void GrowKernel(int[] output)
    {
        output[0] = GrowEntry(3);
    }

    [GpuDeviceFunction]
    public static int SelfLoop(int n) => n == 0 ? 0 : 1 + SelfLoop(n - 1);

    [GpuDeviceFunction]
    public static int PingA(int n) => n == 0 ? 0 : PingB(n - 1);

    [GpuDeviceFunction]
    public static int PingB(int n) => n == 0 ? 1 : PingA(n - 1);

    [GpuDeviceFunction]
    public static int RingA(int n) => n == 0 ? 0 : RingB(n - 1);

    [GpuDeviceFunction]
    public static int RingB(int n) => n == 0 ? 0 : RingC(n - 1);

    [GpuDeviceFunction]
    public static int RingC(int n) => n == 0 ? 0 : RingA(n - 1);

    // Calls a function in a cycle without being in it
    [GpuDeviceFunction]
    public static int EntersCycle(int n) => RingB(n);

    // A diamond, not a cycle: Top -> Left -> Leaf and Top -> Right -> Leaf
    [GpuDeviceFunction]
    public static int Top(int n) => Left(n) + Right(n);

    [GpuDeviceFunction]
    public static int Left(int n) => Leaf(n);

    [GpuDeviceFunction]
    public static int Right(int n) => Leaf(n + 1);

    [GpuDeviceFunction]
    public static int Leaf(int n) => n * 2;

    [GpuDeviceFunction]
    public static int ThroughStructMember(int n)
    {
        var counter = new Counter { Step = 2 };
        return counter.Count(n);
    }

    [GpuDeviceFunction]
    public static int FunctionWithLocalCycle(int n)
    {
        int Down(int k) => k == 0 ? 0 : 1 + Down(k - 1);
        return Down(n);
    }

    [GpuDeviceFunction]
    public static int FunctionWithPlainLocal(int n)
    {
        int Twice(int k) => k * 2;
        return Twice(n);
    }

    [GpuKernel]
    public static void CycleKernel(int[] output)
    {
        output[0] = EntersCycle(3);
    }

    [GpuKernel]
    public static void DiamondKernel(int[] output)
    {
        output[0] = Top(3);
    }

    [GpuKernel]
    public static void StaticAbstractCycleKernel(int[] output)
    {
        output[0] = Walker.Run<Down>(3);
    }

    [GpuKernel]
    public static void StaticAbstractStopKernel(int[] output)
    {
        output[0] = Walker.Run<Stop>(3);
    }
}
