#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Language features of C# 3 to 6 about members, arguments and constants that device code runs as C# defines them, on
/// the managed path and on the native path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp4To6MemberTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;
    private const int DataLength = 5;

    // An output slot that a kernel never writes must not look like an expected value
    private static int[] Sentinel(int length)
    {
        var result = new int[length];
        Array.Fill(result, int.MaxValue);
        return result;
    }

    private static int[] Slots(int count, Func<int, int, int> value)
    {
        var result = new int[ThreadCount * count];
        for (int slot = 0; slot < count; slot++)
        {
            for (int t = 0; t < ThreadCount; t++)
            {
                result[(slot * ThreadCount) + t] = value(slot, t);
            }
        }

        return result;
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AutoProperty_PrivateSetGetterOnlyAndDefault_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 8);
        var expected = Slots(8, (slot, t) => slot switch
        {
            0 or 3 => CSharp4To6MemberKernels.PrivateSetProperty(t),
            1 or 4 => CSharp4To6MemberKernels.GetterOnlyProperty(t),
            2 or 5 => CSharp4To6MemberKernels.DefaultSkipsInitializers(t),
            _ => CSharp4To6MemberKernels.InitializersRun(t),
        });

        // default(T) runs no initializer, so A and B stay 0; the constructor runs them: A = 5 + t, B = 7
        Assert.Equal(5, expected[(2 * ThreadCount) + 5]);
        Assert.Equal(((5 + 5) * 100) + 7, expected[(6 * ThreadCount) + 5]);

        Run(managed, () => CSharp4To6MemberKernels.LaunchAutoPropertyKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void AutoProperty_StructKernelParameters_ReadAndWriteBack(bool managed)
    {
        var pairs = new AutoPropertyPair[ThreadCount];
        var expectedPairs = new AutoPropertyPair[ThreadCount];
        var fixedPairs = new GetterOnlyPair[ThreadCount];
        var output = Sentinel(ThreadCount * 2);
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            pairs[t] = new AutoPropertyPair { A = t - 16, B = 999 };
            expectedPairs[t] = new AutoPropertyPair { A = t - 16, B = t - 15 };
            fixedPairs[t] = new GetterOnlyPair(t, -t * 1000000000L);
            expected[t] = ((t - 16) * 100) + (t - 15);
            expected[t + 32] = (fixedPairs[t].A * 3) + (int)(fixedPairs[t].B / 1000000000L);
        }

        Run(managed, () => CSharp4To6MemberKernels.LaunchAutoPropertyArrayKernel(pairs, fixedPairs, output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(expectedPairs, pairs);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NamedArgument_ReorderedOmittedAndWrittenOrder_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 3);
        var expected = Slots(3, (slot, t) => slot switch
        {
            0 => CSharp4To6MemberKernels.NamedArguments(t),
            _ => CSharp4To6MemberKernels.NamedArgumentOrder(t),
        });

        // t = 0: b is read first (0), then a (1), then c defaults to 100; i ends at 2
        Assert.Equal(10102, expected[ThreadCount]);

        Run(managed, () => CSharp4To6MemberKernels.LaunchNamedArgumentKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void OptionalArgument_NegativeNegativeZeroFloatBoolCharAndNullable_MatchHostResult(bool managed)
    {
        // The omitted default and the explicit argument are separate slots, so exchanging them is seen
        var output = Sentinel(ThreadCount * 10);
        var expected = Slots(10, (slot, t) => slot switch
        {
            0 => CSharp4To6MemberKernels.OptionalNegativeInt(t),
            1 => CSharp4To6MemberKernels.OptionalNegativeInt(t, 2),
            2 => CSharp4To6MemberKernels.OptionalNegativeZero(t),
            3 => CSharp4To6MemberKernels.OptionalNegativeZero(t, 0.0),
            4 => CSharp4To6MemberKernels.OptionalFloat(t),
            5 => CSharp4To6MemberKernels.OptionalFloat(t, 2.5f),
            6 => CSharp4To6MemberKernels.OptionalBoolAndChar(t),
            7 => CSharp4To6MemberKernels.OptionalBoolAndChar(t, false, 'a'),
            8 => CSharp4To6MemberKernels.OptionalNullable(t),
            _ => CSharp4To6MemberKernels.OptionalNullable(t, 4),
        });

        // t = 0: the default -0.0 keeps its sign (1 / d is negative, +1000), the explicit 0.0 does not
        Assert.Equal(1000, expected[2 * ThreadCount]);
        Assert.Equal(0, expected[3 * ThreadCount]);

        Run(managed, () => CSharp4To6MemberKernels.LaunchOptionalArgumentKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void OptionalKernelParameter_DefaultsAndNamedArguments_MatchHostResult(bool managed)
    {
        var withDefaults = Sentinel(ThreadCount);
        var withNamed = Sentinel(ThreadCount);
        var expectedDefaults = new int[ThreadCount];
        var expectedNamed = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expectedDefaults[t] = t + 5 + 3;
            expectedNamed[t] = t - 4 + 5;
        }

        Run(managed, () => CSharp4To6MemberKernels.LaunchOptionalKernelParameterKernel(withDefaults, blockDimX: ThreadCount));
        Run(managed, () => CSharp4To6MemberKernels.LaunchOptionalKernelParameterKernel(withNamed, scale: 2.5f, bias: -4, blockDimX: ThreadCount));

        Assert.Equal(expectedDefaults, withDefaults);
        Assert.Equal(expectedNamed, withNamed);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void VariantInterface_StructCallsItsOwnMethod_MatchesHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount);
        var expected = Slots(1, (_, t) => 2 * t);

        Run(managed, () => CSharp4To6MemberKernels.LaunchVariantInterfaceKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CallerInfo_MemberNameAndFilePath_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (slot, t) => slot == 0
            ? CSharp4To6MemberKernels.MemberNameOfCaller(t)
            : CSharp4To6MemberKernels.FilePathOfCaller(t));

        Run(managed, () => CSharp4To6MemberKernels.LaunchCallerInfoKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StringConstant_NameofArgumentAndInterpolationWithoutHoles_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (slot, t) => slot == 0 ? nameof(CSharp4To6MemberKernels).Length + t : 3 + t);

        Run(managed, () => CSharp4To6MemberKernels.LaunchStringConstantKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingStatic_StaticClassConstantAndEnumMembers_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (slot, t) => slot == 0
            ? CSharp4To6MemberKernels.UsingStaticMembers(t)
            : (3 * (t - 16)) + 10 + (int)UsingStaticShade.Dark);

        Run(managed, () => CSharp4To6MemberKernels.LaunchUsingStaticKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ExpressionBodiedMember_MethodVoidPropertyAndStatic_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 3);
        var expected = Slots(3, (slot, t) => slot switch
        {
            0 => t + 2 + 3,
            1 => (t + 2) * 2,
            _ => (t - 16) * (t - 16),
        });

        Run(managed, () => CSharp4To6MemberKernels.LaunchExpressionBodiedKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void NullConditional_KernelArrayParameterNullOrNot_MatchesHostResult(bool managed)
    {
        var data = new int[DataLength];
        for (int i = 0; i < data.Length; i++)
        {
            data[i] = (i - 2) * 2;
        }

        var nullIndex = Sentinel(ThreadCount);
        var nonNullIndex = Sentinel(ThreadCount);
        var nullLength = Sentinel(ThreadCount);
        var nonNullLength = Sentinel(ThreadCount);
        var expectedNull = new int[ThreadCount];
        var expectedNonNullIndex = new int[ThreadCount];
        var expectedNullLength = new int[ThreadCount];
        var expectedNonNullLength = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expectedNull[t] = -7;
            expectedNonNullIndex[t] = t < data.Length ? data[t] : -7;
            expectedNullLength[t] = -3 + t;
            expectedNonNullLength[t] = data.Length + t;
        }

        // An index past the end is outside the contract of the access: only the first five threads read the array
        Run(managed, () => CSharp4To6MemberKernels.LaunchNullConditionalIndexKernel(null, nullIndex, blockDimX: ThreadCount));
        Run(managed, () => CSharp4To6MemberKernels.LaunchNullConditionalIndexKernel(data, nonNullIndex, blockDimX: DataLength));
        Run(managed, () => CSharp4To6MemberKernels.LaunchNullConditionalLengthKernel(null, nullLength, blockDimX: ThreadCount));
        Run(managed, () => CSharp4To6MemberKernels.LaunchNullConditionalLengthKernel(data, nonNullLength, blockDimX: ThreadCount));

        Assert.Equal(expectedNull, nullIndex);
        Assert.Equal(expectedNonNullIndex.AsSpan(0, data.Length).ToArray(), nonNullIndex.AsSpan(0, data.Length).ToArray());
        Assert.Equal(expectedNullLength, nullLength);
        Assert.Equal(expectedNonNullLength, nonNullLength);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StringDefault_LiteralAndNullDefaults_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount);
        var expected = Slots(1, (_, t) => CSharp4To6MemberKernels.StringDefaultValues(t) + CSharp4To6MemberKernels.StringDefaultValues(t, "hello", "xy"));

        // The omitted defaults are "abc" (length 3) and null (+1000)
        Assert.Equal((0 + 30 + 1000) + (0 + 50 + 2), expected[0]);

        Run(managed, () => CSharp4To6MemberKernels.LaunchStringDefaultKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
