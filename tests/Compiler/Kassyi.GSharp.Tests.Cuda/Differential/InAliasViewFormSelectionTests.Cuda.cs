#nullable enable
using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Which of the two CUDA entry points of a kernel with an aliasable <c>in</c> parameter a launch runs: a launch
/// without an alias keeps the by-value form, and a launch that passes the same memory twice resolves the by-address one.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class InAliasViewFormSelectionTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FormSelection_ViewOfRefFloat_ResolvesTheByAddressFormOnlyWhenAliased()
    {
        var before = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_ViewOfRefFloatKernel__gsharp_by_address.ResolveCount;
        var separate = 0x3F800000;
        var value = 1.0f;
        var observed = new long[3];
        InAliasViewDifferentialKernels.LaunchViewOfRefFloatKernel(separate, ref value, observed, blockDimX: 1);
        var afterSeparate = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_ViewOfRefFloatKernel__gsharp_by_address.ResolveCount;

        Assert.Equal(before, afterSeparate);

        var aliased = 1.0f;
        ref int bits = ref Unsafe.As<float, int>(ref aliased);
        InAliasViewDifferentialKernels.LaunchViewOfRefFloatKernel(in bits, ref aliased, observed, blockDimX: 1);
        var afterAliased = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_ViewOfRefFloatKernel__gsharp_by_address.ResolveCount;

        Assert.Equal(before + 1, afterAliased);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FormSelection_ElementOfHeldArray_ResolvesTheByAddressFormOnlyWhenAliased()
    {
        var before = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_HeldArrayElementViewKernel__gsharp_by_address.ResolveCount;
        int head = 1;
        InAliasViewDifferentialKernels.LaunchHeldArrayElementViewKernel(
            head, new DiffDeepBag { Data = [1, 2, 3], Tag = 1 }, blockDimX: 1);
        var afterSeparate = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_HeldArrayElementViewKernel__gsharp_by_address.ResolveCount;

        Assert.Equal(before, afterSeparate);

        int[] data = [1, 2, 3];
        InAliasViewDifferentialKernels.LaunchHeldArrayElementViewKernel(
            in data[0], new DiffDeepBag { Data = data, Tag = 1 }, blockDimX: 1);
        var afterAliased = InAliasViewDifferentialKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_HeldArrayElementViewKernel__gsharp_by_address.ResolveCount;

        Assert.Equal(before + 1, afterAliased);
    }

    // The in value is a raw float and the struct beside it is converted between the host and the device layout (the CPU
    // layout of the struct is the host one, so only CUDA has two layouts to join)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Launch_InFloatOfConvertedStructBesideIt_ThrowsDifferentConversions()
    {
        var element = new DiffVec2Padded { A = 1f };
        var observed = new float[1];

        var exception = Assert.Throws<NotSupportedException>(() =>
            InAliasViewDifferentialKernels.LaunchConvertedFieldViewKernel(
                in element.A, ref element, observed, blockDimX: 1));

        Assert.Contains("differ in different ways", exception.Message, StringComparison.Ordinal);
    }
}
