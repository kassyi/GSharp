using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Semantics;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a captured variable that a lambda or local function keeps past the scope that declares it, where Curius cannot
/// make the capture of C# (CURI0127). C# keeps a captured variable on the heap as long as a delegate refers to it and
/// gives each run of a scope its own variable; the emitted C++ closure refers to the variable of the C++ scope, which
/// ends with the scope. <see cref="LambdaCaptureEscapes"/> copies the variable into the closure when the copy cannot
/// differ from the variable, and this rule reports the others.
/// </summary>
/// <remarks>
/// <para>
/// A copy is not made for a variable that the CPU state machine keeps in its frame (it is live across a barrier or
/// another split, or so is the local that keeps the delegate): the copy would need a capture initializer and a
/// rewritten body that only the state machine path needs. That path reports the pair instead, unless both CPU paths run
/// the method on stacks (<see cref="CpuModelChoice.FindStateMachineReason"/>). What the rule cannot tell (the
/// barrier models of the build, or the liveness of a body that does not bind) counts as the state machine: the copy is
/// never emitted for a method that may run as one.
/// </para>
/// <para>
/// An operator or an accessor that is GPU code has no state machine path of its own (only a method suspends); its
/// findings are reported by <see cref="AnalyzeMember"/>.
/// </para>
/// </remarks>
internal sealed class CapturedVariableOutlivesScopeRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly CapturedVariableOutlivesScopeRule Instance = new();

    // The models of a context that was built without them: neither path is known to run on stacks
    private static readonly CpuBarrierModels s_unknownModels =
        new(NativeBarrierModel.StateMachine, ManagedBarrierModel.StateMachine, BuildsCpuPaths: true);

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.CapturedVariableOutlivesScope);

    private CapturedVariableOutlivesScopeRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context)
    {
        if (node.GetBodyNode() is not { } body)
        {
            return;
        }

        var plans = ReportFindings(body, ref context);
        if (!plans.Copies.IsEmpty)
        {
            ReportStateMachineCopies(node, plans, context.BarrierModels ?? s_unknownModels, ref context);
        }
    }

    /// <summary>
    /// Reports the captured variables that the operator or accessor <paramref name="member"/> keeps past their scope
    /// and that cannot be copied.
    /// </summary>
    public void AnalyzeMember(SyntaxNode member, ref ValidationContext context)
    {
        if (LambdaCaptureEscapes.BodyOf(member) is { } body)
        {
            ReportFindings(body, ref context);
        }
    }

    private static LambdaCapturePlanSet ReportFindings(SyntaxNode body, ref ValidationContext context)
    {
        var plans = LambdaCaptureEscapes.Analyze(body, context.SemanticModel.Compilation);
        foreach (var finding in plans.Findings)
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.CapturedVariableOutlivesScope,
                finding.Node,
                finding.Variable.Name,
                DescribeReason(finding));
        }

        return plans;
    }

    private static string DescribeReason(in CaptureFinding finding) => finding.Reason switch
    {
        CaptureEscapeReason.LocalFunction =>
            $"and a local function that the delegate calls captures '{finding.Variable.Name}' " +
            "and cannot be copied with it",
        _ => $"and '{finding.Variable.Name}' can change after the delegate is created"
    };

    private static void ReportStateMachineCopies(
        MethodDeclarationSyntax method,
        LambdaCapturePlanSet plans,
        CpuBarrierModels models,
        ref ValidationContext context)
    {
        if (context.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            CpuModelChoice.FindStateMachineReason(symbol, method, context.SemanticModel, models) is not { } reason)
        {
            return;
        }

        var kind = symbol.HasAttribute(KnownAttributes.GpuKernel) ? "kernel" : "device function";
        foreach (var finding in StateMachineOnlyFormFinder.FindCapturedCopies(method, plans, context.SemanticModel))
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.CapturedVariableOutlivesScope,
                finding.Location,
                finding.Name,
                $"and the {kind} '{KernelHostNames.GetMessageName(symbol)}' runs on the CPU state machine, " +
                $"which keeps '{finding.Name}' in its frame ({reason.Sentence})");
        }
    }
}
