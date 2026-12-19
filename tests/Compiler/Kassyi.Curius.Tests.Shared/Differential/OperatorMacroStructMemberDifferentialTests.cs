#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential tests of a struct <c>Dispose</c> that holds an operator macro, called by every form of <c>using</c> (#1073): the managed path runs a copy of it that Curius writes, on the variable C# disposes. An operator
/// macro has no host body, so each case gives the reference model of the logged value.
/// </summary>
public class OperatorMacroStructMemberDifferentialTests
{
    private const int Rows = 441;

    internal static readonly DifferentialCase s_declaration = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingDeclaration,
        static x => 2 * x + 2);

    internal static readonly DifferentialCase s_statement = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingStatement,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_expression = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingExpression,
        static x => 2 * x);

    internal static readonly DifferentialCase s_attributed = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeDeviceFunctionMember,
        static x => 2 * x);

    internal static readonly DifferentialCase s_privateMembers = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposePrivateMembers,
        static x => 6 * x + 4);

    internal static readonly DifferentialCase s_deviceFunction = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeThroughDeviceFunction,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_calleeMacro = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeCallsMacroFunction,
        static x => 2 * x);

    internal static readonly DifferentialCase s_explicitImplementation = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeExplicitImplementation,
        static x => 2 * x);

    internal static readonly DifferentialCase s_nested = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeNestedPrivateStruct,
        static x => 2 * x);

    internal static readonly DifferentialCase s_plain = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeWithoutMacro,
        static x => x + 1);

    internal static readonly DifferentialCase s_twoResources = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeTwoResources,
        static x => 2 * x);

    // The reference of the cases below is the C# of the same flow with a Dispose that holds no macro: the log folds
    // Log * 7 + 2 * x + calls at each disposal
    internal static readonly DifferentialCase s_returns = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeReturnsFromBody,
        static x => x % 2 == 0 ? 2 * x + 1 : 2 * x + 2 + 100000);

    internal static readonly DifferentialCase s_breaks = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeBreaksOutOfLoop,
        static x =>
        {
            int log = 0;
            for (int i = 0; i < 5; i++)
            {
                log = log * 7 + 2 * (x + i) + 1;
                if (i == 2)
                {
                    break;
                }
            }

            return log;
        });

    internal static readonly DifferentialCase s_continues = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeContinuesTheLoop,
        static x =>
        {
            int log = 0;
            for (int i = 0; i < 4; i++)
            {
                log = log * 7 + 2 * (x + i) + (i % 2 == 1 ? 0 : 1);
            }

            return log;
        });

    internal static readonly DifferentialCase s_nestedUsings = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeNestedUsings,
        static x => (2 * (x + 1) + 2) * 7 + 2 * x + 1);

    // The Dispose is readonly: C# calls Bump on a copy of this, so the log holds Calls as the body left it
    internal static readonly DifferentialCase s_readonlyDeclaration = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeReadonlyUsingDeclaration,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_readonlyStatement = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeReadonlyUsingStatement,
        static x => 2 * x + 2);

    internal static readonly DifferentialCase s_readonlyExpression = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeReadonlyUsingExpression,
        static x => 2 * x);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_UsingDeclaration_RunsTheCopyOnTheDisposedVariable() =>
        DifferentialRunner.Run(s_declaration);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_UsingStatement_RunsTheCopyAfterTheBody() => DifferentialRunner.Run(s_statement);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_UsingExpression_DisposesTheCopyMadeBeforeTheBody() =>
        DifferentialRunner.Run(s_expression);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_DeviceFunctionMember_UsingRunsTheCopy() => DifferentialRunner.Run(s_attributed);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_PrivateMembers_ReachesThemByStubs() => DifferentialRunner.Run(s_privateMembers);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_UsingInDeviceFunction_RunsTheCopy() => DifferentialRunner.Run(s_deviceFunction);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_CallsDeviceFunctionWithMacro_RunsTheCopy() => DifferentialRunner.Run(s_calleeMacro);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_ExplicitInterfaceImplementation_RunsTheCopy() =>
        DifferentialRunner.Run(s_explicitImplementation);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_PrivateNestedStruct_RunsTheCopyInANestedHolder() =>
        DifferentialRunner.Run(s_nested);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_WithoutMacro_StaysAsWritten() => DifferentialRunner.Run(s_plain);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_TwoResources_RunsInReverseOrder() => DifferentialRunner.Run(s_twoResources);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_BodyReturns_StillDisposes() => DifferentialRunner.Run(s_returns);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_BodyBreaksOutOfALoop_StillDisposes() => DifferentialRunner.Run(s_breaks);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_BodyContinuesALoop_DisposesEachIteration() => DifferentialRunner.Run(s_continues);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_NestedUsings_DisposesTheInnerFirst() => DifferentialRunner.Run(s_nestedUsings);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_ReadonlyUsingDeclaration_CallsMutatingMemberOnACopy() =>
        DifferentialRunner.Run(s_readonlyDeclaration);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_ReadonlyUsingStatement_CallsMutatingMemberOnACopy() =>
        DifferentialRunner.Run(s_readonlyStatement);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_ReadonlyUsingExpression_CallsMutatingMemberOnACopy() =>
        DifferentialRunner.Run(s_readonlyExpression);

    // A case of a kernel (int[] inputs, int[] r) that logs one value per input, which the model computes from input % 1000
    private static DifferentialCase Case(
        Int32PairLaunch launch,
        Func<int, int> model,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("inputs", DiffValues.Int32(rng, rows))
                .Out<int>("r", rows, OperatorMacroStructMemberDifferentialKernels.LoggedColumns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            inputName: "inputs",
            outputName: "r",
            reference: (b, _) =>
            {
                var inputs = b.Get<int>("inputs");
                var r = b.Get<int>("r");
                for (int k = 0; k < inputs.Length; k++)
                {
                    r[k] = model(inputs[k] % 1000);
                }
            },
            launchExpression: launchExpression);
}
