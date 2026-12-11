using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Provides code emission services for method signatures, parameter qualifiers, and target-specific function prefixes.
/// </summary>
internal static class MethodSignatureTranspiler
{
    /// <summary>
    /// Writes the signature of a kernel entry point or of a device function that does not suspend. A kernel with a state
    /// machine (<paramref name="hasContext"/>) takes its per-thread context as the last parameter before the auto result.
    /// A CUDA device function that reaches a dynamic <c>SharedMemory&lt;T&gt;</c> declaration is a template over the
    /// table type of its kernel and takes the table as the last parameter (<see cref="DynamicSharedMemoryEmitter"/>). The
    /// native stack form of a device function that reaches a warp collective takes the offset of its frame as the last
    /// parameter (<see cref="StackWarpEmitter"/>). A CUDA device function that reaches <c>Warp.ActiveMask()</c> takes the
    /// mask of the lanes of its caller's iteration as the last parameter (<see cref="IterationMaskEmitter"/>).
    /// </summary>
    /// <param name="plan">The method.</param>
    /// <param name="hasContext">Whether the kernel runs as a state machine with a per-thread context.</param>
    /// <param name="context">The transpile context.</param>
    /// <param name="copiedParameters">
    /// The parameters of a kernel with a state machine that the body reads from its context; their incoming value gets the
    /// <c>__gsharp_in_</c> prefix.
    /// </param>
    public static void WriteMethodSignature(in MethodEmissionPlan plan, bool hasContext, ref TranspileContext context,
        IReadOnlyCollection<string>? copiedParameters = null)
    {
        var method = plan.Declaration;
        var methodSymbol = plan.Symbol;
        var isDevice = plan.Kind != MethodEmissionKind.Kernel;
        var receiver = isDevice ? ReceiverParameter.Plan(in plan) : default;
        if (receiver.FailsUnsupported && methodSymbol != null)
        {
            var reason = GpuCodeConstraints.GetInstanceDeviceFunctionProblem(
                             methodSymbol, context.Query.SemanticModel.Compilation) ??
                         GpuCodeConstraints.InstanceSuspendingReason;
            context.Reporter.Fail(
                GSharpDiagnostics.InstanceDeviceFunctionNotSupported,
                method.Identifier.GetLocation(),
                ExtensionBlocks.GetHostTypeName(methodSymbol),
                methodSymbol.Name,
                reason);
        }

        FailUnsupportedParameterTypes(methodSymbol, ref context);

        string methodName;
        string? contextName = null;
        var takesTable = isDevice && methodSymbol != null &&
                         DynamicSharedMemoryEmitter.TakesTable(methodSymbol, context.Emitter.Dialect,
                             context.Query.SemanticModel.Compilation);
        var takesIterationMask = isDevice && methodSymbol != null &&
                                 IterationMaskEmitter.Takes(methodSymbol, ref context);
        var takesWarpFrame = isDevice && methodSymbol != null &&
                             StackWarpEmitter.TakesFrame(methodSymbol, context.Emitter.Dialect,
                                 context.Query.SemanticModel.Compilation);
        if (isDevice)
        {
            StackLinqParameterTemplate.AppendHeader(methodSymbol,
                takesTable ? DynamicSharedMemoryEmitter.TableTypeParameter : null, ref context);
            WriteDeviceMethodPrefix(methodSymbol, ref context);
            methodName = methodSymbol != null && CppNameResolver.IsEmittedDeviceFunction(methodSymbol, context.Emitter.Dialect)
                ? GlobalCppNames.GetFunctionName(methodSymbol)
                : method.Identifier.Text;
        }
        else
        {
            // A kernel is named only from its symbol (GlobalCppNames.GetKernelName); without one there is no entry point
            if (methodSymbol is null)
            {
                return;
            }

            NullableLayoutAssertEmitter.Write(methodSymbol, ref context);
            TupleLayoutAssertEmitter.Write(methodSymbol, ref context);
            WriteKernelMethodPrefix(ref context);
            methodName = context.Emitter.Dialect.IsCuda && context.Emitter.TwoFormsPlan.HasTwoForms
                ? context.Emitter.TwoFormsPlan.GetKernelName(context.Emitter.CurrentKernelForm)
                : GlobalCppNames.GetKernelName(methodSymbol);
            if (hasContext)
            {
                contextName = GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.Kernel.ContextPrefix, methodSymbol);
            }
        }

