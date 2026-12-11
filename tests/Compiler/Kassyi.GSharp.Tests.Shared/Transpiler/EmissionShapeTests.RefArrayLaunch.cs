namespace Kassyi.GSharp.Tests.Shared.Transpiler;

// The launchers of a kernel with a ref or out array parameter that the kernel may assign take the error of the launch
// without throwing it, give the caller what the kernel assigned, and throw the error last; an out array keeps the value
// it had until the kernel's C# execution is past, and its slot starts as the unassigned marker; each empty argument of a
// CUDA launch has an address of its own (TestCases/Transpiler/Emission/RefArrayLaunchShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    private const string RefArrayShapes = "RefArrayLaunchShapeKernels";
    private const string Records = "global::Kassyi.GSharp.Runtime.Aot.LaunchErrorRecords.";
    private const string Failure = "__gsharp_launch_failure";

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

        Assert.Contains(
            $"__gsharp_assigned_2 = {Failure} is null ? throw global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"a\") : a;",
            launcher, StringComparison.Ordinal);
        Assert.Contains(
            $"__gsharp_assigned_3 = {Failure} is null ? throw global::Kassyi.GSharp.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"dst\") : __gsharp_prior_3;",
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

        // Each empty argument: one stride further per parameter, from one stride (the plain address is left to the arrays
        // that a struct argument holds)
        const string Empty = "global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayData";
        Assert.Contains($"__gsharp_proxy_0[0] = global::Kassyi.GSharp.Runtime.Interop.ArrayPinning.IsNull(first) ? global::System.IntPtr.Zero : (global::System.IntPtr){Empty} + global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayDataStride * 1;",
            launcher, StringComparison.Ordinal);
        foreach (var ordinal in (int[])[2, 3, 4])
        {
            Assert.Contains($"(global::System.IntPtr){Empty} + global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayDataStride * {ordinal};",
                launcher, StringComparison.Ordinal);
        }

        Assert.DoesNotContain($"(global::System.IntPtr){Empty};", launcher, StringComparison.Ordinal);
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

    // The array that a struct argument holds has the plain empty address, which no other argument has, and an empty array
    // of the launch that is that array takes it before it takes the address of an earlier parameter: the first parameter
    // too
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithSlots_EmptyArrayThatAStructHolds_TakesThePlainEmptyAddress()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchHeldKernel").ToString();

        const string Prefix = "global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.";
        const string Plain = "(global::System.IntPtr)" + Prefix + "EmptyArrayData;";
        foreach (var (name, ordinal) in ((string, int)[])[("first", 0), ("a", 1)])
        {
            var held = launcher.IndexOf($"else if ({name} is not null && global::System.Object.ReferenceEquals({name}, holder.Items)) __gsharp_proxy_{ordinal}[0] = {Plain}",
                StringComparison.Ordinal);
            Assert.True(held >= 0, $"The held array is not tested for {name}.");
            var address = launcher.IndexOf($"__gsharp_proxy_{ordinal}[0] = global::Kassyi.GSharp.Runtime.Interop.ArrayPinning.IsNull({name})",
                StringComparison.Ordinal);
            Assert.True(address >= 0, $"The address of {name} is not set where this test looks for it.");
            Assert.True(held > address, "The held array is tested before the address of the parameter is set.");
        }

        // Before the earlier parameters, whose address is one stride per parameter
        var heldA = launcher.IndexOf("ReferenceEquals(a, holder.Items)) __gsharp_proxy_1[0] = ", StringComparison.Ordinal);
        var earlier = launcher.IndexOf(
            $"else if (a is not null && global::System.Object.ReferenceEquals(a, first)) __gsharp_proxy_1[0] = (global::System.IntPtr){Prefix}EmptyArrayData + {Prefix}EmptyArrayDataStride * 1;",
            StringComparison.Ordinal);
        Assert.True(heldA >= 0 && earlier > heldA, "The held array is not tested before the earlier parameters.");
        Assert.DoesNotContain("holder", PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString(),
            StringComparison.Ordinal);
    }

    // Two fields of one struct type are two paths: the walk stops at a struct that is on the path above it, not at one it
    // has met on another branch
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithSlots_TwoFieldsOfOneStructType_AreBothHeldPaths()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchHeldTwinKernel").ToString();

        foreach (var access in (string[])["twin.A.Items", "twin.B.Items"])
        {
            Assert.Contains($"global::System.Object.ReferenceEquals(a, {access})) __gsharp_proxy_1[0] = ",
                launcher, StringComparison.Ordinal);
        }
    }

    // A held array is named as it is written: four structs deep, after a Nullable field (?. does not read the value of
    // one without), and in a Nullable struct argument
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchHeldDeepKernel", "deep.A.B.C.Items")]
    [InlineData("LaunchHeldNullableFieldKernel", "holder.Inner?.Items")]
    [InlineData("LaunchHeldNullableArgumentKernel", "holder?.Items")]
    public void CudaLauncherWithSlots_EmptyArrayThatAStructHoldsDeepOrNullable_IsReadAsItIsWritten(string name, string access)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), name).ToString();

        Assert.Contains($"global::System.Object.ReferenceEquals(a, {access})) __gsharp_proxy_1[0] = (global::System.IntPtr)global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayData;",
            launcher, StringComparison.Ordinal);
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

    // A kernel with no slot gets the launchers every kernel had: the error is thrown where it is read, and the empty
    // arrays keep the one address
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
    }
}
