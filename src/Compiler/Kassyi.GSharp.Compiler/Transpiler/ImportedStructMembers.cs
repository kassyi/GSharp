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
    /// Whether an assembly that <paramref name="compilation"/> references declares a <c>ref struct</c> with a
    /// user-defined conversion that <see cref="IsImportedRefStructConversion"/> may hold, whether or not the assembly
    /// exported device code for it, or references Kassyi.GSharp.Core at all. Read once per assembly.
    /// </summary>
    /// <remarks>
    /// [WHY] A library that exported nothing (<c>GSharpExportDeviceCode=false</c>, a version before the records, or a
    /// library built without G#) leaves no record to find, and the use still has to fail with GSH0088 instead of a C++
    /// build error. The answer opens <see cref="StructConversionEmitter.HasEmittedStructConversions"/>, so it may say
    /// yes for a conversion that no use reaches, never no for one that a use reaches.
    /// </remarks>
    public static bool HasImportedRefStructConversions(Compilation compilation)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly &&
                s_hasConversionsByAssembly.GetValue(assembly,
                    static a => new StrongBox<bool>(ContainsRefStructConversion(a.GlobalNamespace))).Value)
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] Namespaces and types only: the members of a type are read for a ref struct alone, so that the scan does not
    // read every method of every referenced assembly (the framework included)
    private static bool ContainsRefStructConversion(INamespaceSymbol @namespace)
    {
        // The nested namespaces are a lazy sequence, which StackLinq does not start from
        foreach (var nested in @namespace.GetNamespaceMembers())
        {
            if (ContainsRefStructConversion(nested))
            {
                return true;
            }
        }

        return @namespace.GetTypeMembers()
            .AsStackEnumerable()
            .Any(DeclaresRefStructConversion);
    }

    // The type, or a type nested in it, is a ref struct that IsImportedRefStructConversion may take a conversion of
    private static bool DeclaresRefStructConversion(INamedTypeSymbol type) =>
        (type is { TypeKind: TypeKind.Struct, IsRefLikeType: true } &&
         EmittedUserTypes.IsEmittedUserType(type) &&
         !type.ContainingNamespace.IsCoreNamespace() &&
         (type.GetMembers(WellKnownMemberNames.ImplicitConversionName).Length > 0 ||
          type.GetMembers(WellKnownMemberNames.ExplicitConversionName).Length > 0)) ||
        type.GetTypeMembers()
            .AsStackEnumerable()
            .Any(DeclaresRefStructConversion);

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
        if (conversion == null || !IsImportedRefStructConversion(conversion, compilation))
        {
            return false;
        }

        var failed = false;
        // For the project's dialect: the analyzer transpiles for CUDA on behalf of a C++ project as well
        foreach (var problem in ImportedDeviceCodeRule.FindProblems(conversion, conversion, compilation,
                     context.Emitter.ChecksImportsForCuda))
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
