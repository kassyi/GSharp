using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Models;
using Kassyi.GSharp.Compiler.Semantics;

namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a captured variable that a lambda or local function keeps past the scope that declares it, where G# cannot make
/// the capture of C# (GSH0127). C# keeps a captured variable on the heap as long as a delegate refers to it and gives
/// each run of a scope its own variable; the emitted C++ closure refers to the variable of the C++ scope, which ends
/// with the scope. <see cref="LambdaCaptureEscapes"/> copies the variable into the closure when the copy cannot differ
/// from the variable, and this rule reports the others.
/// </summary>
/// <remarks>
/// A copy is not made for a variable that the CPU state machine keeps in its frame (it is live across a barrier or another
/// split, or so is the local that keeps the delegate): the copy would need a capture initializer and a rewritten body that
/// only the state machine path needs. That path reports the pair instead, unless both CPU paths run the method on stacks
/// (<see cref="StackOnlyExecution.FindStateMachineReason"/>).
/// </remarks>
internal sealed class CapturedVariableOutlivesScopeRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly CapturedVariableOutlivesScopeRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.CapturedVariableOutlivesScope);

    private CapturedVariableOutlivesScopeRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context)
    {
        if (node.GetBodyNode() is not { } body)
        {
            return;
        }

        var plans = LambdaCaptureEscapes.Analyze(body, context.SemanticModel.Compilation);
        foreach (var finding in plans.Findings)
        {
            context.ReportDiagnostic(
                GSharpDiagnostics.CapturedVariableOutlivesScope,
                finding.Node,
                finding.Variable.Name,
                DescribeReason(finding));
        }

        if (plans.Copies.IsEmpty || context.BarrierModels is not { } models)
        {
            return;
        }

        ReportStateMachineCopies(node, plans, models, ref context);
    }

    private static string DescribeReason(in CaptureFinding finding) => finding.Reason switch
    {
        CaptureEscapeReason.LocalFunction =>
            $"and a local function that the delegate calls captures '{finding.Variable.Name}' and cannot be copied with it",
        _ => $"and '{finding.Variable.Name}' can change after the delegate is created"
    };

    private static void ReportStateMachineCopies(
        MethodDeclarationSyntax method,
        LambdaCapturePlanSet plans,
        CpuBarrierModels models,
        ref ValidationContext context)
    {
        if (context.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            StackOnlyExecution.FindStateMachineReason(symbol, method, context.SemanticModel, models) is not { } reason ||
            !new MethodFlowGraph(context.SemanticModel, method).TryGetLiveness(out var graph, out var liveness))
        {
            return;
        }

        var tracked = ImmutableArray.CreateBuilder<ISymbol>();
        foreach (var copy in plans.Copies)
        {
            tracked.Add(copy.Variable);
            if (copy.Holder != null)
            {
                tracked.Add(copy.Holder);
            }
        }

        var live = CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, tracked);
        var kind = symbol.HasAttribute(KnownAttributes.GpuKernel) ? "kernel" : "device function";
        var reported = new HashSet<(SyntaxNode, ISymbol)>();
        var next = 0;
        foreach (var copy in plans.Copies)
        {
            var inFrame = live[next++];
            if (copy.Holder != null)
            {
                inFrame |= live[next++];
            }

            if (inFrame && reported.Add((copy.Node, copy.Variable)))
            {
                context.ReportDiagnostic(
                    GSharpDiagnostics.CapturedVariableOutlivesScope,
                    copy.Node,
                    copy.Variable.Name,
                    $"and the {kind} '{KernelHostNames.GetMessageName(symbol)}' runs on the CPU state machine, which keeps " +
                    $"'{copy.Variable.Name}' in its frame ({reason.Sentence})");
            }
        }
    }
}
