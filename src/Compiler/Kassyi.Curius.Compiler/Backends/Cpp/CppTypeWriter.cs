namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// Emits C++ type spellings (<c>SharedMemory&lt;T&gt;</c> as <c>T*</c>) and parameter signatures
/// without depending on <c>TranspileContext</c> or syntax nodes.
/// </summary>
internal static class CppTypeWriter
{
    /// <summary>
    /// Emits the target C++ type representation for <paramref name="typeSymbol"/> into <paramref name="context"/>;
    /// a <c>SharedMemory&lt;T&gt;</c> is written as <c>T*</c>.
    /// </summary>
    public static void AppendType<TServices>(in CppTypeContext<TServices> context, ITypeSymbol? typeSymbol)
        where TServices : struct, ICppTypeServices
    {
        typeSymbol = context.Services.SubstituteTypeParameters(typeSymbol);

        if (typeSymbol is null)
        {
            context.Writer.Append("void");
            return;
        }

        if (typeSymbol is ITypeParameterSymbol typeParam)
        {
            ReportUnsubstitutedTypeParameter(in context, typeParam);
            return;
        }

        if (typeSymbol is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } enumUnderlyingType })
        {
            typeSymbol = enumUnderlyingType;
        }

        if (typeSymbol is INamedTypeSymbol { TypeArguments.Length: 1 } sharedMemory && typeSymbol.IsSharedMemoryType())
        {
            // Every spelling of a SharedMemory<T> is the pointer: CUDA has no wrapper type, and the CPU frame holds
            // the pointer the wrapper would hold
            AppendType(in context, sharedMemory.TypeArguments[0]);
            context.Writer.Append('*');
            return;
        }

        if (TryAppendSpecialType(in context, typeSymbol))
        {
            return;
        }

        context.Services.RegisterUsedStruct(typeSymbol);

        if (typeSymbol is INamedTypeSymbol userType &&
            context.Services.TryGetUserTypeName(userType) is { } userTypeName)
        {
            context.Writer.Append(userTypeName);
            return;
        }

        context.Writer.AppendFullyQualifiedCppName(typeSymbol, tryGetUserTypeName: null);

        if (typeSymbol is not INamedTypeSymbol { IsGenericType: true } namedType)
        {
            return;
        }

        AppendGenericArguments(in context, namedType);
    }

    /// <summary>
    /// Emits the target C++ parameter type: an array as <c>CuriusArray&lt;T&gt;</c> (<c>const T</c> with
    /// <c>[GpuReadOnly]</c>), a <c>SharedMemory&lt;T&gt;</c> as <c>T*</c>, and a pointer for <c>ref</c> / <c>out</c>
    /// (and <c>in</c> outside kernels or when <paramref name="isPassedByAddress"/> holds); a kernel's <c>ref</c> array
    /// that <paramref name="isArrayPassedByValue"/> names is a value.
    /// </summary>
    public static void AppendParameter<TServices>(
        in CppTypeContext<TServices> context,
        ITypeSymbol? typeSymbol,
        IParameterSymbol? parameterSymbol,
        bool isPassedByAddress,
        bool isArrayPassedByValue = false)
        where TServices : struct, ICppTypeServices
    {
        var isKernel = parameterSymbol?.ContainingSymbol is IMethodSymbol method &&
                       method.HasAttribute(KnownAttributes.GpuKernel);
        var isRefPointer = parameterSymbol is not null
            ? (isKernel
                ? (parameterSymbol.RefKind is RefKind.Ref or RefKind.Out && !isArrayPassedByValue) || isPassedByAddress
                : parameterSymbol.IsPassedByPointer(isKernel: false))
            : isPassedByAddress;

        var isReadOnly = parameterSymbol is not null && parameterSymbol.HasAttribute(KnownAttributes.GpuReadOnly);
        var isArray = typeSymbol.TryGetArrayLikeElementType(out var elementType);

        if (typeSymbol.IsSharedMemoryType())
        {
            AppendType(in context, typeSymbol);
            if (parameterSymbol is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter })
            {
                // The handle is readonly, its elements are not: int* const* (#2406)
                context.Writer.Append(" const");
            }
        }
        else if (parameterSymbol is not null && StackLinqParameterTypes.IsTemplated(parameterSymbol, context.Dialect))
        {
            // A StackLinq query, and a delegate on the device, have no C++ name to write: the device function is a
            // template over its type
            context.Writer.Append(StackLinqParameterTypes.GetTypeParameterName(parameterSymbol, context.Dialect));
        }
        else if (parameterSymbol is not null && StackLinqParameterTypes.IsLocalFunctionParameter(parameterSymbol))
        {
            context.Writer.Append("auto");
        }
        else if (typeSymbol is { SpecialType: SpecialType.System_String })
        {
            // A string parameter is a view of UTF-16 code units (StringView.hpp, added to a module that names it)
            context.Writer.Append(CuriusInternalNames.Prelude.StringView);
        }
        else if (isArray)
        {
            context.Writer.Append("CuriusArray<");
            if (isReadOnly)
            {
                context.Writer.Append("const ");
            }

            AppendType(in context, elementType);
            context.Writer.Append(">");
        }
        else
        {
            AppendType(in context, typeSymbol);
        }

        if (isRefPointer)
        {
            context.Writer.Append("*");
        }
    }

    private static void ReportUnsubstitutedTypeParameter<TServices>(
        in CppTypeContext<TServices> context,
        ITypeParameterSymbol typeParam)
        where TServices : struct, ICppTypeServices
    {
        context.Services.ReportUnsubstitutedTypeParameter(typeParam);
        context.Writer.Append("/*unsupported:TypeParameter*/");
    }

    /// <summary>
    /// Whether <paramref name="dialect"/> writes the delegate type <paramref name="typeSymbol"/> as <c>auto</c>, which
    /// names no type: a declaration or a null value of it needs the type of its initializer.
    /// </summary>
    public static bool IsSpelledAsAuto(ITranspilerDialect dialect, ITypeSymbol typeSymbol) =>
        dialect.IsCuda && typeSymbol.TypeKind == TypeKind.Delegate;

    // The forms written without the type's C++ name: arrays, delegates, pointers, WMMA fragments, dialect-mapped types
    private static bool TryAppendSpecialType<TServices>(in CppTypeContext<TServices> context, ITypeSymbol typeSymbol)
        where TServices : struct, ICppTypeServices
    {
        if (typeSymbol.TryGetArrayLikeElementType(out var elementType))
        {
            context.Writer.Append("CuriusArray<");
            AppendType(in context, elementType);
            context.Writer.Append(">");
            return true;
        }

        if (IsSpelledAsAuto(context.Dialect, typeSymbol))
        {
            context.Writer.Append("auto");
            return true;
        }

        if (TryAppendDelegateType(in context, typeSymbol))
        {
            return true;
        }

        if (typeSymbol is IFunctionPointerTypeSymbol)
        {
            // [WHY] Function pointers have no type-then-name C++ spelling and host pointers are invalid on the device.
            // Declaration sites report CURI0003; this placeholder only keeps the emitted signature well-formed.
            context.Writer.Append("void*");
            return true;
        }

        if (typeSymbol is IPointerTypeSymbol pointer)
        {
            AppendType(in context, pointer.PointedAtType);
            context.Writer.Append("*");
            return true;
        }

        return TryAppendWmmaType(in context, typeSymbol) ||
               TryAppendMappedType(in context, typeSymbol);
    }

    private static bool TryAppendWmmaType<TServices>(in CppTypeContext<TServices> context, ITypeSymbol typeSymbol)
        where TServices : struct, ICppTypeServices
    {
        if (typeSymbol.IsWmmaMarkerType())
        {
            if (WmmaTypeSyntaxHelper.TryGetShapeDimensions(typeSymbol, out var sm, out var sn, out var sk))
            {
                context.Writer.Append($"{CuriusInternalNames.Wmma.Shape}<{sm}, {sn}, {sk}>");
                return true;
            }

            if (WmmaTypeSyntaxHelper.TryGetLayoutCppName(typeSymbol, out var layoutName))
            {
                context.Writer.Append(layoutName);
                return true;
            }

            return false;
        }

        if (!typeSymbol.IsWmmaFragmentType() ||
            typeSymbol is not INamedTypeSymbol { TypeArguments.Length: >= 2 } fragmentType)
        {
            return false;
        }

        var role = fragmentType.Name switch
        {
            TypeConstants.WmmaTypes.MatrixA => CuriusInternalNames.Wmma.MatrixA,
            TypeConstants.WmmaTypes.MatrixB => CuriusInternalNames.Wmma.MatrixB,
            _ => CuriusInternalNames.Wmma.Accumulator
        };

        if (!WmmaTypeSyntaxHelper.TryGetShapeDimensions(fragmentType.TypeArguments[0], out var m, out var n, out var k))
        {
            (m, n, k) = (0, 0, 0);
        }

        context.Writer.Append(CuriusInternalNames.Wmma.Fragment);
        using (context.Writer.InlineScope("<", ">"))
        {
            context.Writer.Append($"{role}, {m}, {n}, {k}, ");
            AppendType(in context, fragmentType.TypeArguments[1]);
            context.Writer.Append(", ");
            if (fragmentType.TypeArguments.Length >= 3 &&
                WmmaTypeSyntaxHelper.TryGetLayoutCppName(fragmentType.TypeArguments[2], out var fragLayout))
            {
                context.Writer.Append(fragLayout);
            }
            else
            {
                context.Writer.Append("void");
            }
        }

        return true;
    }

    // A delegate type is the std::function of its Invoke signature on the CPU: Func<int, long> is std::function<long(int)>,
    // MyFn(int) returning int is std::function<int(int)>. The signature is read from Invoke, never from the order of the
    // type arguments (the arguments of Func come first and its result last). A delegate with a ref, out or in parameter
    // takes a pointer for it, and a pointer to const for in and ref readonly.
    private static bool TryAppendDelegateType<TServices>(in CppTypeContext<TServices> context, ITypeSymbol typeSymbol)
        where TServices : struct, ICppTypeServices
    {
        if (typeSymbol is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Delegate,
                DelegateInvokeMethod: { } invoke
            })
        {
            return false;
        }

        // The signature of the device function that it holds: a ref, out or in parameter is a pointer, a ref result a
        // reference (MethodSignatureTranspiler)
        context.Writer.Append("std::function<");
        AppendDelegateResult(in context, invoke);
        using (context.Writer.Parentheses())
        {
            for (var i = 0; i < invoke.Parameters.Length; i++)
            {
                context.Writer.AppendIf(i > 0, ", ");
                // The const comes before the type as in the parameter list of a lambda or device function
                // (MethodSignatureTranspiler.WriteParameterDeclaration): the caller passes the address of a const temporary
                context.Writer.AppendIf(
                    invoke.Parameters[i].RefKind is RefKind.In or RefKind.RefReadOnlyParameter &&
                    !invoke.Parameters[i].Type.IsSharedMemoryType(),
                    "const ");
                // A string parameter is a view of UTF-16 code units, as in the parameter list of a device function
                if (invoke.Parameters[i].Type.SpecialType == SpecialType.System_String)
                {
                    context.Writer.Append(CuriusInternalNames.Prelude.StringView);
                }
                else
                {
                    AppendType(in context, invoke.Parameters[i].Type);
                }

                context.Writer.AppendIf(invoke.Parameters[i].RefKind != RefKind.None, "*");
            }
        }

        context.Writer.Append(">");
        return true;
    }

    /// <summary>
    /// Writes the <c>const</c> that comes before <paramref name="type"/> when the thing it names is read-only: the
    /// referent of <c>ref readonly</c> and <c>in</c>. A pointer type takes it after the type
    /// (<see cref="AppendReadOnlyAfter"/>), so that the pointer is const and not the value it points at.
    /// </summary>
    public static void AppendReadOnlyBefore(SourceWriter writer, bool isReadOnly, ITypeSymbol? type) =>
        writer.AppendIf(isReadOnly && !IsPointerSpelled(type), "const ");

    /// <summary>
    /// Writes the <c>const</c> that follows a pointer <paramref name="type"/> when the thing it names is read-only:
    /// <c>int* const</c> for <c>ref readonly int*</c>, where <c>const int*</c> would make the pointee const and cannot
    /// bind to an <c>int*</c> lvalue.
    /// </summary>
    public static void AppendReadOnlyAfter(SourceWriter writer, bool isReadOnly, ITypeSymbol? type) =>
        writer.AppendIf(isReadOnly && IsPointerSpelled(type), " const");

    // A function pointer is written as void*
    private static bool IsPointerSpelled(ITypeSymbol? type) => type is IPointerTypeSymbol or IFunctionPointerTypeSymbol;

    // The result of the Invoke method of a delegate type: a ref result is a reference
    private static void AppendDelegateResult<TServices>(in CppTypeContext<TServices> context, IMethodSymbol invoke)
        where TServices : struct, ICppTypeServices
    {
        var isReadOnly = invoke.RefKind == RefKind.RefReadOnly;
        AppendReadOnlyBefore(context.Writer, isReadOnly, invoke.ReturnType);
        AppendType(in context, invoke.ReturnType);
        AppendReadOnlyAfter(context.Writer, isReadOnly, invoke.ReturnType);
        context.Writer.AppendIf(invoke.RefKind is RefKind.Ref or RefKind.RefReadOnly, "&");
    }

    /// <summary>
    /// Writes the null of the delegate type <paramref name="delegateType"/> on the device: <c>__curius_null_delegate&lt;R&gt;{}</c>
    /// with the result type <c>R</c> of its <c>Invoke</c>, a value whose call fails as C# throws
    /// <see cref="NullReferenceException"/> (a delegate there is a closure or a function pointer, never null, so
    /// <c>nullptr</c> would give <c>auto f = nullptr</c>).
    /// </summary>
    /// <returns>
    /// <see langword="false"/>, writing nothing, when <paramref name="delegateType"/> is not a delegate type of the device
    /// or its result is a delegate again (a result that has no name to write).
    /// </returns>
    public static bool TryAppendNullDelegate<TServices>(in CppTypeContext<TServices> context, ITypeSymbol delegateType)
        where TServices : struct, ICppTypeServices
    {
        if (!IsSpelledAsAuto(context.Dialect, delegateType) ||
            delegateType is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke } ||
            IsSpelledAsAuto(context.Dialect, invoke.ReturnType))
        {
            return false;
        }

        context.Writer.Append(CuriusInternalNames.Prelude.NullDelegate);
        context.Writer.Append('<');
        AppendDelegateResult(in context, invoke);
        context.Writer.Append(">{}");
        return true;
    }

    private static bool TryAppendMappedType<TServices>(in CppTypeContext<TServices> context, ITypeSymbol typeSymbol)
        where TServices : struct, ICppTypeServices
    {
        if (!context.Dialect.TryMapType(typeSymbol, out var mappedType))
        {
            return false;
        }

        context.Writer.Append(mappedType);
        return true;
    }

    private static void AppendGenericArguments<TServices>(
        in CppTypeContext<TServices> context,
        INamedTypeSymbol namedType)
        where TServices : struct, ICppTypeServices
    {
        context.Writer.Append("<");
        for (var i = 0; i < namedType.TypeArguments.Length; i++)
        {
            AppendType(in context, namedType.TypeArguments[i]);
            if (i < namedType.TypeArguments.Length - 1)
            {
                context.Writer.Append(", ");
            }
        }

        context.Writer.Append(">");
    }
}
