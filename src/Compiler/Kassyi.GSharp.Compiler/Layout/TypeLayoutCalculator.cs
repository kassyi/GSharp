namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>
/// Single source of truth for struct and type layout calculations across Device (D), Host (H), and TransferClass.
/// </summary>
internal static class TypeLayoutCalculator
{
    /// <summary>Determines whether the type requires custom native struct generation on the host.</summary>
    /// <remarks>
    /// This is the host marshaling classification (native shadow structs), not the device one: unlike
    /// <see cref="EmittedUserTypes.IsEmittedUserType"/> it leaves out Core types.
    /// </remarks>
    public static bool IsUserStruct(ITypeSymbol type)
    {
        // [WHY] Array-like structs (ImmutableArray<T> in System.Collections.Immutable) are marshaled as GSharpArray, not as native shadow structs.
        // [WHY] A ValueTuple crosses as a struct of its element fields (Item1 ... Item7, Rest): the CLR lays it out
        // automatically, so the launchers convert it member by member like a user struct whose layouts differ
        return type is INamedTypeSymbol { TypeKind: TypeKind.Struct } named &&
               !named.IsArrayLikeType() &&
               (named.IsTupleType ||
                (!named.ContainingNamespace.IsSystemOrNumerics() && !named.ContainingNamespace.IsCoreNamespace()));
    }

    /// <summary>
    /// The C# spelling of <paramref name="type"/> for a diagnostic message (<c>decimal</c>, <c>N.Pair</c>).
    /// </summary>
    public static string FormatTypeName(ITypeSymbol type) =>
#pragma warning disable RS0030 // Message text only (not a hot path); keeps the C# spelling of the type.
        type.ToDisplayString();
#pragma warning restore RS0030

    /// <summary>Aligns a given byte offset up to the specified boundary.</summary>
    public static int AlignUp(int offset, int alignment)
    {
        if (alignment <= 1)
        {
            return offset;
        }

        var remainder = offset % alignment;
        return remainder == 0 ? offset : offset + (alignment - remainder);
    }

