using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// The address of a member of an element of the pointer of fixed over a string is a pointer into the string: a store
// through it changes the interned string, as a store through p[i] does
public static unsafe partial class FixedStringMemberAddressKernels
{
    public struct MemberPair
    {
        public short A;
        public short B;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MemberAddressStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            short* q = &((MemberPair*)p)[0].A;
            *q = 1;
            data[0] = p[0];
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MemberAddressThroughIndirectionStoreKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            short* q = &(*(MemberPair*)p).B;
            *q = 2;
            data[0] = p[0];
        }
    }

    // Reads: the address of a member that is only read, and the member read of the element, build without a diagnostic
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MemberAddressReadKernel(int[] data)
    {
        fixed (char* p = "abc")
        {
            MemberPair* pair = (MemberPair*)p;
            short* q = &pair[0].A;
            data[0] = *q + pair[0].A + (*pair).B;
        }
    }
}
