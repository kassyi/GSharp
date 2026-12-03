using System.Threading;
using Kassyi.GSharp.Core;

namespace ManagedRaceAtomicRewriteCases;

// The inputs of ManagedRaceAtomicRewriteTests: atomic calls that no native build compiles (Interlocked.Read) or that write
// their arguments in another order than the parameters, as the managed copy of each is written
public static partial class Functions
{
    [GpuDeviceFunction]
    public static ulong ReadIn(ulong[] a) => Interlocked.Read(in a[0]);

    // The location is told by its parameter: it is evaluated after the comparand and before the value
    [GpuDeviceFunction]
    public static int CompareExchangeLocationInTheMiddle(int[] a) =>
        Interlocked.CompareExchange(comparand: 1, location1: ref a[0], value: 9);

    // The location is evaluated last
    [GpuDeviceFunction]
    public static void AddLocationLast(int[] a) => Interlocked.Add(value: 5, location1: ref a[0]);

    // Volatile with the location named: the argument is told by its parameter
    [GpuDeviceFunction]
    public static int VolatileReadNamed(int[] a) => Volatile.Read(location: ref a[0]);

    [GpuDeviceFunction]
    public static void VolatileWriteNamed(int[] a, int v) => Volatile.Write(value: v, location: ref a[0]);

    // ??= of a constant on a nullable element converts the constant, and an anonymous type is a type that cannot be named
    [GpuDeviceFunction]
    public static byte CoalesceConstant(byte?[] a) => a[0] ??= 7;

    [GpuDeviceFunction]
    public static object CoalesceAnonymous(object[] a) => a[0] ??= new { X = 1 };

    [GpuDeviceFunction]
    public static void CompareExchangeLocationLast(int[] a) =>
        Interlocked.CompareExchange(comparand: 2, value: 8, location1: ref a[0]);
}
