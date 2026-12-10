using System;

namespace Kassyi.GSharp.Core;

// A stand-in for the Core Gpu type, compiled on its own: mbarrier and asynchronous copy members that the real Gpu type
// does not have, which the prefixes of DeviceIntrinsicEffects.IsAddressIntrinsic must still match, and members of those
// prefixes that take no address
public static class Gpu
{
    public static void CopyAsyncBulk(ref int destination, in int source)
    {
    }

    public static unsafe void CopyAsyncRaw(int* destination, int* source)
    {
    }

    public static void MBarrierPendingCount(ulong state)
    {
    }

    public static void MBarrierArriveExpectTx(ref ulong barrier, uint bytes)
    {
    }

    public static bool MBarrierTryWait(ref ulong barrier, uint phase) => true;

    public static void CopyAsyncCommitGroup()
    {
    }

    public static void CopyAsyncSpan(Span<int> destination, ReadOnlySpan<int> source)
    {
    }

    public static void CopyAsyncGeneric<T>(T destination)
        where T : allows ref struct
    {
    }

    public static void CopyAsyncNint(nint destination)
    {
    }
}
