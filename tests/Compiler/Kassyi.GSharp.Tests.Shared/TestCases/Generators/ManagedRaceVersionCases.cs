using Kassyi.GSharp.Core;

namespace ManagedRaceVersionCase;

// Device functions whose copies only report their memory accesses to the race entries: one reads through a pointer, and
// two overloads of one name both get a copy
public static unsafe partial class Functions
{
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
