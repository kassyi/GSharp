#nullable enable
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// Unit tests for the lookup that turns an array a kernel assigned back into an array of the launch
/// (<see cref="HeldArrayResolution"/> over <see cref="DeviceArrayRegions"/> and <see cref="HostArrayRegions"/>). The
/// addresses are plain numbers: nothing is copied or dereferenced.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class HeldArrayResolutionTests
{
    private const int First = 0x10000;
    private const int Second = 0x20000;

    private static HostArrayRegions HostRegions(int[] first, int[] second)
    {
        var regions = new HostArrayRegions();
        regions.Record(first, First);
        regions.Record(second, Second);
        return regions;
    }

    private static DeviceArrayRegions DeviceRegions(int[] first, int[] second)
    {
        var regions = new DeviceArrayRegions();
        regions.AddShared(first, First);
        regions.AddShared(second, Second);
        return regions;
    }

    public static TheoryData<bool> Dialects() => new() { false, true };

    private static ILaunchArrayRegions Regions(bool cuda, int[] first, int[] second) =>
        cuda ? DeviceRegions(first, second) : HostRegions(first, second);

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Dialects))]
    public void Resolve_WholeSecondArray_ReturnsIt(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        var found = HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(Second, 2), sizeof(int), first, "S.F");

        Assert.Same(second, found);
        regions.ThrowIfUnresolved("K.M");
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void Resolve_SliceOfAnArray_KeepsTheFieldAndReportsIt(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        // A T[] field cannot hold a slice: elements 1 and 2 of first are no array of the launch
        var found = HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + sizeof(int), 2), sizeof(int),
            second, "S.F");

        Assert.Same(second, found);
        var error = Assert.Throws<InvalidOperationException>(() => regions.ThrowIfUnresolved("K.M"));
        Assert.Equal(
            "G#: kernel 'K.M' assigned to the field 'S.F' of a struct argument an array that is not one of the " +
            "launch's arrays; the device cannot create an array for the caller.",
            error.Message);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(Dialects))]
    public void Resolve_AddressOfNoArray_KeepsTheFieldAndReportsTheFirstField(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        Assert.Same(first, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(0x90000, 1), sizeof(int), first, "S.A"));
        Assert.Same(second, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(0x91000, 1), sizeof(int), second, "S.B"));

        var error = Assert.Throws<InvalidOperationException>(() => regions.ThrowIfUnresolved("K.M"));
        Assert.Contains("'S.A'", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void Resolve_NullArray_ReturnsNull(bool cuda)
    {
        int[] first = [1, 2, 3];
        var regions = Regions(cuda, first, [4]);

        Assert.Null(HeldArrayResolution.Resolve(regions, default, sizeof(int), first, "S.F"));
        regions.ThrowIfUnresolved("K.M");
    }

    // Without the launch's arrays (a hand-written Unmarshal_ call) a reassigned field cannot be resolved: it throws
    // instead of keeping the old array
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Resolve_NoRegions_Throws()
    {
        int[] first = [1, 2, 3];

        var error = Assert.Throws<InvalidOperationException>(() =>
            HeldArrayResolution.Resolve(null, new GSharpArrayProxy(Second, 2), sizeof(int), first, "S.F"));
        Assert.Contains("'S.F'", error.Message, StringComparison.Ordinal);
    }

    // Without the launch's arrays, a field of another length copies nothing back (no address) and counts as reassigned
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DataBefore_NoRegionsAndAnotherLength_IsZero()
    {
        int[] first = [1, 2, 3];

        Assert.Equal(IntPtr.Zero, HeldArrayResolution.DataBefore(null, first, new GSharpArrayProxy(Second, 1)));
        Assert.Equal((IntPtr)Second, HeldArrayResolution.DataBefore(null, first, new GSharpArrayProxy(Second, 3)));
        Assert.True(HeldArrayResolution.IsReassigned(null, first, new GSharpArrayProxy(Second, 1)));
    }

    // Only CUDA has one address for every empty array; on the CPU an empty array that is no array of the launch is a
    // real miss
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Resolve_UnknownEmptyArray_IsAnEmptyArrayOnCudaAndReportedOnTheCpu()
    {
        int[] first = [1, 2, 3];
        var device = DeviceRegions(first, [4]);
        var host = HostRegions(first, [4]);

        Assert.Empty(Assert.IsType<int[]>(
            HeldArrayResolution.Resolve(device, new GSharpArrayProxy(GSharpArrayProxy.EmptyArrayData, 0), sizeof(int),
                first, "S.F")));
        device.ThrowIfUnresolved("K.M");

        Assert.Same(first, HeldArrayResolution.Resolve(host, new GSharpArrayProxy(0x90000, 0), sizeof(int), first, "S.F"));
        Assert.Throws<InvalidOperationException>(() => host.ThrowIfUnresolved("K.M"));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void TryFindHeld_SliceAtTheEnd_FindsTheArrayAtItsOffset(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        Assert.True(HeldArrayResolution.TryFindHeld<int>(regions, new GSharpArrayProxy(First + 2 * sizeof(int), 1),
            sizeof(int), out var array, out var offset));
        Assert.Same(first, array);
        Assert.Equal(2, offset);

        // One element past the end lies in no array
        Assert.False(HeldArrayResolution.TryFindHeld<int>(regions, new GSharpArrayProxy(First + 2 * sizeof(int), 2),
            sizeof(int), out _, out _));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void TryFindHeld_OtherElementType_FindsNothing(bool cuda)
    {
        int[] first = [1, 2, 3];
        var regions = Regions(cuda, first, [4]);

        Assert.False(HeldArrayResolution.TryFindHeld<float>(regions, new GSharpArrayProxy(First, 3), sizeof(float),
            out _, out _));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Dialects))]
    public void IsReassigned_SameAddressAndLength_IsFalseOtherwiseTrue(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        Assert.False(HeldArrayResolution.IsReassigned(regions, first, new GSharpArrayProxy(First, 3)));
        Assert.True(HeldArrayResolution.IsReassigned(regions, first, new GSharpArrayProxy(Second, 2)));
        // The same address with another length is another array (a T[] field holds no slice)
        Assert.True(HeldArrayResolution.IsReassigned(regions, first, new GSharpArrayProxy(First, 2)));
        Assert.True(HeldArrayResolution.IsReassigned(regions, null, new GSharpArrayProxy(First, 3)));
    }

    // Two fields that hold one converted array pass the kernel a shadow each: each field's write-back reads its own
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DataBefore_ArrayRecordedTwice_IsTheAddressTheFieldHolds()
    {
        int[] shared = [1, 2];
        var regions = new HostArrayRegions();
        regions.Record(shared, First);
        regions.Record(shared, Second);

        Assert.Equal((IntPtr)Second, HeldArrayResolution.DataBefore(regions, shared, new GSharpArrayProxy(Second, 2)));
        Assert.Equal((IntPtr)First, HeldArrayResolution.DataBefore(regions, shared, new GSharpArrayProxy(First, 2)));
        // Another array in the field: the first address the launch recorded
        Assert.Equal((IntPtr)First, HeldArrayResolution.DataBefore(regions, shared, new GSharpArrayProxy(0x90000, 1)));
    }

    // A converted array is walked once per launch, recorded or not: a second walk would read elements whose array
    // fields the first walk already assigned
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ClaimCopyBack_RecordedAndUnrecordedArrays_GrantsOneClaimEach()
    {
        int[] recorded = [1, 2];
        int[] unrecorded = [3];
        var regions = new HostArrayRegions();
        regions.Record(recorded, First);

        Assert.True(HeldArrayResolution.ClaimCopyBack(regions, recorded));
        Assert.False(HeldArrayResolution.ClaimCopyBack(regions, recorded));
        Assert.True(HeldArrayResolution.ClaimCopyBack(regions, unrecorded));
        Assert.False(HeldArrayResolution.ClaimCopyBack(regions, unrecorded));
    }

    // A claim made before the array is recorded stays made after it is
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ClaimCopyBack_ArrayRecordedAfterItsClaim_GrantsNoSecondClaim()
    {
        int[] array = [1, 2];
        var regions = new HostArrayRegions();

        Assert.True(HeldArrayResolution.ClaimCopyBack(regions, array));
        regions.Record(array, First);
        regions.Record(array, First + 8);
        Assert.False(HeldArrayResolution.ClaimCopyBack(regions, array));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DataBefore_EmptyArrayOnCuda_IsTheEmptyArrayAddress()
    {
        var regions = new DeviceArrayRegions();

        Assert.Equal((IntPtr)GSharpArrayProxy.EmptyArrayData,
            HeldArrayResolution.DataBefore(regions, Array.Empty<int>(), new GSharpArrayProxy(Second, 2)));
    }
}
