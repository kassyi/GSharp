using Kassyi.GSharp.Compiler.Aot;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Models;

namespace Kassyi.GSharp.Compiler;

/// <summary>
/// The results of a device function that <see cref="GpuKernelGenerator"/> does not transpile: a generic declaration
/// that is left out (GSH0123), a failure that stopped it (GSH0102), or an internal error (GSH0048).
/// </summary>
internal static class DeviceMethodResults
{
    /// <summary>
    /// The result of a generic device function that <see cref="GenericDefinitions.IsLeftOut"/> leaves out: GSH0123 at
    /// the name of <paramref name="bodyDeclaration"/>, where the analyzer reports it, and a record that says the
    /// function was not transpiled (GSH0089 for a consumer).
    /// </summary>
    public static TranspiledDeviceMethodResult LeftOutGeneric(IMethodSymbol methodSymbol,
        MethodDeclarationSyntax bodyDeclaration, Compilation compilation)
    {
        var failure = new TranspileFailure(GSharpDiagnostics.GenericDeviceFunctionNotCompiled,
            bodyDeclaration.Identifier.GetLocation(), [methodSymbol.Name, GenericDefinitions.NotSupportedReason]);
        return NotTranspiled(methodSymbol, compilation, failure, CreateFailedFunctionRecord(methodSymbol, ""));
    }

    /// <summary>
    /// The result of an async device function that <see cref="AsyncDefinitions.IsLeftOut"/> leaves out: GSH0046 at each
    /// place the analyzer reports it, stated as <c>#error</c> in both dialects. No body is written, so the function
    /// never runs without its builder.
    /// </summary>
    public static TranspiledDeviceMethodResult LeftOutAsync(IMethodSymbol methodSymbol, Compilation compilation) =>
        NotTranspiled(methodSymbol, compilation, CreateAsyncFailures(methodSymbol),
            CreateFailedFunctionRecord(methodSymbol, ""));

    /// <summary>The failures of the left-out async <paramref name="method"/>: GSH0046 at each of <see cref="AsyncDefinitions.FindLocations"/>.</summary>
    public static ImmutableArray<TranspileFailure> CreateAsyncFailures(IMethodSymbol method)
    {
        var failures = ImmutableArray.CreateBuilder<TranspileFailure>();
        AsyncDefinitions.FindLocations(method)
            .AsStackEnumerable()
            .Select(static location => new TranspileFailure(GSharpDiagnostics.AsyncYieldInKernelProhibited, location, []))
            .AddTo(failures);
        return failures.ToImmutable();
    }

    /// <summary>
    /// A device function that is not transpiled: both dialects state <paramref name="failure"/> as <c>#error</c>.
    /// </summary>
    public static TranspiledDeviceMethodResult NotTranspiled(IMethodSymbol methodSymbol, Compilation compilation,
        TranspileFailure failure, DeviceExportRecord export) =>
        NotTranspiled(methodSymbol, compilation, [failure], export);

    /// <summary>
    /// A device function that is not transpiled for several reasons: both dialects state each of
    /// <paramref name="failures"/> as <c>#error</c>.
    /// </summary>
    public static TranspiledDeviceMethodResult NotTranspiled(IMethodSymbol methodSymbol, Compilation compilation,
        ImmutableArray<TranspileFailure> failures, DeviceExportRecord export)
    {
        var errorSource = NativeModuleAssembler.FormatTranspileFailures(
            failures.AsStackEnumerable().Select(static failure => failure.Format()).ToArray());
        return new TranspiledDeviceMethodResult(
            HostClassHeader.Create(methodSymbol.ContainingType, compilation),
            methodSymbol.Name,
            "", errorSource, "", errorSource,
            default, default, "",
            Export: export);
    }

    /// <summary>A device function whose transpilation threw: the exception in both dialects (GSH0048).</summary>
    public static TranspiledDeviceMethodResult InternalError(IMethodSymbol methodSymbol, Compilation compilation,
        Exception exception)
    {
        var errorSource = $"/*\n{exception}\n*/\n#error \"Internal Compiler Error: Check comments for details\"\n";
        var internalError = exception.ToString();
        var header = default(HostClassHeader);
        try
        {
            header = HostClassHeader.Create(methodSymbol.ContainingType, compilation);
        }
        catch (Exception naming) when (naming is not OperationCanceledException)
        {
            // [WHY] This handler runs because the transpilation failed, so it must not fail itself: a throw here would
            // end the whole generator run (CS8785) and drop the code of every kernel, with the first failure unreported.
            // The class is read only for the managed forms of a function, which a failed one has none of, so the empty
            // header is never used; both failures go into the GSH0048 text.
            internalError += $"\nThe class of the function could not be named either:\n{naming}";
        }

        return new TranspiledDeviceMethodResult(
            header,
            methodSymbol.Name,
            "", errorSource, "", errorSource, default, default, internalError);
    }

    /// <summary>
    /// The record of a function whose records could not be built: failed in both dialects, with the message.
    /// </summary>
    public static DeviceExportRecord CreateFailedFunctionRecord(IMethodSymbol method, string internalError)
    {
        var cppName = GlobalCppNames.GetFunctionName(method);
        var names = new DeviceExportRecord.ExportNames(
            CppName: cppName,
            CppFullName: GlobalCppNames.TryGetFullName(cppName, out var fullName) ? fullName : "",
            DefinedNames: default,
            DefinedIds: default,
            DefinedFullNames: default);
        return new DeviceExportRecord(
            DeviceExportRecord.FunctionKind,
            method.OriginalDefinition.GetDocumentationCommentId() ?? cppName,
            names,
            Cuda: DeviceExportRecord.DialectText.NotTranspiled,
            Cpp: DeviceExportRecord.DialectText.NotTranspiled,
            DeviceExportRecord.FunctionTraits.None,
            internalError);
    }
}
