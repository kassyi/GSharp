using Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Decides whether a member of a struct of another assembly can be used: the consumer's native module defines such a
/// member from the record that the declaring assembly exported, and from nothing else.
/// </summary>
/// <remarks>
/// [WHY] A member that has no usable record would otherwise be written as a stand-in (the first-field form of a
/// <c>ref struct</c> conversion) or left to a C++ conversion that nothing defines; the first gives a wrong value without
/// a diagnostic, the second a C++ build error. The transpiler fails at the use with the diagnostic that the analyzer's
/// <see cref="ImportedDeviceCodeRule"/> reports for the same record, for the uses that no analyzer rule walks.
/// </remarks>
internal static class ImportedStructMembers
{
    private static readonly ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> s_hasConversionsByAssembly = new();

    private static readonly ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> s_hasTruthOperatorsByAssembly = new();

    /// <summary>
    /// The marker argument of a failure at an operator macro's argument. The message does not use it; it tells
    /// <c>TranspilerFailureCheck</c> that no analyzer rule reports this one (a C++ conversion is no C# conversion).
    /// </summary>
    public const string ViaMacroArgument = "macro argument";

    /// <summary>
    /// Whether <paramref name="conversion"/> is a conversion of a <c>ref struct</c> of another assembly that this
    /// compilation defines from the record of that assembly: it has no body here and is no operator macro (whose
    /// first-field member is the intended form).
    /// </summary>
    public static bool IsImportedRefStructConversion(IMethodSymbol? conversion, Compilation compilation) =>
        conversion is { MethodKind: MethodKind.Conversion, IsImplicitlyDeclared: false } &&
        !conversion.HasAttribute(KnownAttributes.GpuOperatorMacro) &&
        conversion.ContainingType is { IsRefLikeType: true } type &&
        EmittedUserTypes.IsEmittedUserType(type) &&
        !type.ContainingNamespace.IsCoreNamespace() &&
        DeviceExportTable.IsOutside(conversion, compilation);

    /// <summary>
    /// Whether a G# assembly that <paramref name="compilation"/> references (one that references Kassyi.GSharp.Core)
    /// declares a <c>ref struct</c> with a user-defined conversion, whether or not it exported device code for it. Read
    /// once per assembly.
    /// </summary>
    /// <remarks>
    /// [WHY] A library that exported nothing (<c>GSharpExportDeviceCode=false</c>, or a version before the records)
    /// leaves no record to find, and the use still has to fail with GSH0088 instead of a C++ build error.
    /// </remarks>
    public static bool HasImportedRefStructConversions(Compilation compilation) =>
        AnyReferenceDeclares(compilation, s_hasConversionsByAssembly, static type =>
            type.IsRefLikeType &&
            (type.GetMembers(WellKnownMemberNames.ImplicitConversionName).Length > 0 ||
             type.GetMembers(WellKnownMemberNames.ExplicitConversionName).Length > 0));

    /// <summary>
    /// Whether a G# assembly that <paramref name="compilation"/> references declares a type with a user-defined
    /// <c>operator true</c> or <c>operator false</c>, whether or not it exported device code for it. Read once per
    /// assembly; the reason is that of <see cref="HasImportedRefStructConversions"/>.
    /// </summary>
    public static bool HasImportedTruthOperators(Compilation compilation) =>
        AnyReferenceDeclares(compilation, s_hasTruthOperatorsByAssembly, static type =>
            type.GetMembers(WellKnownMemberNames.TrueOperatorName).Length > 0 ||
            type.GetMembers(WellKnownMemberNames.FalseOperatorName).Length > 0);

    private static bool AnyReferenceDeclares(Compilation compilation,
        ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> cache, Func<INamedTypeSymbol, bool> isMatch)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly &&
                cache.GetValue(assembly, a => new StrongBox<bool>(DeclaresType(a, isMatch))).Value)
            {
                return true;
            }
        }

        return false;
    }

    private static bool DeclaresType(IAssemblySymbol assembly, Func<INamedTypeSymbol, bool> isMatch)
    {
        // A module's referenced assemblies are an ImmutableArray; the modules themselves are a lazy sequence, which
        // StackLinq does not start from
        foreach (var module in assembly.Modules)
        {
            if (module.ReferencedAssemblies
                .AsStackEnumerable()
                .Any(static identity => string.Equals(identity.Name, TypeConstants.CoreNamespace, StringComparison.Ordinal)))
            {
                return ContainsType(assembly.GlobalNamespace, isMatch);
            }
        }

        return false;
    }

    private static bool ContainsType(INamespaceOrTypeSymbol container, Func<INamedTypeSymbol, bool> isMatch)
    {
        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol @namespace when ContainsType(@namespace, isMatch):
                case INamedTypeSymbol type when ContainsType(type, isMatch):
                    return true;
                case INamedTypeSymbol type when isMatch(type):
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Fails the transpilation at <paramref name="node"/> when <paramref name="conversion"/> is an
    /// <see cref="IsImportedRefStructConversion">imported ref struct conversion</see> with no usable record (GSH0088
    /// when the assembly recorded nothing for it, GSH0089 when it cannot be used).
    /// </summary>
    /// <param name="conversion">The conversion.</param>
    /// <param name="node">The use.</param>
    /// <param name="viaMacroArgument">Whether the use is the argument of an operator macro.</param>
    /// <param name="context">The transpilation.</param>
    /// <returns>Whether it failed.</returns>
    public static bool TryFailUnusableConversion(IMethodSymbol? conversion, SyntaxNode node, bool viaMacroArgument,
        ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        return conversion != null && IsImportedRefStructConversion(conversion, compilation) &&
               FailProblems(conversion, node, viaMacroArgument, ref context);
    }

    /// <summary>
    /// Fails the transpilation at <paramref name="node"/> when the <c>operator true</c> that C# calls there is one of a
    /// struct of another assembly that its record does not define or cannot be used (GSH0088, GSH0089).
    /// </summary>
    /// <param name="truthOperator">The operator, declared in another assembly.</param>
    /// <param name="node">The condition.</param>
    /// <param name="context">The transpilation.</param>
    /// <returns>Whether it failed.</returns>
    public static bool TryFailUnusableOperator(IMethodSymbol truthOperator, SyntaxNode node,
        ref TranspileContext context) =>
        FailProblems(truthOperator, node, viaMacroArgument: false, ref context);

    private static bool FailProblems(IMethodSymbol member, SyntaxNode node, bool viaMacroArgument,
        ref TranspileContext context)
    {
        var failed = false;
        foreach (var problem in ImportedDeviceCodeRule.FindProblems(member, member,
                     context.Query.SemanticModel.Compilation, context.Emitter.Dialect.IsCuda))
        {
            if (problem.Descriptor == null)
            {
                continue;
            }

            object[] arguments = viaMacroArgument ? [.. problem.Arguments, ViaMacroArgument] : problem.Arguments;
            context.Reporter.Fail(problem.Descriptor, node, arguments);
            failed = true;
        }

        return failed;
    }
}
