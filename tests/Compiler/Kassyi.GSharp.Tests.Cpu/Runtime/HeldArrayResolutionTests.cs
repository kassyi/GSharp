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
    // [WHY] Above every address ManyRegions gives (First + i * 0x100 for each of its arrays; ManyRegions asserts it),
    // with room for Second + 0x100: an array a test records at Second is never at the address of a ManyRegions array,
    // so a test that adds one after a lookup misses in the index when the index is not kept up to date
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

    // More arrays than a launch scans: the lookups go through the index by address
    private const int Many = 12;

    private static ILaunchArrayRegions ManyRegions(bool cuda, int[][] arrays)
    {
        Assert.True(First + arrays.Length * 0x100 <= Second,
            $"{arrays.Length} arrays from First reach Second; move Second above them");
        if (cuda)
        {
            var device = new DeviceArrayRegions();
            for (var i = 0; i < arrays.Length; i++)
            {
                device.AddShared(arrays[i], First + i * 0x100);
            }

            return device;
        }

        var host = new HostArrayRegions();
        for (var i = 0; i < arrays.Length; i++)
        {
            host.Record(arrays[i], First + i * 0x100);
        }

        return host;
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void Resolve_ManyArraysInReverse_ReturnsEachArray(bool cuda)
    {
        var arrays = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        var regions = ManyRegions(cuda, arrays);

        for (var i = Many - 1; i >= 0; i--)
        {
            var found = HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + i * 0x100, i + 1), sizeof(int),
                arrays[0], "S.F");
            Assert.Same(arrays[i], found);
        }

        regions.ThrowIfUnresolved("K.M");
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(Dialects))]
    public void Resolve_ManyArraysAndAnotherLengthOrAddress_KeepsTheFieldAndReportsIt(bool cuda)
    {
        var arrays = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        var regions = ManyRegions(cuda, arrays);

        // The address of the fourth array with its length less one, then an address inside it
        Assert.Same(arrays[0], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 3 * 0x100, 3),
            sizeof(int), arrays[0], "S.A"));
        Assert.Same(arrays[0], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 3 * 0x100 + 4, 1),
            sizeof(int), arrays[0], "S.B"));

        var error = Assert.Throws<InvalidOperationException>(() => regions.ThrowIfUnresolved("K.M"));
        Assert.Contains("'S.A'", error.Message, StringComparison.Ordinal);
    }

    // Two arrays at one address, the first of another element type: the lookup still finds the second
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, Many)]
    [InlineData(true, Many)]
    public void Resolve_OtherElementTypeFirstAtTheAddress_ReturnsTheArrayOfTheFieldType(bool cuda, int count)
    {
        var arrays = Enumerable.Range(0, count).Select(static i => new int[i + 1]).ToArray();
        var regions = ManyRegions(cuda, arrays);
        float[] other = [1, 2, 3];
        if (regions is DeviceArrayRegions device)
        {
            device.AddShared(other, First);
        }
        else
        {
            ((HostArrayRegions)regions).Record(other, First);
        }

        Assert.Same(other, HeldArrayResolution.Resolve<float>(regions, new GSharpArrayProxy(First, 3), sizeof(float), null,
            "S.F"));
        regions.ThrowIfUnresolved("K.M");
    }

    // A converted array that two holders pinned separately among many arrays: each field reads its own shadow
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void DataBefore_ArrayRecordedTwiceAmongMany_IsTheAddressTheFieldHolds()
    {
        int[] shared = [1, 2];
        var regions = new HostArrayRegions();
        regions.Record(shared, First);
        for (var i = 1; i < Many; i++)
        {
            regions.Record(new int[1], First + i * 0x100);
        }

        regions.Record(shared, Second);

        Assert.Equal((IntPtr)Second, HeldArrayResolution.DataBefore(regions, shared, new GSharpArrayProxy(Second, 2)));
        // The address of another array of the launch: the first address recorded for this one
        Assert.Equal((IntPtr)First,
            HeldArrayResolution.DataBefore(regions, shared, new GSharpArrayProxy(First + 0x100, 1)));
    }

    // An array recorded after a lookup built the index is found as well
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Resolve_ArrayRecordedAfterALookup_ReturnsIt()
    {
        var arrays = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        var regions = (HostArrayRegions)ManyRegions(cuda: false, arrays);
        Assert.Same(arrays[1], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 0x100, 2), sizeof(int),
            arrays[0], "S.F"));

        int[] late = [7, 8];
        regions.Record(late, Second);
        regions.Record(late, Second + 0x100);

        Assert.Same(late, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(Second + 0x100, 2), sizeof(int),
            arrays[0], "S.F"));
        Assert.Equal((IntPtr)(Second + 0x100),
            HeldArrayResolution.DataBefore(regions, late, new GSharpArrayProxy(Second + 0x100, 2)));
        regions.ThrowIfUnresolved("K.M");
    }

    // CUDA: an array given a region after a lookup built the index is found as well, by Add and by AddShared
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Resolve_ArrayAddedAfterALookupOnCuda_ReturnsIt()
    {
        var arrays = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        var regions = (DeviceArrayRegions)ManyRegions(cuda: true, arrays);
        Assert.Same(arrays[1], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 0x100, 2), sizeof(int),
            arrays[0], "S.F"));

        int[] added = [7, 8];
        int[] shared = [9];
        // [WHY] Add records Second as a region the table owns; DeviceArrayRegions is sealed and declares no finalizer
        // and no Dispose, and the test never calls Free, so nothing ever passes the made-up address to the driver
        regions.Add(added, Second);
        regions.AddShared(shared, Second + 0x100);

        Assert.Same(added, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(Second, 2), sizeof(int), arrays[0],
            "S.F"));
        Assert.Same(shared, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(Second + 0x100, 1), sizeof(int),
            arrays[0], "S.F"));
        regions.ThrowIfUnresolved("K.M");
    }

    // CUDA: a table freed after a launch and used for another finds the arrays of the second launch only
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Resolve_TableUsedAgainAfterFree_ReturnsTheArraysOfTheSecondLaunch()
    {
        var first = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        var regions = (DeviceArrayRegions)ManyRegions(cuda: true, first);
        Assert.Same(first[3], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 3 * 0x100, 4),
            sizeof(int), first[0], "S.F"));

        // Only shared regions were recorded, so Free releases nothing on the device
        regions.Free(IntPtr.Zero);
        // [WHY] The second launch's arrays have the shapes and addresses of the first's: an index kept from before Free
        // then hands back first[3], which passes the type and length checks, so only the identity can catch it
        var second = Enumerable.Range(0, Many).Select(static i => new int[i + 1]).ToArray();
        for (var i = 0; i < Many; i++)
        {
            regions.AddShared(second[i], First + i * 0x100);
        }

        Assert.Same(second[3], HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(First + 3 * 0x100, 4),
            sizeof(int), second[0], "S.F"));
        regions.ThrowIfUnresolved("K.M");
    }

    // Two equal arrays at one address (two empty arrays): the first recorded wins, whether the launch scans its few
    // arrays or looks the address up in the index. The generated launchers never record such a pair (the CPU pins
    // each empty array at an address of its own, CUDA gives them no region); the test pins that the scan and the
    // index agree on it
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, Many)]
    [InlineData(true, Many)]
    public void Resolve_TwoEmptyArraysAtOneAddress_ReturnsTheFirstRecorded(bool cuda, int others)
    {
        var arrays = Enumerable.Range(0, others).Select(static i => new int[i + 1]).ToArray();
        var regions = ManyRegions(cuda, arrays);
        var first = new int[0];
        var second = new int[0];
        if (regions is DeviceArrayRegions device)
        {
            device.AddShared(first, Second);
            device.AddShared(second, Second);
        }
        else
        {
            var host = (HostArrayRegions)regions;
            host.Record(first, Second);
            host.Record(second, Second);
        }

        Assert.Same(first, HeldArrayResolution.Resolve<int>(regions, new GSharpArrayProxy(Second, 0), sizeof(int), [1],
            "S.F"));
        regions.ThrowIfUnresolved("K.M");
    }

    // No array has elements of size zero: such a value is reported, whatever lies at its address
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(Dialects))]
    public void Resolve_ElementSizeZero_KeepsTheFieldAndReportsIt(bool cuda)
    {
        int[] first = [1, 2, 3];
        int[] second = [4, 5];
        var regions = Regions(cuda, first, second);

        Assert.Same(first, HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(Second, 2), 0, first, "S.F"));
        Assert.Throws<InvalidOperationException>(() => regions.ThrowIfUnresolved("K.M"));
    }

    // Up to the number of arrays a launch scans, a lookup allocates nothing; past it, the first lookup builds the index.
    // A lookup that always scans, or always indexes, gives the same answers, so this, and not a value, tells them apart
    // outside the Benchmark category (HeldArrayResolutionBenchmarkTests measures the time)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, HostArrayRegions.ScanLimit, false)]
    [InlineData(true, DeviceArrayRegions.ScanLimit, false)]
    [InlineData(false, HostArrayRegions.ScanLimit + 1, true)]
    [InlineData(true, DeviceArrayRegions.ScanLimit + 1, true)]
    public void Resolve_FirstLookup_BuildsTheIndexOnlyPastTheArraysAScanCovers(bool cuda, int count, bool builds)
    {
        var last = count - 1;
        var proxy = new GSharpArrayProxy(First + last * 0x100, count);
        // The first call of a path may allocate while the runtime prepares it, so the same lookup runs first on a table
        // of the same size; its result shows that it went through the lookup
        var warm = Enumerable.Range(0, count).Select(static i => new int[i + 1]).ToArray();
        Assert.Same(warm[last], HeldArrayResolution.Resolve(ManyRegions(cuda, warm), proxy, sizeof(int), warm[0], "S.F"));
        var arrays = Enumerable.Range(0, count).Select(static i => new int[i + 1]).ToArray();
        var regions = ManyRegions(cuda, arrays);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var found = HeldArrayResolution.Resolve(regions, proxy, sizeof(int), arrays[0], "S.F");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Same(arrays[last], found);
        Assert.True(builds ? allocated > 0 : allocated == 0, $"The first lookup allocated {allocated} bytes");
    }
}
