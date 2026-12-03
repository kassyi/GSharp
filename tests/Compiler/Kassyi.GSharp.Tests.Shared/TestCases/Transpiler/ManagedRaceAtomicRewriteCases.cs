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

    [GpuDeviceFunction]
    public static void CompareExchangeLocationLast(int[] a) =>
        Interlocked.CompareExchange(comparand: 2, value: 8, location1: ref a[0]);
}