    /// <summary>Calculates the device size and alignment requirements for <paramref name="type"/> under <paramref name="dialect"/>.</summary>
    /// <param name="type">The type to lay out.</param>
    /// <param name="dialect">The dialect whose type map and array view decide the leaf layouts.</param>
    /// <param name="path">
    /// The structs whose layout is being computed around this one; <see langword="null"/> at the start.
    /// </param>
    public static TypeLayout GetDeviceLayout(ITypeSymbol type, ITranspilerDialect dialect,
        StructPath? path = null) => type switch
    {
        // A SharedMemory<T> is a T* on the device, whatever fields its C# type has (#2163)
        _ when type.IsSharedMemoryType() => dialect.PointerLayout,
        _ when type.IsArrayLikeType() => dialect.ArrayViewLayout,
        IPointerTypeSymbol or IFunctionPointerTypeSymbol
            or { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr } => dialect.PointerLayout,
        INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } =>
            GetDeviceLayout(underlying, dialect, path),
        _ when dialect.TryGetTypeLayout(type, out var mapped) => mapped,
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var value] } =>
            GetNullableLayout(GetDeviceLayout(value, dialect, path)),
        INamedTypeSymbol { TypeKind: TypeKind.Struct } named => GetDeviceStructLayout(named, dialect, path),
        // [WHY] Type parameters (ITypeParameterSymbol) arrive during pre-substitution layout estimates
        // on open generic types/methods or analyzer parameter space checks. A 4-byte fallback suffices.
        ITypeParameterSymbol or { TypeKind: TypeKind.TypeParameter } => new TypeLayout(4, 4),
        // [WHY] Unresolved error types (IErrorTypeSymbol / TypeKind.Error) arrive when user code has syntax or
        // reference errors while being edited in IDE. C# emits CS0246/etc., so a 4-byte fallback prevents AD0001 crashes.
        IErrorTypeSymbol or { TypeKind: TypeKind.Error } => new TypeLayout(4, 4),
        // [WHY] Structs containing reference type fields (such as string) reach GetDeviceLayout when
        // ComputeDeviceStructLayout lays out candidate members before FindUnsupportedLayout rejects
        // them as UnsupportedLayout. A fallback 4-byte size/alignment is sufficient for this pass.
        _ when type.IsReferenceType => new TypeLayout(4, 4),
        _ => throw new InvalidOperationException(
            $"Unexpected type in GetDeviceLayout: {type.GetType().Name} ({FormatTypeName(type)})")
    };

    private static TypeLayout GetNullableLayout(TypeLayout valLayout)
    {
        var valOffset = AlignUp(1, valLayout.Alignment);
        var size = AlignUp(valOffset + valLayout.Size, valLayout.Alignment);
        return new TypeLayout(size, valLayout.Alignment, valLayout.PackFloor);
    }

    private static TypeLayout GetDeviceStructLayout(INamedTypeSymbol namedStruct, ITranspilerDialect dialect,
        StructPath? path)
    {
        using (var step = StructPath.Enter(path, namedStruct))
        {
            if (step.IsCycle)
            {
                // [WHY] A struct that holds itself is CS0523; any size lets the walk end
                return new TypeLayout(4, 4);
            }
        }

        // The step above is left, so the struct is entered once, by the layout that the table keeps
        return GetStructLayout(namedStruct, dialect, path).Device;
    }


    /// <summary>Calculates the complete device (D), host (H), and transfer classification model for <paramref name="structType"/>.</summary>
    /// <param name="structType">The struct to lay out.</param>
    /// <param name="dialect">The dialect whose type map and array view decide the leaf layouts.</param>
    /// <param name="path">
    /// The structs whose layout is being computed around this one; <see langword="null"/> at the start.
    /// </param>
    public static StructLayoutInfo GetStructLayout(INamedTypeSymbol structType, ITranspilerDialect dialect,
        StructPath? path = null)
    {
        if (StructLayoutCache.TryGet(structType, dialect, out var cached))
        {
            return cached;
        }

        // [WHY] Already on the path only when a caller asks again for a struct it is laying out; the walks of the
        // fields below stop at it, and its host layout there is not known, so ClassifyTransfer returns before it asks
        // for the fields' transfer classes: this layout ends either way
        using var step = StructPath.Enter(path, structType);
        var cutsBefore = step.Path.CutCount;
        StructLayoutReader.Read(structType, out var kind, out var pack, out var explicitSize);

        // 1. Device (D)
        var deviceFieldsBuilder = ImmutableArray.CreateBuilder<FieldLayout>();
        var deviceLayout =
            ComputeDeviceStructLayout(structType, dialect, kind, pack, explicitSize, deviceFieldsBuilder, step.Path);
        var deviceFields = MarkCopiedFields(deviceFieldsBuilder.ToImmutable(), kind);

        // 2. Host (H)
        var hostLayout = HostLayoutCalculator.ComputeStructHostLayout(structType, kind, pack, explicitSize, step.Path);

        // 3. TransferClass
        var unsupported = StructLayoutValidator.FindUnsupportedLayout(
            structType,
            dialect,
            kind,
            explicitSize,
            deviceFields,
            step.Path);
        var transfer = unsupported.HasValue
            ? TransferClass.Unsupported
            : TransferClassifier.ClassifyTransfer(dialect, deviceLayout, deviceFields, hostLayout, step.Path);

        var layout = new StructLayoutInfo(kind, pack, deviceLayout, deviceFields, hostLayout, transfer, unsupported);
        if (!step.IsCycle && step.Path.CutCount == cutsBefore)
        {
            // [WHY] No walk below met a struct already on the path, so the layout does not depend on the path
            StructLayoutCache.Add(structType, dialect, layout);
        }

        return layout;
    }


    // Sequential: declaration order, each field aligned up (Pack caps the alignment). Explicit: the [FieldOffset]
    // values. StructLayout.Size, of any layout kind, is the minimum size. Either way the size is rounded up to the
    // largest alignment, as C++ sizeof is a multiple of alignof.
    private static TypeLayout ComputeDeviceStructLayout(INamedTypeSymbol structType, ITranspilerDialect dialect,
        TypeLayoutKind kind, int pack, int explicitSize, ImmutableArray<FieldLayout>.Builder? fields, StructPath path)
    {
        var end = 0;
        var maxAlign = 1;
        var maxFloor = 1;
        foreach (var member in StructAbiMembers.Get(structType))
        {
            var elemLayout = GetDeviceLayout(member.Type, dialect, path);
            var fieldSize = elemLayout.Size * member.ElementCount;
            // [WHY] nvcc does not lower the alignment of a __builtin_align__ type (float2, float4, ...) or of a struct
            // that holds one under #pragma pack, so Pack lowers an alignment only down to the member's PackFloor
            var effectiveAlign = pack > 0
                ? Math.Max(Math.Min(elemLayout.Alignment, pack), elemLayout.PackFloor)
                : elemLayout.Alignment;
            int offset;
            if (kind == TypeLayoutKind.Explicit)
            {
                offset = StructLayoutReader.GetFieldOffset(member.StorageField);
                end = Math.Max(end, offset + fieldSize);
            }
            else
            {
                offset = AlignUp(end, effectiveAlign);
                end = offset + fieldSize;
            }

            maxAlign = Math.Max(maxAlign, effectiveAlign);
            maxFloor = Math.Max(maxFloor, elemLayout.PackFloor);
            fields?.Add(new FieldLayout(member, offset, new TypeLayout(fieldSize, effectiveAlign)));
        }

        if (explicitSize > 0)
        {
            end = Math.Max(end, explicitSize);
        }

        return new TypeLayout(Math.Max(AlignUp(end, maxAlign), 1), maxAlign, maxFloor);
    }

    private static ImmutableArray<FieldLayout> MarkCopiedFields(ImmutableArray<FieldLayout> fields, TypeLayoutKind kind)
    {
        if (kind != TypeLayoutKind.Explicit || fields.Length <= 1)
        {
            return fields;
        }

        var builder = fields.ToBuilder();
        var processedOffsets = new HashSet<int>();

        for (var i = 0; i < builder.Count; i++)
        {
            var offset = builder[i].Offset;
            if (!processedOffsets.Add(offset))
            {
                continue;
            }

            var bestIdx = i;
            var bestSize = builder[i].Layout.Size;
            var bestIsFp = IsFloatingPoint(builder[i].Member.Type);

            for (var j = i + 1; j < builder.Count; j++)
            {
                if (builder[j].Offset != offset)
                {
                    continue;
                }

                var jSize = builder[j].Layout.Size;
                var jIsFp = IsFloatingPoint(builder[j].Member.Type);

                // [WHY] Prefer larger arm to copy more bytes. If sizes are equal, prefer non-floating-point (int/bytes)
                // arm because float/double bit patterns can have trap representations or normalize NaNs, whereas
                // integer types faithfully preserve arbitrary bit patterns without loss or side-effects.
                if (jSize > bestSize || (jSize == bestSize && bestIsFp && !jIsFp))
                {
                    bestIdx = j;
                    bestSize = jSize;
                    bestIsFp = jIsFp;
                }
            }

            for (var j = i; j < builder.Count; j++)
            {
                if (builder[j].Offset == offset)
                {
                    builder[j] = builder[j] with { IsCopied = (j == bestIdx) };
                }
            }
        }

        return builder.ToImmutable();
    }

    private static bool IsFloatingPoint(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;

}
