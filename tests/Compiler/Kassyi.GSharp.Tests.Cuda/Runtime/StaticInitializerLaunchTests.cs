#nullable enable
using System.Linq;
using Kernels = Kassyi.GSharp.Tests.Cuda.StaticInitializerLaunchKernels;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>
/// A launcher called from a static initializer of the class that declares it works as anywhere else. The CUDA
/// function fields of the launchers (and the fields that hold the bytes of the module of a <c>[CudaImport]</c>
/// launcher) were static fields of the generated part of the class, which initializes after the user's static
/// initializers: the launcher read a null field and threw <see cref="NullReferenceException"/> from the type
/// initializer. Reading any of the static fields below runs the initializers, so a failure of the launch surfaces as
/// <see cref="TypeInitializationException"/> from the test.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StaticInitializerLaunchTests
{
    // s[i] = i * 2654435761 + 12345 of dynamic_shared_memory_module_kernel.cu, and output[t] is the sum of
    // s[n - 1 - j] for j = t, t + blockDim, ...; with n equal to the block size that is the one element s[n - 1 - t]
    private static uint ModuleValue(int thread) =>
        (uint)(StaticInitializerModuleImport.Count - 1 - thread) * 2654435761u + 12345u;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void KernelLauncher_CalledFromAStaticInitializer_WritesTheKernelValues()
    {
        Assert.Equal(Enumerable.Range(1, Kernels.Count).ToArray(), Kernels.Values);
    }

    // The in value is a copy of the variable: the write of the ref parameter does not reach it
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void KernelLauncher_SeparateArgumentsFromAStaticInitializer_RunsTheByValueForm()
    {
        Assert.Equal(new StaticInitializerByAddressOutcome(5, 15), Kernels.SeparateOutcome);
    }

    // The in value is a reference to the variable that the ref parameter writes, as in C#
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void KernelLauncher_AliasedArgumentsFromAStaticInitializer_RunsTheByAddressForm()
    {
        Assert.Equal(new StaticInitializerByAddressOutcome(15, 15), Kernels.AliasedOutcome);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ModuleLauncher_CalledFromAStaticInitializer_WritesTheKernelValues()
    {
        var expected = Enumerable.Range(0, StaticInitializerModuleImport.Count).Select(ModuleValue).ToArray();

        Assert.Equal(expected, StaticInitializerModuleImport.Output);
    }
}
