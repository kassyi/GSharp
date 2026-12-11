#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of C# forms that the C++ output writes by its own rule (<see cref="CSharpFormsConstantDifferentialKernels"/>):
/// each kernel runs on every path against the sequential C# oracle.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
public class CSharpFormsConstantDifferentialTests
{
    private const int Rows = 64;

    private static DifferentialCase Case(
        Int32RowsLaunch launch,
        string[] columns,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("a", DiffValues.Int32(rng, rows))
                .Out<int>("dst", rows, columns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_isConstantName = Case(
        CSharpFormsConstantDifferentialKernels.LaunchIsConstantNameKernel,
        CSharpFormsConstantDifferentialKernels.IsConstantColumns);

    internal static readonly DifferentialCase s_optionalDefault = Case(
        CSharpFormsConstantDifferentialKernels.LaunchOptionalDefaultKernel,
        CSharpFormsConstantDifferentialKernels.OptionalColumns);

    internal static readonly DifferentialCase s_pointerSwitch = Case(
        CSharpFormsConstantDifferentialKernels.LaunchPointerSwitchKernel,
        CSharpFormsConstantDifferentialKernels.PointerSwitchColumns);

    internal static readonly DifferentialCase s_optionalExtra = Case(
        CSharpFormsConstantDifferentialKernels.LaunchOptionalExtraKernel,
        CSharpFormsConstantDifferentialKernels.OptionalExtraColumns);

    internal static readonly DifferentialCase s_isConstantExtra = Case(
        CSharpFormsConstantDifferentialKernels.LaunchIsConstantExtraKernel,
        CSharpFormsConstantDifferentialKernels.IsConstantExtraColumns);

    internal static readonly DifferentialCase s_nullableSwitch = Case(
        CSharpFormsConstantDifferentialKernels.LaunchNullableSwitchKernel,
        CSharpFormsConstantDifferentialKernels.NullableSwitchColumns);

    // The kernel launcher has default parameters in the middle, so the harness launches it through this wrapper, which
    // omits them: the launcher writes the default of each omitted argument
    internal static void LaunchLauncherDefaultRows(
        int[] a, int[] dst, int rows,
        uint gridDimX, uint gridDimY, uint gridDimZ,
        uint blockDimX, uint blockDimY, uint blockDimZ,
        uint sharedMemBytes, IntPtr hStream, ReadOnlySpan<KeyValuePair<string, string>> macros) =>
        CSharpFormsConstantDifferentialKernels.LaunchLauncherDefaultKernel(
            a, dst, rows,
            gridDimX: gridDimX, gridDimY: gridDimY, gridDimZ: gridDimZ,
            blockDimX: blockDimX, blockDimY: blockDimY, blockDimZ: blockDimZ,
            sharedMemBytes: sharedMemBytes, hStream: hStream, macros: macros);

    internal static readonly DifferentialCase s_launcherDefault = Case(
        CSharpFormsConstantDifferentialTests.LaunchLauncherDefaultRows,
        CSharpFormsConstantDifferentialKernels.LauncherDefaultColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void KernelLauncher_OmittedDefaultsOfEveryForm_HaveTheBoundValueOnEveryPath() =>
        DifferentialRunner.Run(s_launcherDefault);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsTest_ConstantWrittenAsAName_ComparesTheValueOnEveryPath() =>
        DifferentialRunner.Run(s_isConstantName);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IsTest_StringOperandOnceAndConvertedConstant_HaveTheCSharpValueOnEveryPath() =>
        DifferentialRunner.Run(s_isConstantExtra);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwitchExpression_NullableInputWithNullArm_MatchesOnlyANullValueOnEveryPath() =>
        DifferentialRunner.Run(s_nullableSwitch);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OptionalParameter_OmittedDefaultOfAnyForm_HasTheCSharpValueOnEveryPath() =>
        DifferentialRunner.Run(s_optionalDefault);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchExpression_PointerWithNullArm_MatchesOnlyANullPointerOnEveryPath() =>
        DifferentialRunner.Run(s_pointerSwitch);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OptionalParameter_NullableEnumNegativeZeroAndLocalFunction_HaveTheCSharpValueOnEveryPath() =>
        DifferentialRunner.Run(s_optionalExtra);

    // The oracle runs the same kernel as C#, so a wrong result on all paths would still pass; these values are what C#
    // gives for w = 2 (the constant), 5 and 3 (NaN)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsConstantNameKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [2, 5, 3, 0];
        var dst = new int[a.Length * CSharpFormsConstantDifferentialKernels.IsConstantColumns.Length];

        CSharpFormsConstantDifferentialKernels.LaunchIsConstantNameKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        int columns = CSharpFormsConstantDifferentialKernels.IsConstantColumns.Length;
        // w = 2: local, field, enum (no), nullable (even) and the operand evaluated once (Step gives 3, not Two)
        Assert.Equal(1, dst[0]);
        Assert.Equal(1, dst[1]);
        Assert.Equal(0, dst[2]);
        Assert.Equal(1, dst[5]);
        Assert.Equal(3, dst[7]);
        // w = 5: a value that is none of the constants, and int.MinValue is chosen
        Assert.Equal(0, dst[columns + 0]);
        Assert.Equal(0, dst[columns + 1]);
        Assert.Equal(1, dst[columns + 10]);
        // w = 3: the long constant and NaN match, and the other constants do not
        Assert.Equal(1, dst[(2 * columns) + 3]);
        Assert.Equal(1, dst[(2 * columns) + 6]);
        Assert.Equal(0, dst[(2 * columns) + 0]);
        // w = 0: the operand Step(ref k) is 1 and k is 1, so the column is 1
        Assert.Equal(1, dst[(3 * columns) + 7]);
        // The operand is evaluated before the variable that is added to it: Step gives 3 (not Two) and the variable is 3
        // for w = 2 (a read before the step would give 2), and 1 and 1 for w = 0
        Assert.Equal(3, dst[13]);
        Assert.Equal(1, dst[(3 * columns) + 13]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void OptionalExtraKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [4];
        var dst = new int[CSharpFormsConstantDifferentialKernels.OptionalExtraColumns.Length];

        CSharpFormsConstantDifferentialKernels.LaunchOptionalExtraKernel(a, dst, a.Length, blockDimX: 1);

        // x = 5: the nullable default is Green (1) and null (-x); -0.0 is negative; ulong.MaxValue is kept; the local
        // function adds Blue (2) and long.MinValue >> 62 (-2); the library adds Blue, -2 and 15, then Red, -2 and 15;
        // NaN is not equal to itself, +infinity is above double.MaxValue, -infinity is below float.MinValue, float.Epsilon
        // is positive and below 1e-44, long.MinValue is 1 << 63 as an unsigned number; a default struct is all zeros even
        // where a field has an initializer; the library default Blue that only its own file binds adds 2
        Assert.Equal([6, -5, 1, 5, 5, 20 + 18, 1, 1, 1, 1, 1, 1, 5, 5, 5, 7, 5 + 5002], dst);
    }

    private static int[] Column(int[] dst, int columns, int column)
    {
        var values = new int[dst.Length / columns];
        for (var row = 0; row < values.Length; row++)
        {
            values[row] = dst[(row * columns) + column];
        }

        return values;
    }

    // w = 0, 1, 2 give a null string, "" and "a"; w = 3 gives NaN for the nullable double
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsConstantExtraKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [0, 1, 2, 3, 4];
        int columns = CSharpFormsConstantDifferentialKernels.IsConstantExtraColumns.Length;
        var dst = new int[a.Length * columns];

        CSharpFormsConstantDifferentialKernels.LaunchIsConstantExtraKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        // null is not the empty string, "" is, and "a" is the other constant
        Assert.Equal([0, 1, 0, 0, 1], Column(dst, columns, 0));
        Assert.Equal([0, 0, 1, 0, 0], Column(dst, columns, 1));
        // The operand is evaluated once: k = w + 1, and the constant 2 matches w = 1
        Assert.Equal([1, 102, 3, 4, 5], Column(dst, columns, 2));
        // The NaN operand matches in every row and is evaluated once
        Assert.Equal([101, 102, 103, 104, 105], Column(dst, columns, 3));
        // The same, with the operand read before the variable that is added to it
        Assert.Equal([1, 102, 3, 4, 5], Column(dst, columns, 9));
        Assert.Equal([101, 102, 103, 104, 105], Column(dst, columns, 10));
        // A conditional or a coalesce of strings as the tested value: even w picks "a", odd w picks ""
        Assert.Equal([1, 0, 1, 0, 1], Column(dst, columns, 11));
        // (s ?? "a") with s = null, "", "a", null, "" for w = 0..4
        Assert.Equal([1, 0, 1, 1, 0], Column(dst, columns, 12));
        // (pick ? s : "a") with the same s, picking s for even w
        Assert.Equal([0, 1, 1, 1, 0], Column(dst, columns, 13));
        // The nullable NaN matches only w = 3
        Assert.Equal([0, 0, 0, 1, 0], Column(dst, columns, 4));
        // The int constant 2 compared with a double, a long and a byte, and the constant 0 with an enum
        Assert.Equal([0, 0, 1, 0, 0], Column(dst, columns, 5));
        Assert.Equal([0, 0, 1, 0, 0], Column(dst, columns, 6));
        Assert.Equal([0, 0, 1, 0, 0], Column(dst, columns, 7));
        Assert.Equal([1, 0, 0, 0, 0], Column(dst, columns, 8));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableSwitchKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [0, 1, 3, 4];
        int columns = CSharpFormsConstantDifferentialKernels.NullableSwitchColumns.Length;
        var dst = new int[a.Length * columns];

        CSharpFormsConstantDifferentialKernels.LaunchNullableSwitchKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        // w = 0 and 4 are null; w = 1 and 3 hold a value, and w = 3 is the constant 3 and NaN
        Assert.Equal([1, 10, 100, 2, 40, 300, 2, 30, 200, 1, 10, 100], dst);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void LauncherDefaultKernel_ArgumentsOmitted_UsesTheBoundDefaults()
    {
        int[] a = [1, 2, 3];
        var dst = new int[a.Length];

        CSharpFormsConstantDifferentialKernels.LaunchLauncherDefaultKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        // Blue (2) * 100, the const expression 14 and long.MinValue (1000)
        Assert.Equal([1215, 1216, 1217], dst);
    }
}
