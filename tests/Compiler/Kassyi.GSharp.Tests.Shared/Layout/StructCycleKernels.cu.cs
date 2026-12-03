using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

// Two structs whose getters create each other
public struct ProbeCart
{
    public float X;

    public ProbePolar Polar => new ProbePolar(X * 2f);
}

public struct ProbePolar
{
    public float R;

    public ProbePolar(float r)
    {
        R = r;
    }

    public ProbeCart Cart => new ProbeCart { X = R + 1f };
}

// Two structs whose constructors create each other
public struct CtorFirst
{
    public int V;

    public CtorFirst(int n)
    {
        V = n;
        if (n > 0)
        {
            V += new CtorSecond(n - 1).V;
        }
    }
}

public struct CtorSecond
{
    public int V;

    public CtorSecond(int n)
    {
        V = n * 10;
        if (n > 0)
        {
            V += new CtorFirst(n - 1).V;
        }
    }
}

// Two structs whose conversion operators create each other
public struct ConvFirst
{
    public int V;

    public static explicit operator ConvSecond(ConvFirst first) => new ConvSecond { V = first.V + 1 };
}

public struct ConvSecond
{
    public int V;

    public static explicit operator ConvFirst(ConvSecond second) => new ConvFirst { V = second.V * 2 };
}

// A cycle of three constructors: A creates B, B creates C, C creates A
public struct RingA
{
    public int V;

    public RingA(int n)
    {
        V = n;
        if (n > 0)
        {
            V += new RingB(n - 1).V;
        }
    }
}

public struct RingB
{
    public int V;

    public RingB(int n)
    {
        V = n + 100;
        if (n > 0)
        {
            V += new RingC(n - 1).V;
        }
    }
}

public struct RingC
{
    public int V;

    public RingC(int n)
    {
        V = n + 1000;
        if (n > 0)
        {
            V += new RingA(n - 1).V;
        }
    }
}

// A cycle of bodies in which an inline array struct holds one of the structs by value
[System.Runtime.CompilerServices.InlineArray(2)]
public struct CycleArray
{
    private CycleBack _first;

    // A computed property of an inline array struct: the definition stage does not declare accessors for it
    public int Tag => 7;
}

public struct CycleHolder
{
    public CycleArray Items;

    public CycleBack Make => new CycleBack { V = 3 };
}

public struct CycleBack
{
    public int V;

    public CycleHolder Holder => new CycleHolder();
}

public static partial class StructCycleKernels
{
    [GpuKernel]
    public static void InlineArrayCycleKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        var holder = new CycleHolder();
        holder.Items[1] = holder.Make;
        data[tid] = holder.Items[1].V + holder.Items[0].V + tid;
    }

    [GpuKernel]
    public static void GetterCycleKernel(float[] data)
    {
        int tid = ThreadIndex.X;
        var cart = new ProbeCart { X = data[tid] };
        data[tid] = cart.Polar.Cart.X;
    }

    [GpuKernel]
    public static void ConstructorCycleKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = new CtorFirst(data[tid]).V;
    }

    [GpuKernel]
    public static void ConversionCycleKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        var first = new ConvFirst { V = data[tid] };
        var second = (ConvSecond)first;
        data[tid] = ((ConvFirst)second).V;
    }

    [GpuKernel]
    public static void ThreeWayConstructorCycleKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = new RingA(data[tid]).V;
    }
}
