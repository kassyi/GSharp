using System;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

// An in struct parameter that holds arrays calls UnmarshalArrays_ instead of full Unmarshal_ on ref/Unsafe.AsRef
// (TestCases/Transpiler/Emission/InStructMarshalShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void InStructParameter_CallsUnmarshalArraysInsteadOfFullUnmarshal(string dialect)
    {
        var launcher = PointerLauncher(Generate("InStructMarshalShapeKernels", dialect), "LaunchSeparateInAndRefBagKernel")
            .ToString();
        var arrays = LaunchArrays(dialect);

        Assert.Matches($@"UnmarshalArrays_[^(]+\(in readOnlyBag, ref __gsharp_native_0, {arrays}, hStream\);", launcher);
        Assert.Matches($@"Unmarshal_[^(]+\(ref mutableBag, ref __gsharp_native_1, {arrays}, hStream\);", launcher);
        Assert.DoesNotMatch(@"Unmarshal_[^(]+\([^\n;]*Unsafe\.AsRef\(in readOnlyBag\)", launcher);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void AllInAliasGroup_CallsUnmarshalArraysWithoutFullUnmarshal(string dialect)
    {
        var launcher = PointerLauncher(Generate("InStructMarshalShapeKernels", dialect), "LaunchTwoAliasedInBagsKernel")
            .ToString();
        var arrays = LaunchArrays(dialect);
        // A group of converted elements unmarshals with the CUDA table, and on the CPU without one
        var groupArrays = dialect == "Cuda" ? arrays : "null";

        Assert.Matches($@"UnmarshalArrays_[^(]+\(in first, ref __gsharp_native_0, {arrays}, hStream\);", launcher);
        Assert.Matches($@"UnmarshalArrays_[^(]+\(in second, ref __gsharp_native_1, {arrays}, hStream\);", launcher);
        Assert.Matches($@"UnmarshalArrays_[^(]+\(in __gsharp_alias_host\[__gsharp_alias_index\], ref __gsharp_alias_native\[__gsharp_alias_index\], {groupArrays}, hStream\);", launcher);
        Assert.DoesNotMatch(@"Unmarshal_[^(]+\([^\n;]*Unsafe\.AsRef\(in first\)", launcher);
        Assert.DoesNotMatch(@"Unmarshal_[^(]+\([^\n;]*Unsafe\.AsRef\(in second\)", launcher);
    }

    // The arrays of the launch that the launcher passes to Unmarshal_: the CUDA DeviceArrayRegions, the CPU
    // HostArrayRegions
    private static string LaunchArrays(string dialect) =>
        dialect == "Cuda" ? "__gsharp_device_arrays" : "__gsharp_host_arrays";
}
