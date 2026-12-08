#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Properties, enums, static classes and generic structs of C# 1 and 2 in device code, run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2MembersTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PropertyManual_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PropertyManualKernels.PropertyManual(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PropertyManualKernels.LaunchPropertyManualKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PropertyManual_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PropertyManualKernels.PropertyManual(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PropertyManualKernels.LaunchPropertyManualAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PropertyAccessorMods_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PropertyAccessorModsKernels.PropertyAccessorMods(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PropertyAccessorModsKernels.LaunchPropertyAccessorModsKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PropertyAccessorMods_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PropertyAccessorModsKernels.PropertyAccessorMods(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PropertyAccessorModsKernels.LaunchPropertyAccessorModsAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumArithmetic_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumArithmeticKernels.EnumArithmetic(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumArithmeticKernels.LaunchEnumArithmeticKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumArithmetic_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumArithmeticKernels.EnumArithmetic(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumArithmeticKernels.LaunchEnumArithmeticAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumUnderlyingTypes_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new long[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumUnderlyingTypesKernels.EnumUnderlyingTypes(t, ah);
        }
        var output = new long[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumUnderlyingTypesKernels.LaunchEnumUnderlyingTypesKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumUnderlyingTypes_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new long[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumUnderlyingTypesKernels.EnumUnderlyingTypes(t, ah);
        }
        var output = new long[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumUnderlyingTypesKernels.LaunchEnumUnderlyingTypesAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumFlags_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumFlagsKernels.EnumFlags(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumFlagsKernels.LaunchEnumFlagsKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EnumFlags_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EnumFlagsKernels.EnumFlags(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EnumFlagsKernels.LaunchEnumFlagsAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticClassHelper_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = StaticClassHelperKernels.StaticClassHelper(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => StaticClassHelperKernels.LaunchStaticClassHelperKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StaticClassHelper_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = StaticClassHelperKernels.StaticClassHelper(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => StaticClassHelperKernels.LaunchStaticClassHelperAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructCtor_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructCtorKernels.GenericStructCtor(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructCtorKernels.LaunchGenericStructCtorKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructCtor_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructCtorKernels.GenericStructCtor(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructCtorKernels.LaunchGenericStructCtorAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructFieldsOnly_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructFieldsOnlyKernels.GenericStructFieldsOnly(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructFieldsOnlyKernels.LaunchGenericStructFieldsOnlyKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructFieldsOnly_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructFieldsOnlyKernels.GenericStructFieldsOnly(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructFieldsOnlyKernels.LaunchGenericStructFieldsOnlyAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructNested_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructNestedKernels.GenericStructNested(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructNestedKernels.LaunchGenericStructNestedKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructNested_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructNestedKernels.GenericStructNested(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructNestedKernels.LaunchGenericStructNestedAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericStructStaticField_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = GenericStructStaticFieldKernels.GenericStructStaticField(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => GenericStructStaticFieldKernels.LaunchGenericStructStaticFieldKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }
}
