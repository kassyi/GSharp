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
        var takeCall = isCheckedBuild
            ? "SynchronizeAndTakeLaunchError(hStream, __gsharp_epoch)"
            : "TakeLaunchError(__gsharp_epoch)";
        var take = $"global::System.Exception? {Failure} = {Records}{takeCall};";
        var rethrow = $"if ({Failure} is not null) throw {Failure};";
        Assert.Contains(take, launcher, StringComparison.Ordinal);
        Assert.Contains(rethrow, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfLaunchError", launcher, StringComparison.Ordinal);
        Assert.True(launcher.IndexOf("cuMemcpyDtoHAsync_v2((global::System.IntPtr)__gsharp_back_", StringComparison.Ordinal)
            < launcher.IndexOf(take, StringComparison.Ordinal), "The error is taken before the slots are read back.");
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

        // Each empty argument: the first at the address everyone had, the others one stride further per parameter
        const string Empty = "global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayData";
        Assert.Contains($"__gsharp_proxy_0[0] = global::Kassyi.GSharp.Runtime.Interop.ArrayPinning.IsNull(first) ? global::System.IntPtr.Zero : (global::System.IntPtr){Empty};",
            launcher, StringComparison.Ordinal);
        foreach (var ordinal in (int[])[1, 2])
        {
            Assert.Contains($"(global::System.IntPtr){Empty} + global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayDataStride * {ordinal};",
                launcher, StringComparison.Ordinal);
        }

        Assert.Contains($"(global::System.IntPtr){Empty} + global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy.EmptyArrayDataStride * 3;",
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
