namespace Kassyi.GSharp.Core;

// A stand-in for the Core Gpu type, compiled on its own: mbarrier members that the real Gpu type does not have, which the
// MBarrier prefix of DeviceIntrinsicEffects.IsAddressIntrinsic must still match, and a CopyAsync member that takes no
// address
public static class Gpu
{
    public static void MBarrierArriveExpectTx(ref ulong barrier, uint bytes)
    {
    }

    public static bool MBarrierTryWait(ref ulong barrier, uint phase) => true;

    public static void CopyAsyncCommitGroup()
    {
    }
}
