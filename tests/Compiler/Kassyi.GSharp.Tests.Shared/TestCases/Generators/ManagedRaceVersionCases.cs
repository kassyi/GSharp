using Kassyi.GSharp.Core;

namespace ManagedRaceVersionCase;

// Device functions whose copies only report their memory accesses to the race entries: one reads through a pointer, and
// two overloads of one name both get a copy
public struct OutPair
{
    public int X;
    public int Y;
}

// A readonly member that calls a getter which changes the struct: C# works on a copy, so this cannot be passed by ref
public partial struct HitCounter
{
    public int Hits;

    public int NextHit
    {
        get
        {
            Hits++;
            return Hits;
        }
    }

    [GpuDeviceFunction]
    public readonly int TwiceHit() => this.NextHit * 2;
}

public static unsafe partial class Functions
{
    // The fields of an out struct are assigned one by one: the copy must not pass them by ref before that
    [GpuDeviceFunction]
    public static void Fill(out OutPair p)
    {
        p.X = 1;
        p.Y = 2;
    }

    // ??= on a nullable element is an expression of the underlying type, which the copy must keep
    [GpuDeviceFunction]
    public static int Pick(int?[] values) => values[0] ??= 7;

    [GpuKernel]
    public static void OutKernel(int[] output, int?[] values)
    {
        Fill(out OutPair p);
        HitCounter counter = default;
        output[ThreadIndex.X] = p.X + p.Y + Pick(values) + counter.TwiceHit();
    }

    [GpuDeviceFunction]
    public static int Get(int* p) => *p;

    [GpuDeviceFunction]
    public static int Load(int[] values, int i) => values[i];

    [GpuDeviceFunction]
    public static int Load(float[] values, int i) => (int)values[i];

    [GpuKernel]
    public static void PointerKernel(int* data, int[] output) => output[ThreadIndex.X] = Get(data);

    [GpuKernel]
    public static void OverloadKernel(int[] ints, float[] floats, int[] output) =>
        output[ThreadIndex.X] = Load(ints, 0) + Load(floats, 0);
}
