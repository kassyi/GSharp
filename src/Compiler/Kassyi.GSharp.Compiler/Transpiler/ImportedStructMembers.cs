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
    /// Whether a G# assembly that <paramref name="compilation"/> references (one that references Kassyi.GSharp.Core)
    /// declares a <c>ref struct</c> with a user-defined conversion, whether or not it exported device code for it. Read
    /// once per assembly.
    /// </summary>
    /// <remarks>
    /// [WHY] A library that exported nothing (<c>GSharpExportDeviceCode=false</c>, or a version before the records)
    /// leaves no record to find, and the use still has to fail with GSH0088 instead of a C++ build error. A library
    /// built without G# is not scanned (every build would pay for the framework assemblies); a use of its conversion is
    /// failed by <see cref="ImportedDeviceCodeRule"/> in a kernel or device function and by
    /// <see cref="FailUnusableBodyConversions"/> in a struct's emitted body.
    /// </remarks>
    public static bool HasImportedRefStructConversions(Compilation compilation)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly &&
                s_hasConversionsByAssembly.GetValue(assembly, static a => new StrongBox<bool>(DeclaresConversions(a))).Value)
            {
                return true;
            }
        }

        return false;
    }

    private static bool DeclaresConversions(IAssemblySymbol assembly)
    {
        // A module's referenced assemblies are an ImmutableArray; the modules themselves are a lazy sequence, which
        // StackLinq does not start from
        foreach (var module in assembly.Modules)
        {
            if (module.ReferencedAssemblies
                .AsStackEnumerable()
                .Any(static identity => string.Equals(identity.Name, TypeConstants.CoreNamespace, StringComparison.Ordinal)))
            {
                return ContainsRefStructConversion(assembly.GlobalNamespace);
            }
        }

        return false;
    }

    private static bool ContainsRefStructConversion(INamespaceOrTypeSymbol container)
    {
        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol @namespace when ContainsRefStructConversion(@namespace):
                case INamedTypeSymbol type when ContainsRefStructConversion(type):
                    return true;
                case INamedTypeSymbol { IsRefLikeType: true } refStruct when
                    refStruct.GetMembers(WellKnownMemberNames.ImplicitConversionName).Length > 0 ||
                    refStruct.GetMembers(WellKnownMemberNames.ExplicitConversionName).Length > 0:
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
        var failed = false;
        foreach (var (descriptor, problemArguments) in FindUnusable(conversion, ref context))
        {
            object[] arguments = viaMacroArgument ? [.. problemArguments, ViaMacroArgument] : problemArguments;
            context.Reporter.Fail(descriptor, node, arguments);
            failed = true;
        }

        return failed;
    }

    /// <summary>
    /// Fails the transpilation at each implicit <see cref="IsImportedRefStructConversion">imported ref struct
    /// conversion</see> with no usable record in the bodies that the device definition of <paramref name="structSym"/>
    /// emits, when the transpilation does not look for a conversion at each expression
    /// (<see cref="StructConversionEmitter.HasEmittedStructConversions"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] The analyzer's <see cref="ImportedDeviceCodeRule"/> walks the conversions of a kernel or device function,
    /// not these bodies, and a library that does not reference Kassyi.GSharp.Core leaves the expression check closed
    /// (<see cref="HasImportedRefStructConversions"/>). The conversions come from the walk that
    /// <see cref="StructBodyDependencies"/> makes of the same bodies anyway, so a compilation pays for them in proportion
    /// to the bodies it writes, not to the assemblies it references.
    /// </remarks>
    /// <param name="structSym">The struct whose bodies are written.</param>
    /// <param name="context">The transpilation.</param>
    public static void FailUnusableBodyConversions(INamedTypeSymbol structSym, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        if (StructConversionEmitter.HasEmittedStructConversions(compilation))
        {
            return;
        }

        foreach (var (conversion, use) in StructBodyDependencies.GetImportedRefStructConversions(structSym, compilation))
        {
            foreach (var (descriptor, arguments) in FindUnusable(conversion, ref context))
            {
                context.Reporter.Fail(descriptor, use, arguments);
            }
        }
    }

    // The problems of the record of an imported ref struct conversion; empty for another conversion or a usable record
    private static ImmutableArray<(DiagnosticDescriptor Descriptor, object[] Arguments)> FindUnusable(
        IMethodSymbol? conversion, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        if (conversion == null || !IsImportedRefStructConversion(conversion, compilation))
        {
            return [];
        }

        var problems = ImmutableArray.CreateBuilder<(DiagnosticDescriptor Descriptor, object[] Arguments)>();
        // For the project's dialect: the analyzer transpiles for CUDA on behalf of a C++ project as well
        foreach (var problem in ImportedDeviceCodeRule.FindProblems(conversion, conversion, compilation,
                     context.Emitter.ChecksImportsForCuda))
        {
            if (problem.Descriptor is { } descriptor)
            {
                problems.Add((descriptor, problem.Arguments));
            }
        }

        return problems.ToImmutable();
    }
}