        context.Emitter.Writer.Append($" {methodName}");
        using (context.Emitter.Writer.Parentheses())
        {
            if (receiver.Type is { } receiverType)
            {
                StructOrdering.RegisterUsedStructIfApplicable(receiverType, ref context);
                context.Emitter.Writer.AppendIf(receiver.IsConst, "const ");
                context.Emitter.Dialect.AppendType(ref context, receiverType);
                context.Emitter.Writer.Append($"* {GSharpInternalNames.Lowering.ReceiverParameter}");
                context.Emitter.Writer.AppendIf(method.ParameterList.Parameters.Count > 0, ", ");
            }

            WriteParameters(method.ParameterList.Parameters, isDevice, ref context,
                contextName != null ? copiedParameters : null);

            var hasPrecedingParams = receiver.HasParameter || method.ParameterList.Parameters.Count > 0;
            if (takesTable)
            {
                DynamicSharedMemoryEmitter.AppendTableParameter(hasPrecedingParams, ref context);
            }

            // The native stack form of a device function that reaches a warp collective takes the offset of its frame
            if (takesWarpFrame)
            {
                StackWarpEmitter.AppendFrameParameter(hasPrecedingParams, ref context);
            }

            // The lanes of the caller's iteration, after the table that a CUDA device function may also take
            if (takesIterationMask)
            {
                IterationMaskEmitter.AppendParameter(hasPrecedingParams || takesTable, ref context);
            }

            if (contextName != null)
            {
                if (hasPrecedingParams)
                {
                    context.Emitter.Writer.Append(", ");
                }

                context.Emitter.Writer
                    .Append(contextName)
                    .Append("* ").Append(GSharpInternalNames.StateMachine.Context);
            }

            // A plan with an auto result always has a symbol
            if (isDevice || methodSymbol is null)
            {
                return;
            }

            var written = hasPrecedingParams || contextName != null;
            var hidden = KernelHiddenParameters.For(method, methodSymbol, context.Query.SemanticModel,
                context.Emitter.Dialect.IsCuda);
            if (hidden.ResultBuffer)
            {
                context.Emitter.Writer.AppendIf(written, ", ");
                context.Emitter.Dialect.AppendType(ref context, methodSymbol.ReturnType);
                context.Emitter.Writer.Append($"* __restrict__ {GSharpInternalNames.ReturnValue.Buffer}");
                written = true;
            }

            // The scratch of the grid strategy of AsParallel() aggregates, which the CUDA launcher allocates
            // (KernelHostModel.GridScratchSlotBytes, ParallelAggregatePlanner)
            if (hidden.GridScratch)
            {
                context.Emitter.Writer.AppendIf(written, ", ");
                context.Emitter.Writer.Append($"unsigned char* __restrict__ {GSharpInternalNames.StackLinq.GridScratch}");
                written = true;
            }

            // The epoch of the launch, last: the record and the abort word of a failing thread (Prelude.cu,
            // __gsharp_launch_epoch), which the CUDA launcher passes (KernelLaunchEmitter)
            if (hidden.LaunchEpoch)
            {
                context.Emitter.Writer.AppendIf(written, ", ");
                context.Emitter.Writer.Append($"unsigned int {GSharpInternalNames.Launcher.Epoch}");
            }
        }
    }

    /// <summary>
    /// Writes the signature of a device function that may suspend (CPU dialects):
    /// <c>template &lt;typename TRoot&gt; bool f(params, Frame* __gsharp_ctx, TRoot* __gsharp_root[, R* __gsharp_result])</c>.
    /// It returns whether the call completed; the root is the kernel context that owns the warp exchange.
    /// </summary>
    public static void WriteSuspendingDeviceSignature(MethodDeclarationSyntax method, IMethodSymbol methodSymbol,
        IReadOnlyCollection<string> copiedParameters, ref TranspileContext context)
    {
        if (GpuCodeConstraints.GetInstanceDeviceFunctionProblem(
                methodSymbol, context.Query.SemanticModel.Compilation) is { } reason)
        {
            context.Reporter.Fail(
                GSharpDiagnostics.InstanceDeviceFunctionNotSupported,
                method.Identifier.GetLocation(),
                ExtensionBlocks.GetHostTypeName(methodSymbol),
                methodSymbol.Name,
                reason);
        }

        FailUnsupportedParameterTypes(methodSymbol, ref context);

        var methodName = CppNameResolver.IsEmittedDeviceFunction(methodSymbol, context.Emitter.Dialect)
            ? GlobalCppNames.GetFunctionName(methodSymbol)
            : method.Identifier.Text;
        var inlineKeyword = GetInliningKeyword(methodSymbol, context.Emitter.Dialect.IsCuda);
        StackLinqParameterTemplate.AppendHeader(methodSymbol, "TRoot", ref context);
        context.Emitter.Writer.Append($"{inlineKeyword} bool {methodName}");
        using (context.Emitter.Writer.Parentheses())
        {
            WriteParameters(method.ParameterList.Parameters, true, ref context, copiedParameters);
            if (method.ParameterList.Parameters.Count > 0)
            {
                context.Emitter.Writer.Append(", ");
            }

            context.Emitter.Writer
                .Append(GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.SuspendingCall.FrameTypePrefix, methodSymbol))
                .Append($"* {GSharpInternalNames.StateMachine.Context}, TRoot* {GSharpInternalNames.SuspendingCall.Root}");

            if (!methodSymbol.ReturnsVoid)
            {
                context.Emitter.Writer.Append(", ");
                // A SharedMemory<T> result slot is a T*, as the frame slot the caller passes (#2406)
                SharedMemoryStorageType.Append(ref context, methodSymbol.ReturnType);
                context.Emitter.Writer.Append($"* {GSharpInternalNames.SuspendingCall.Result}");
            }
        }
    }

    // [WHY] Checked here rather than in WriteParameters, which also runs for the CPU host launcher
    // and would record the same parameter twice.
    private static void FailUnsupportedParameterTypes(IMethodSymbol? methodSymbol, ref TranspileContext context)
    {
        if (methodSymbol is null)
        {
            return;
        }

        var isKernel = methodSymbol.HasAttribute(KnownAttributes.GpuKernel);
        foreach (var parameter in methodSymbol.Parameters)
        {
            // A string parameter is passed as a view by value; ref, out and in have no device form
            if (!isKernel && parameter.RefKind != RefKind.None && GpuCodeConstraints.IsString(parameter.Type) &&
                parameter.TryGetDeclaringSyntax<ParameterSyntax>(out var stringRefSyntax))
            {
                context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, stringRefSyntax,
                    DeviceStringEmitter.ReferenceParameter);
                continue;
            }

            // A device function parameter that holds a reference to a managed object has no C++ type (GSH0112, which the
            // analyzer reports as well; object, Delegate and dynamic are GSH0003)
            if (!isKernel &&
                KernelDeclaration.FindDeviceFunctionManagedReference(parameter.Type) is { } reference &&
                GpuCodeConstraints.GetRuntimeOnlyTypeName(reference) is null &&
                !GpuCodeConstraints.IsHeapObjectType(parameter.Type) &&
                parameter.TryGetDeclaringSyntax<ParameterSyntax>(out var referenceSyntax))
            {
                context.Reporter.Fail(
                    GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation,
                    referenceSyntax,
                    parameter.Name,
                    $"device function '{ExtensionBlocks.GetHostTypeName(methodSymbol)}.{methodSymbol.Name}'",
                    IteratorTypeResolver.FormatType(parameter.Type));
                continue;
            }

            if (!GpuCodeConstraints.IsFunctionPointer(parameter.Type) ||
                !parameter.TryGetDeclaringSyntax<ParameterSyntax>(out var paramSyntax) ||
                paramSyntax.Type is not { } typeSyntax)
            {
                continue;
            }

            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, typeSyntax, typeSyntax.Kind().ToString());
        }
    }

    internal static void WriteParameterDeclaration(
        ParameterSyntax p, ITypeSymbol? typeSymbol, IParameterSymbol? parameterSymbol, ref TranspileContext context,
        bool byConstReference = false)
    {
        var isReadOnly = parameterSymbol != null && parameterSymbol.HasAttribute(KnownAttributes.GpuReadOnly);
        var isKernel = parameterSymbol?.ContainingSymbol is IMethodSymbol method &&
                       method.HasAttribute(KnownAttributes.GpuKernel);
        var isReadOnlyRef = context.Emitter.IsParameterPassedByAddress(parameterSymbol) ||
                            (!isKernel &&
                             (parameterSymbol is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter } ||
                              p.Modifiers.Any(SyntaxKind.InKeyword) ||
                              p.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)));
        var isArray = typeSymbol.IsArrayLikeType();

        // A readonly SharedMemory<T> is a readonly ref struct: the handle cannot be assigned, the elements it holds can
        // be written. The const that the dialect writes after the element type (T* const) is on the handle, not on
        // the elements (#2406).
        if ((((isReadOnly && !isArray) || isReadOnlyRef) && !typeSymbol.IsSharedMemoryType()) || byConstReference)
        {
            context.Emitter.Writer.Append("const ");
        }

        context.Emitter.Dialect.AppendParameter(ref context, p, typeSymbol, parameterSymbol);
        context.Emitter.Writer.AppendIf(byConstReference, "&");
    }

    // [WHY] The entry of a state machine kernel runs once per resume of every thread, and only its first entry reads the
    // incoming array: it copies it into the frame (WriteCopiedParameterInitialization), which holds the parameter that the
    // body assigns. Passing the 16-byte array view by value makes the native build (without /Og) copy it with rep movsb on
    // every resume; a const reference reads the caller's value once, with the same C# meaning. A parameter that is not
    // copied (no split point, ref, out, in, address taken) is the one the body reads and writes, so it stays by value.
    private static bool PassesIncomingArrayByConstReference(
        ITypeSymbol? typeSymbol, IParameterSymbol? parameterSymbol, bool isCopied, ref TranspileContext context) =>
        isCopied &&
        !context.Emitter.Dialect.IsCuda &&
        typeSymbol.IsArrayLikeType() &&
        parameterSymbol is { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol owner } &&
        // A suspending device function is declared ahead of its definition with the parameter by value
        owner.HasAttribute(KnownAttributes.GpuKernel) &&
        !context.Emitter.IsParameterPassedByAddress(parameterSymbol);

    /// <param name="parameters">The parameters to write.</param>
    /// <param name="isDevice">Whether the parameters belong to a device function.</param>
    /// <param name="context">The transpile context.</param>
    /// <param name="copiedParameters">
    /// Parameters that the body reads from its frame; their incoming value gets the <c>__gsharp_in_</c> prefix.
    /// </param>
    public static void WriteParameters(SeparatedSyntaxList<ParameterSyntax> parameters, bool isDevice,
        ref TranspileContext context, IReadOnlyCollection<string>? copiedParameters = null)
    {
        if (parameters.Count == 0)
        {
            return;
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].Type == null)
            {
                continue;
            }

            WriteParameter(parameters[i], isDevice, ref context, copiedParameters);
            if (i < parameters.Count - 1)
            {
                context.Emitter.Writer.Append(", ");
            }
        }
    }

    /// <summary>Writes one parameter of <see cref="WriteParameters"/>: <c>&lt;type&gt; &lt;name&gt;</c>.</summary>
    internal static void WriteParameter(ParameterSyntax p, bool isDevice, ref TranspileContext context,
        IReadOnlyCollection<string>? copiedParameters = null)
    {
        if (p.Type == null)
        {
            return;
        }

        var paramSemanticModel = context.Query.SemanticModel.Compilation.GetSemanticModel(p.SyntaxTree);
        var typeSymbol = paramSemanticModel.GetTypeSymbol(p.Type);

        StructOrdering.RegisterUsedStructIfApplicable(typeSymbol, ref context);

        var paramSymbol = paramSemanticModel.GetDeclaredSymbol<IParameterSymbol>(p);

        // No __restrict__ on a pointer parameter: C# lets two pointer arguments address the same memory, and the
        // kernel then reads through one what it wrote through the other (#979)
        var isCopied = copiedParameters != null && Contains(copiedParameters, p.Identifier.ValueText);
        WriteParameterDeclaration(p, typeSymbol, paramSymbol, ref context,
            PassesIncomingArrayByConstReference(typeSymbol, paramSymbol, isCopied, ref context));

        context.Emitter.Writer.Append(' ');
        if (isCopied)
        {
            context.Emitter.Writer.Append(GSharpInternalNames.StateMachine.CopiedParameterPrefix);
        }

        context.Emitter.Writer.AppendCppName(
            CppNameResolver.Resolve(paramSymbol, p.Identifier.ValueText, context.Emitter.Dialect));
    }

    private static bool Contains(IReadOnlyCollection<string> names, string name)
    {
        foreach (var candidate in names)
        {
            if (candidate == name)
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteDeviceMethodPrefix(IMethodSymbol? methodSymbol, ref TranspileContext context)
    {
        var inlineKeyword = GetInliningKeyword(methodSymbol, context.Emitter.Dialect.IsCuda);
        context.Emitter.Writer.Append(context.Emitter.Dialect.IsCuda ? $"{inlineKeyword} __device__ " : $"{inlineKeyword} ");

        var returnType = methodSymbol?.ReturnType;
        if (returnType is { SpecialType: not SpecialType.System_Void })
        {
            // A SharedMemory<T> is the pointer to its memory, as it is for a parameter and a local. A readonly
            // reference to it is readonly on the handle, not on the elements it holds: T* const& (#2406)
            var isSharedMemory = returnType is INamedTypeSymbol { TypeArguments.Length: 1 } && returnType.IsSharedMemoryType();

            // C# ref returns map onto C++ lvalue references; 'ref readonly' adds const.
            var isReadOnlyReturn = methodSymbol is { RefKind: RefKind.RefReadOnly };
            CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, isReadOnlyReturn && !isSharedMemory, returnType);

            if (isSharedMemory && returnType is INamedTypeSymbol { TypeArguments.Length: 1 } sharedMemory)
            {
                context.Emitter.Dialect.AppendType(ref context, sharedMemory.TypeArguments[0]);
                context.Emitter.Writer.Append('*');
                context.Emitter.Writer.AppendIf(methodSymbol is { RefKind: RefKind.RefReadOnly }, " const");
            }
            else
            {
                context.Emitter.Dialect.AppendType(ref context, returnType);
                CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, isReadOnlyReturn, returnType);
            }

            if (methodSymbol is { RefKind: RefKind.Ref or RefKind.RefReadOnly })
            {
                context.Emitter.Writer.Append("&");
            }
        }
        else
        {
            context.Emitter.Writer.Append("void");
        }
    }

    // On the CPU a function that must not be inlined is still declared inline, so that each translation unit that
    // includes it holds a weak definition instead of a second strong one; CUDA keeps one module per unit
    private static string NoInlineKeyword(bool isCuda) => isCuda ? "__noinline__" : "inline __noinline__";

    private static string GetInliningKeyword(IMethodSymbol? methodSymbol, bool isCuda)
    {
        if (methodSymbol == null)
        {
            return "inline";
        }

        foreach (var attr in methodSymbol.GetAttributes())
        {
            if (attr.IsAttribute(KnownAttributes.GpuInline))
            {
                return "__forceinline__";
            }

            if (attr.IsAttribute(KnownAttributes.GpuNoInline))
            {
                return NoInlineKeyword(isCuda);
            }

            if (attr.IsAttribute(KnownAttributes.MethodImpl))
            {
                var opt = ExtractMethodImplOptions(attr);
                if ((opt & MethodImplOptions.AggressiveInlining) != 0)
                {
                    return "__forceinline__";
                }

                if ((opt & MethodImplOptions.NoInlining) != 0)
                {
                    return NoInlineKeyword(isCuda);
                }
            }
        }

        return "inline";
    }

    private static MethodImplOptions ExtractMethodImplOptions(AttributeData attr) =>
        attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is int or short
            ? (MethodImplOptions)Convert.ToInt32(attr.ConstructorArguments[0].Value)
            : default;

    private static void WriteKernelMethodPrefix(ref TranspileContext context)
    {
        // Auto-allocate feature: GpuKernel methods are now allowed to return values.
        context.Emitter.Writer.Append(context.Emitter.Dialect.IsCuda
            ? "extern \"C\" __global__ void"
            : "extern \"C\" __declspec(dllexport) void");
    }
}
