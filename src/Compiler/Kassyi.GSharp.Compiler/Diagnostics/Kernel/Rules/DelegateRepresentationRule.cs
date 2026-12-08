namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a class in the type arguments of a delegate type (<c>Func&lt;Derived, int&gt;</c>, GSH0003). A class has no
/// device representation, so the C++ type of the delegate would name a type that nothing defines and the build of the
/// generated code would fail without a diagnostic of G#. Reported on every dialect.
/// </summary>
internal sealed class DelegateRepresentationRule :
    ISyntaxValidationRule<GenericNameSyntax>
{
    public static readonly DelegateRepresentationRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.UnsupportedSyntax);

    private DelegateRepresentationRule()
    {
    }

    // Func<Derived, int>: a class in the type arguments of a delegate type
    public void Analyze(GenericNameSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is not INamedTypeSymbol { TypeKind: TypeKind.Delegate } delegateType)
        {
            return;
        }

        var arguments = node.TypeArgumentList.Arguments;
        for (var i = 0; i < arguments.Count && i < delegateType.TypeArguments.Length; i++)
        {
            if (IsClass(delegateType.TypeArguments[i]))
            {
                context.ReportDiagnostic(
                    GSharpDiagnostics.UnsupportedSyntax,
                    arguments[i],
                    GpuCodeConstraints.ClassInDelegateType);
            }
        }
    }

    // A class other than string and object (which have rules of their own); an array of a value type is a device type
    private static bool IsClass(ITypeSymbol type) =>
        type is { TypeKind: TypeKind.Class, SpecialType: not (SpecialType.System_String or SpecialType.System_Object) };
}
