namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports an argument of <c>Warp.ActiveMask(ActiveMaskScope)</c> that is not a compile-time constant (GSH0012). The
/// argument names what the call gives up and has no value on the GPU, so the CUDA build drops it: an expression with a side
/// effect would run on the CPU paths and not on the GPU. Reported on every dialect alike, like the mode of
/// <c>Gpu.SyncGrid(mode)</c>.
/// </summary>
internal sealed class ActiveMaskScopeRule : ISyntaxValidationRule<InvocationExpressionSyntax>
{
    public static readonly ActiveMaskScopeRule Instance = new();

    private const string ScopeParameter = "scope";
    private const string MethodName = "Warp.ActiveMask";

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.MacroArgumentMustBeConstant);

    private ActiveMaskScopeRule()
    {
    }

    public void Analyze(InvocationExpressionSyntax invocation, ref ValidationContext context)
    {
        if (invocation.ArgumentList.Arguments is not [{ } argument] ||
            context.SemanticModel.GetSymbol(invocation) is not IMethodSymbol method ||
            !SyncIntrinsicClassifier.IsWarpActiveMask(method) ||
            context.SemanticModel.GetSafeConstantValue(argument.Expression).HasValue)
        {
            return;
        }

        context.ReportDiagnostic(
            GSharpDiagnostics.MacroArgumentMustBeConstant,
            argument.Expression,
            ScopeParameter,
            MethodName);
    }
}
