namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a call of a static member of an extension block whose written form in the managed copy (the static call of the
/// class around the block, <see cref="ExtensionBlockCalls"/>) would not bind to that member (GSH0003): the generator
/// states it instead of calling another method of the class.
/// </summary>
internal sealed class ExtensionBlockCallRule : ISyntaxValidationRule<InvocationExpressionSyntax>
{
    public static readonly ExtensionBlockCallRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.UnsupportedSyntax);

    private ExtensionBlockCallRule()
    {
    }

    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context)
    {
        if (!ExtensionBlockCalls.IsBlockCall(node, context.SemanticModel, out var method) ||
            ExtensionBlockCalls.BindsToImplementation(node, method, context.SemanticModel))
        {
            return;
        }

        context.ReportDiagnostic(
            GSharpDiagnostics.UnsupportedSyntax,
            node,
            "a call of an extension block member that cannot be written to bind the same member " +
            "(pass the argument of an 'in' parameter as a variable, or give the member another name)");
    }
}
