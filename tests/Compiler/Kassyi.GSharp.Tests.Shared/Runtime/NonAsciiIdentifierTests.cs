using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// A user name with a character outside ASCII reaches the native build and the CUDA build as ASCII: MSVC and nvcc read a
/// source file in the code page of the machine (932 in Japan, 1252 on the CI runners), not in UTF-8, so the UTF-8 bytes
/// of a name were read as other characters and the build failed (#2579 (A non-ASCII identifier in device code fails the
/// native build on Windows code pages other than UTF-8)). The kernels of this class fail to build on such a machine
/// without the fix.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class NonAsciiIdentifierTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Kernel_NonAsciiNames_GivesTheCSharpResult(bool forceManaged)
    {
        var o = new int[2];

        Run(forceManaged, () => NonAsciiIdentifierKernels.LaunchNonAsciiNamesKernel(o, blockDimX: 1));

        // (7 + 3) * 2 * 1000 + (7 + 3) and 3 * 3
        Assert.Equal([20010, 9], o);
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
