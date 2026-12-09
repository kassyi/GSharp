#nullable enable
using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>The launch helpers of the tests of <see cref="ElementBoundsKernels"/>.</summary>
public abstract class ElementBoundsTestBase : TranspilerTestBase
{
    // The release CUDA build does not check an index (semantics charter: it keeps three checks); the checked build
    // checks it as C# does
    protected void SkipOnReleaseCuda() =>
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not check the index; the checked build does and keeps the context usable.");

    protected void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
