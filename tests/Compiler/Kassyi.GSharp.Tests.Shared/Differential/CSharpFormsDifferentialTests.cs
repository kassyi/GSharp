#nullable enable
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of C# forms that the C++ output writes by its own rule (<see cref="CSharpFormsDifferentialKernels"/>):
/// each kernel runs on every path against the sequential C# oracle.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
public class CSharpFormsDifferentialTests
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

    internal static readonly DifferentialCase s_fixedString = Case(
        CSharpFormsDifferentialKernels.LaunchFixedStringKernel,
        CSharpFormsDifferentialKernels.FixedStringColumns);

    internal static readonly DifferentialCase s_refLocalFor = Case(
        CSharpFormsDifferentialKernels.LaunchRefLocalForKernel,
        CSharpFormsDifferentialKernels.RefLocalForColumns);

    internal static readonly DifferentialCase s_outVarInitializer = Case(
        CSharpFormsDifferentialKernels.LaunchOutVarInitializerKernel,
        CSharpFormsDifferentialKernels.OutVarInitializerColumns);

    internal static readonly DifferentialCase s_fieldInitializerName = Case(
        CSharpFormsDifferentialKernels.LaunchFieldInitializerNameKernel,
        CSharpFormsDifferentialKernels.FieldInitializerNameColumns);

    internal static readonly DifferentialCase s_scopedRefFor = Case(
        CSharpFormsDifferentialKernels.LaunchScopedRefForKernel,
        CSharpFormsDifferentialKernels.ScopedRefForColumns);

    internal static readonly DifferentialCase s_initializerNames = Case(
        CSharpFormsDifferentialKernels.LaunchInitializerNamesKernel,
        CSharpFormsDifferentialKernels.InitializerNamesColumns);

    internal static readonly DifferentialCase s_scopedRefStatement = Case(
        CSharpFormsDifferentialKernels.LaunchScopedRefStatementKernel,
        CSharpFormsDifferentialKernels.ScopedRefStatementColumns);

    internal static readonly DifferentialCase s_fixedStringMember = Case(
        CSharpFormsFollowUpKernels.LaunchFixedStringMemberKernel,
        CSharpFormsFollowUpKernels.FixedStringMemberColumns);

    internal static readonly DifferentialCase s_refPointerLocal = Case(
        CSharpFormsFollowUpKernels.LaunchRefPointerLocalKernel,
        CSharpFormsFollowUpKernels.RefPointerLocalColumns);

    internal static readonly DifferentialCase s_patternInitializer = Case(
        CSharpFormsFollowUpKernels.LaunchPatternInitializerKernel,
        CSharpFormsFollowUpKernels.PatternInitializerColumns);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Fixed_OverAString_ReadsTheUtf16CodeUnitsOnEveryPath() => DifferentialRunner.Run(s_fixedString);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ForStatement_RefLocalRebound_UpdatesEachReferentOnEveryPath() =>
        DifferentialRunner.Run(s_refLocalFor);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutVar_InConstructorAndFieldInitializer_IsDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_outVarInitializer);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutVar_FieldInitializerNamedAsAConstructorParameter_IsDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_fieldInitializerName);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ForStatement_ScopedRefLocal_UpdatesTheReferentOnEveryPath() => DifferentialRunner.Run(s_scopedRefFor);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutVar_SeveralInitializersWithTheSameName_AreDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_initializerNames);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Statement_ScopedRefLocal_UpdatesTheReferentOnEveryPath() =>
        DifferentialRunner.Run(s_scopedRefStatement);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Fixed_MemberOfAnElementOfAString_IsReadOnEveryPath() => DifferentialRunner.Run(s_fixedStringMember);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefLocal_OfAPointerType_RefersToThePointerOnEveryPath() => DifferentialRunner.Run(s_refPointerLocal);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void PatternVariable_InConstructorAndFieldInitializer_IsDeclaredOnEveryPath() =>
        DifferentialRunner.Run(s_patternInitializer);

    // The oracle runs the same kernel as C#, so a wrong result on all paths would still pass; these are the values C#
    // gives: the characters of "abc" (a = 97, b = 98, c = 99) and the null and empty strings
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FixedStringKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [0, 1];
        int columns = CSharpFormsDifferentialKernels.FixedStringColumns.Length;
        var dst = new int[a.Length * columns];

        CSharpFormsDifferentialKernels.LaunchFixedStringKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        // derived_reads: b + c + c + (short)'a' + 2000 + 5 + p[t % 3]
        Assert.Equal(98 + 99 + 99 + 97 + 2000 + 5 + 97, dst[4]);
        Assert.Equal(98 + 99 + 99 + 97 + 2000 + 5 + 98, dst[columns + 4]);
        // null: a null pointer; "": a pointer to the zero; "a": its character; "hi"[2]: the zero
        Assert.Equal([-1, 0, 97, 0], [dst[5], dst[6], dst[7], dst[8]]);
        // The callees: "bc"[t % 2] and the sum of the three characters
        Assert.Equal([98, 294], [dst[9], dst[10]]);
        Assert.Equal([99, 294], [dst[columns + 9], dst[columns + 10]]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void InitializerNamesKernel_KnownInput_GivesTheCSharpValues()
    {
        int[] a = [10];
        var dst = new int[CSharpFormsDifferentialKernels.InitializerNamesColumns.Length];

        CSharpFormsDifferentialKernels.LaunchInitializerNamesKernel(a, dst, a.Length, blockDimX: 1);

        // A = 3 / 2 + v, B = 5 / 2, C = 7 / 2; the chained constructor gives X = 10 / 2 and Y = 11 / 2 + X
        Assert.Equal([11, 2, 3, (5 * 1000) + 10], dst);
    }

    // The values C# gives: "abcd" holds the pairs (97, 98) and (99, 100); v = 5 and w = 7
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FixedStringMemberKernel_KnownInputs_GivesTheCSharpValues()
    {
        int[] a = [0, 1];
        int columns = CSharpFormsFollowUpKernels.FixedStringMemberColumns.Length;
        var dst = new int[a.Length * columns];

        CSharpFormsFollowUpKernels.LaunchFixedStringMemberKernel(a, dst, a.Length, blockDimX: (uint)a.Length);

        // pair[0].A + (*pair).B; pair[1].A + (*pair).B; pair[t % 2].B
        Assert.Equal([97 + 98, 99 + 98, 98], dst[..columns]);
        Assert.Equal([97 + 98, 99 + 98, 100], dst[columns..]);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RefPointerLocalKernel_KnownInput_GivesTheCSharpValues()
    {
        int[] a = [5];
        var dst = new int[CSharpFormsFollowUpKernels.RefPointerLocalColumns.Length];

        CSharpFormsFollowUpKernels.LaunchRefPointerLocalKernel(a, dst, a.Length, blockDimX: 1);

        // r = q makes p point at w; *ro + 1 = 6; *x + *y * 1000 = 5 + 7000; *z + 2 = 7; *Pick() + 3 = 8
        Assert.Equal([7, 6, 7005, 7, 8], dst);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void PatternInitializerKernel_KnownInput_GivesTheCSharpValues()
    {
        int[] a = [10];
        var dst = new int[CSharpFormsFollowUpKernels.PatternInitializerColumns.Length];

        CSharpFormsFollowUpKernels.LaunchPatternInitializerKernel(a, dst, a.Length, blockDimX: 1);

        Assert.Equal([11, 5], dst);
    }
}
