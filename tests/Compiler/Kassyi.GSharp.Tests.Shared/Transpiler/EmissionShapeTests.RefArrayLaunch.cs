namespace Kassyi.GSharp.Tests.Shared.Transpiler;

// The launchers of a kernel with a ref or out array parameter that the kernel may assign take the error of the launch
// without throwing it, give the caller what the kernel assigned, and throw the error last; an out array keeps the value
// it had until the kernel's C# execution is past, and its slot starts as the unassigned marker; each empty array of a
// CUDA launch has the launch's address of that object (TestCases/Transpiler/Emission/RefArrayLaunchShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    private const string RefArrayShapes = "RefArrayLaunchShapeKernels";
    private const string Records = "global::Kassyi.GSharp.Runtime.Aot.LaunchErrorRecords.";
    private const string Failure = "__gsharp_launch_failure";
    private const string OwnEmptyArrays = "(__gsharp_empty_arrays ??= new global::Kassyi.GSharp.Runtime.Interop.EmptyArrayAddresses())";
    private const string TableEmptyArrays = "__gsharp_device_arrays.EmptyArrays";

    // else if (<name> is not null) __gsharp_proxy_<ordinal>[0] = <table>.AddressOf(<name>, hStream);
    private static string EmptyAddress(string table, string name, int ordinal) =>
        $"else if ({name} is not null) __gsharp_proxy_{ordinal}[0] = {table}.AddressOf({name}, hStream);";

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LaunchSlotKernel", "a = __gsharp_assigned_2;", false)]
    [InlineData("LaunchSlotKernelPtr", "a = (*(", false)]
    [InlineData("LaunchSlotKernel", "a = __gsharp_assigned_2;", true)]
    [InlineData("LaunchSlotKernelPtr", "a = (*(", true)]
    public void CudaLauncherWithSlots_TakesTheErrorAndThrowsItAfterTheAssignments(string name, string assignment,
        bool isCheckedBuild)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda", isCheckedBuild: isCheckedBuild), name).ToString();

        // The checked build synchronizes and reads in one call, which does neither while the stream is captured; every
        // launcher with a slot declares the failure that the resolution and the rethrow name, in either build
        // and reads the abort word of its launch with the function (LaunchErrorRecords.TakeLaunchError)
        const string Function = "__gsharp_hfunc, \"RefArrayLaunchShapeKernels.SlotKernel\"";
        var takeCall = isCheckedBuild
            ? $"SynchronizeAndTakeLaunchError(hStream, __gsharp_epoch, {Function})"
            : $"TakeLaunchError(__gsharp_epoch, hStream, {Function})";
        var take = $"global::System.Exception? {Failure} = {Records}{takeCall};";
        var rethrow = $"if ({Failure} is not null) throw {Failure};";
        Assert.Contains(take, launcher, StringComparison.Ordinal);
        Assert.Contains(rethrow, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfLaunchError", launcher, StringComparison.Ordinal);
        var readBack = launcher.IndexOf("cuMemcpyDtoHAsync_v2((global::System.IntPtr)__gsharp_back_", StringComparison.Ordinal);
        Assert.True(readBack >= 0, "The launcher does not copy the slots back.");
        Assert.True(readBack < launcher.IndexOf(take, StringComparison.Ordinal),
            "The error is taken before the slots are read back.");
        var assigned = launcher.IndexOf(assignment, launcher.IndexOf(take, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(assigned >= 0 && assigned < launcher.IndexOf(rethrow, StringComparison.Ordinal),
            "The error is thrown before the caller's variable is assigned.");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaLauncherWithSlots_AFailedKernelLeavesWhatNoArgumentExplainsAsItWas()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString();

        // An array that no argument explains may still be an empty array of the launch's table (a struct's field)
        const string EmptyArrayAt = " = global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.EmptyArrayAt<";
        Assert.Contains($"__gsharp_assigned_2{EmptyArrayAt}global::System.Int32>(__gsharp_empty_arrays, ", launcher,
            StringComparison.Ordinal);
        Assert.Contains(
            $"?? ({Failure} is null ? throw global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"a\") : a);",
            launcher, StringComparison.Ordinal);
        Assert.Contains($"__gsharp_assigned_3{EmptyArrayAt}global::System.Single>(__gsharp_empty_arrays, ", launcher,
            StringComparison.Ordinal);
        Assert.Contains(
            $"?? ({Failure} is null ? throw global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"dst\") : __gsharp_prior_3);",
            launcher, StringComparison.Ordinal);
        Assert.Contains(
            $"__gsharp_assigned_3 = {Failure} is null ? throw global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.OutNotAssigned(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"dst\") : __gsharp_prior_3;",
            launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_prior_2", launcher, StringComparison.Ordinal);
    }

    // The out array keeps its value through the C# execution of the kernel and is cleared after it; its proxy is the
    // unassigned marker, and the empty arrays of the launch have addresses of their own
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaLauncherWithSlots_OutArrayKeepsItsValueUntilTheCSharpExecutionIsPast()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString();

        var skipInit = launcher.IndexOf("global::System.Runtime.CompilerServices.Unsafe.SkipInit(out dst);", StringComparison.Ordinal);
        var prior = launcher.IndexOf("global::System.Single[] __gsharp_prior_3 = dst;", StringComparison.Ordinal);
        var execution = launcher.IndexOf("KernelExecution.CSharp", StringComparison.Ordinal);
        var cleared = launcher.IndexOf("dst = default;", StringComparison.Ordinal);
        var scope = launcher.IndexOf("CudaContextScope __gsharp", StringComparison.Ordinal);
        Assert.True(skipInit >= 0 && skipInit < prior && prior < execution && execution < cleared && cleared < scope,
            "SkipInit, the saved value, the C# execution, the clearing and the launch are not in this order.");
        Assert.Contains("__gsharp_proxy_3[0] = (global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.UnassignedArrayData;",
            launcher, StringComparison.Ordinal);

        // Each array starts as null and, when it is empty, takes the launch's address of its object after the size
        // test; the out array's marker follows, so that it replaces the address of a cleared variable
        foreach (var (name, ordinal) in ((string, int)[])[("first", 0), ("second", 1), ("a", 2), ("dst", 3)])
        {
            var start = launcher.IndexOf($"__gsharp_proxy_{ordinal}[0] = global::System.IntPtr.Zero;", StringComparison.Ordinal);
            var size = launcher.IndexOf($"if (__gsharp_size_{ordinal} > 0)", StringComparison.Ordinal);
            var empty = launcher.IndexOf(EmptyAddress(OwnEmptyArrays, name, ordinal), StringComparison.Ordinal);
            Assert.True(start >= 0 && size > start && empty > size, $"{name}: null, size test and empty address are not in this order.");
        }

        var dstEmpty = launcher.IndexOf(EmptyAddress(OwnEmptyArrays, "dst", 3), StringComparison.Ordinal);
        Assert.True(launcher.IndexOf("__gsharp_proxy_3[0] = (global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.UnassignedArrayData;",
            StringComparison.Ordinal) > dstEmpty, "The unassigned marker does not follow the empty address of the out array.");
        Assert.Contains("global::Kassyi.GSharp.Runtime.Interop.EmptyArrayAddresses? __gsharp_empty_arrays = null;", launcher,
            StringComparison.Ordinal);
        Assert.Contains("__gsharp_empty_arrays?.Free(hStream);", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("EmptyArrayData", launcher, StringComparison.Ordinal);
    }

    // A failure before the kernel ran gives the out variable the value it had: the guard opens after the clearing and ends
    // where the launcher gives the caller what the kernel left, before the first assignment; the managed run ends it too
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithSlots_OutArray_GivesTheVariableItsValueBackOnAFailureBeforeTheKernelRan(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchSlotKernel").ToString();

        const string Pending = "__gsharp_out_pending";
        var cleared = launcher.IndexOf("dst = default;", StringComparison.Ordinal);
        var declared = launcher.IndexOf($"bool {Pending} = true;\ntry\n", StringComparison.Ordinal);
        Assert.True(cleared >= 0 && declared > cleared, "The guard does not open after the clearing of the out variable.");
        var catchStart = launcher.IndexOf(
            $"catch (global::System.Exception) when ({Pending})\n{{\ndst = __gsharp_prior_3;\nthrow;\n}}",
            StringComparison.Ordinal);
        Assert.True(catchStart > declared, "The failure before the kernel ran does not give the variable its value back.");
        var take = launcher.IndexOf($"global::System.Exception? {Failure} =", StringComparison.Ordinal);
        var end = launcher.IndexOf($"{Pending} = false;\na = __gsharp_assigned_2;", StringComparison.Ordinal);
        Assert.True(take > declared && end > take && end < catchStart,
            "The guard does not end between the take of the error and the first assignment.");
        Assert.Equal(dialect == "Cpu" ? 2 : 1, CountOccurrences(launcher, $"{Pending} = false;"));
        if (dialect == "Cpu")
        {
            Assert.Contains($"dst = __gsharp_prior_3;\n{Pending} = false;\n", launcher, StringComparison.Ordinal);
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda", "LaunchSlotKernelPtr")]
    [InlineData("Cpu", "LaunchSlotKernelPtr")]
    [InlineData("Cuda", "LaunchNoSlotKernel")]
    [InlineData("Cpu", "LaunchNoSlotKernel")]
    public void Launcher_WithoutAnOutArrayToClear_HasNoGuard(string dialect, string name)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), name).ToString();

        Assert.DoesNotContain("__gsharp_out_pending", launcher, StringComparison.Ordinal);
    }

    // A launch with a struct that holds arrays takes the empty arrays' addresses from its table of regions, which the
    // struct's Marshal_ uses too: one object has one address wherever it is held, at any depth, in a Nullable, in a
    // private field, with no comparison against the struct's fields in the launcher
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchHeldKernel")]
    [InlineData("LaunchHeldDeepKernel")]
    [InlineData("LaunchHeldTwinKernel")]
    [InlineData("LaunchHeldNullableFieldKernel")]
    [InlineData("LaunchHeldNullableArgumentKernel")]
    public void CudaLauncherWithAHolder_EmptyArrays_TakeTheAddressOfTheLaunchTable(string name)
    {
        var generated = Generate(RefArrayShapes, "Cuda");
        var launcher = PointerLauncher(generated, name).ToString();

        Assert.Contains(EmptyAddress(TableEmptyArrays, "first", 0), launcher, StringComparison.Ordinal);
        Assert.Contains(EmptyAddress(TableEmptyArrays, "a", 1), launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ReferenceEquals(a,", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_empty_arrays", launcher, StringComparison.Ordinal);
        Assert.Contains(
            "native.Items.Data = deviceArrays != null ? deviceArrays.EmptyAddressOf(host.Items, hStream) : " +
            "global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayData;",
            generated, StringComparison.Ordinal);
    }

    // An empty segment that a struct holds takes its address from the launch table by its array and offset, as the
    // empty arrays that structs hold do
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithAHolder_EmptySegmentField_TakesTheAddressOfTheLaunchTable()
    {
        var generated = Generate(RefArrayShapes, "Cuda");

        Assert.Contains("native.Items.Data = deviceArrays != null ? deviceArrays.EmptyViewAddressOf<", generated,
            StringComparison.Ordinal);
    }

    // The caller may pass one variable for the out array and a ref array of its type: then the variable keeps the
    // caller's array and the slot is the caller's array, which the kernel reads through the ref parameter
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithSlots_OutArrayBesideRefArray_IsClearedAndMarkedOnlyWhenItIsAnotherVariable()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchOutBesideRefKernel").ToString();

        const string NotShared = "!global::System.Runtime.CompilerServices.Unsafe.AreSame(ref dst, ref source)";
        Assert.Contains($"if ({NotShared}) dst = default;", launcher, StringComparison.Ordinal);
        Assert.Contains($"if ({NotShared}) __gsharp_proxy_0[0] = (global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.UnassignedArrayData;",
            launcher, StringComparison.Ordinal);
    }

    // The marker is checked before the value of a Nullable, which a kernel that assigned null leaves without one
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithSlots_OutNullable_ChecksTheUnassignedMarkerBeforeTheValue(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchNullableOutKernel").ToString();

        var marker = launcher.IndexOf("(global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.UnassignedArrayData) __gsharp_assigned_1 = ",
            StringComparison.Ordinal);
        var hasValue = launcher.IndexOf("__gsharp_assigned_1 = null;", StringComparison.Ordinal);
        Assert.True(marker >= 0 && marker < hasValue, "The marker is not checked before the value of the Nullable.");
        Assert.Contains("OutNotAssigned(\"RefArrayLaunchShapeKernels.NullableOutKernel\", \"m\") : __gsharp_prior_1;",
            launcher, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LaunchSlotKernel", "a = __gsharp_assigned_2;")]
    [InlineData("LaunchSlotKernelPtr", "a = __gsharp_slot_2;")]
    public void CpuLauncherWithSlots_TakesTheErrorAndThrowsItAfterTheAssignments(string name, string assignment)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cpu"), name).ToString();

        var take = $"global::System.Exception? {Failure} = global::Kassyi.GSharp.Runtime.Aot.CpuKernelLoader.TakeNativeError(__gsharp_module.NativeLibraryPath);";
        var rethrow = $"if ({Failure} is not null) throw {Failure};";
        Assert.Contains(take, launcher, StringComparison.Ordinal);
        Assert.Contains(rethrow, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfNativeError", launcher, StringComparison.Ordinal);
        var assigned = launcher.IndexOf(assignment, launcher.IndexOf(take, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(assigned >= 0 && assigned < launcher.IndexOf(rethrow, StringComparison.Ordinal),
            "The error is thrown before the caller's variable is assigned.");
    }

    // The managed run assigns the caller's variable itself: it gets the value it had back first; the native one is passed
    // the unassigned marker
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CpuLauncherWithSlots_ManagedRunStartsFromTheValueTheOutArrayHad()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cpu"), "LaunchSlotKernel").ToString();

        var managed = launcher.IndexOf("ShouldUseManagedExecution(", StringComparison.Ordinal);
        var restored = launcher.IndexOf("dst = __gsharp_prior_3;", managed, StringComparison.Ordinal);
        Assert.True(managed >= 0 && restored > managed, "The managed run does not restore the out array first.");
        Assert.Contains("__gsharp_slot_3 = new global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy { Data = (global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.UnassignedArrayData, Length = 0 };",
            launcher, StringComparison.Ordinal);
    }

    // A kernel with no slot gets the launchers every kernel had: the error is thrown where it is read; its empty arrays
    // take the launch's addresses all the same, since two of them are two arrays with or without a slot
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithoutSlots_KeepsThrowingTheErrorWhereItReadsIt(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchNoSlotKernel").ToString();

        Assert.DoesNotContain(Failure, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("TakeLaunchError", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("TakeNativeError", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("EmptyArrayDataStride", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("UnassignedArrayData", launcher, StringComparison.Ordinal);
        Assert.Contains(dialect == "Cuda" ? "ThrowIfLaunchError" : "ThrowIfNativeError", launcher, StringComparison.Ordinal);
        if (dialect == "Cuda")
        {
            Assert.Contains(EmptyAddress(OwnEmptyArrays, "first", 0), launcher, StringComparison.Ordinal);
            Assert.Contains(EmptyAddress(OwnEmptyArrays, "second", 1), launcher, StringComparison.Ordinal);
        }
    }
}
