namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Whether a call of a function without a body in the compilation may raise an exception, for
/// <see cref="DeviceFunctionTraps"/>: by the record of its assembly, or by its declaration.
/// </summary>
internal static class ImportedDeviceFunctionTraps
{
    // [WHY] A [GpuDeviceFunction] of another assembly is classified by what its assembly recorded; a record written
    // before the trait existed has no answer, and a function without a record may throw. A constructor or a computed
    // property of a struct of another assembly whose record brings its body runs that body, which the record does not
    // classify (as in ImportedDeviceFunctionEffects)
    internal static bool MayThrow(IMethodSymbol method, Compilation compilation)
    {
        if (DeviceExportTable.TryFindFunction(method, compilation, out var imported))
        {
            return imported.Record.Traits.MayThrow;
        }

        return method.HasAttribute(KnownAttributes.GpuDeviceFunction) ||
               ImportedDeviceFunctionEffects.HasImportedBody(method, compilation) ||
               !CannotThrowByDeclaration(method);
    }

    // The declaration says that the function raises nothing, for the cases below; any other function may throw
    private static bool CannotThrowByDeclaration(IMethodSymbol method) =>
        // Math, MathF and the methods of the primitive types over floating-point values: no checked operation, no
        // division of integers, no argument that can be null
        ExpressionTraps.IsFloatingPointMath(method) ||
        IsStoringConstructor(method) ||
        IsSynchronization(method);

    // The constructor of Nullable<T>, or of a type of System.Numerics over floating-point values (Vector2, Vector3,
    // Vector4, Quaternion, Complex): it stores its arguments. The other constructors of a value type without a body
    // check an argument (new Span<T>(array, start, length) raises when the range is outside the array) and may throw
    private static bool IsStoringConstructor(IMethodSymbol method) =>
        method is { MethodKind: MethodKind.Constructor, ContainingType: { IsValueType: true } type } &&
        (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ||
         (type.ContainingNamespace.IsSystemOrNumerics() && !type.ContainingNamespace.IsSystemNamespace() &&
          method.Parameters
              .AsStackEnumerable()
              .All(static p => p.RefKind == RefKind.None && ExpressionTraps.IsFloatingPoint(p.Type))));

    // The barriers, fences, warp operations and atomics of Kassyi.GSharp.Core: C# defines no exception for them. They
    // take the memory they use as ref arguments, whose evaluation is counted as an operand of the call, and their
    // checks (a mask no thread of the warp reached, ...) are not exceptions of C#. The asynchronous copies and inline
    // PTX are left out: they take arrays and spans, and the text of a PTX block is not known
    private static bool IsSynchronization(IMethodSymbol method) =>
        method.ContainingType is { } type &&
        type.ContainingNamespace.IsCoreNamespace() &&
        DeviceIntrinsicEffects.IsMemoryIntrinsic(method) &&
        !method.Name.StartsWith(TypeConstants.GpuMacros.CopyAsync, StringComparison.Ordinal) &&
        !method.Name.StartsWith(TypeConstants.GpuMacros.InlinePtx, StringComparison.Ordinal);
}
