using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.DeviceLibrary;

// Structs whose getters create each other: a consumer defines them in a cycle of bodies, from the record of either one

/// <summary>Half of a cycle that a device function of the library uses.</summary>
public struct LibCycleCart
{
    public int X;

    public LibCyclePolar Polar => new LibCyclePolar { R = X + 1 };
}

/// <summary>The other half; it sorts after <see cref="LibCycleCart"/>, so a consumer meets it second.</summary>
public struct LibCyclePolar
{
    public int R;

    public LibCycleCart Cart => new LibCycleCart { X = R + 1 };
}

/// <summary>The device function that makes the library's own method record use the cycle.</summary>
public static class LibCycleKernels
{
    [GpuDeviceFunction]
    public static int RoundTrip(int x)
    {
        var cart = new LibCycleCart { X = x };
        return cart.Polar.Cart.X;
    }
}

/// <summary>A pair that no device function of the library uses: only its record on its own brings it.</summary>
public struct LibSoloCart
{
    public int X;

    public LibSoloPolar Polar => new LibSoloPolar { R = X * 2 };
}

/// <summary>The other half of the pair that no device function uses.</summary>
public struct LibSoloPolar
{
    public int R;

    public LibSoloCart Cart => new LibSoloCart { X = R + 3 };
}

/// <summary>A struct with a computed property that the cycle below holds in a field.</summary>
public struct LibCycleTag
{
    public int T;

    public int Doubled => T * 2;
}

/// <summary>A cycle whose members hold a struct of an outside record (its definition comes before the cycle).</summary>
public struct LibTaggedCart
{
    public LibCycleTag Tag;
    public int X;

    public LibTaggedPolar Polar => new LibTaggedPolar { Tag = Tag, R = X };
}

/// <summary>The other half of the tagged cycle.</summary>
public struct LibTaggedPolar
{
    public LibCycleTag Tag;
    public int R;

    public LibTaggedCart Cart => new LibTaggedCart { Tag = Tag, X = R + Tag.Doubled };
}

/// <summary>A cycle of three: A creates B, B creates C, C creates A.</summary>
public struct LibRingA
{
    public int V;

    public LibRingB Next => new LibRingB { V = V + 1 };
}

/// <summary>The second of the cycle of three.</summary>
public struct LibRingB
{
    public int V;

    public LibRingC Next => new LibRingC { V = V + 2 };
}

/// <summary>The third of the cycle of three.</summary>
public struct LibRingC
{
    public int V;

    public LibRingA Next => new LibRingA { V = V + 4 };
}

/// <summary>A cycle with a private nested member, which no consumer can name but its record must still define.</summary>
public struct LibOuterCart
{
    public int X;

    public int RoundTrip => P.Back.X;

    private Inner P => new Inner { R = X + 1 };

    private struct Inner
    {
        public int R;

        public LibOuterCart Back => new LibOuterCart { X = R * 2 };
    }
}

/// <summary>A cycle whose one half holds a struct that no G# assembly records; the other half never names that type.</summary>
public struct LibOddM
{
    public int X;

    public LibOddN Go => new LibOddN { X = X + 4 };
}

/// <summary>The half of the cycle with the field of a type that has no record.</summary>
public struct LibOddN
{
    public int X;
    public Float3 Extra;

    public LibOddM Back => new LibOddM { X = X * 3 };
}
