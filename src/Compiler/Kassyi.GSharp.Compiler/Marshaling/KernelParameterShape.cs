using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// The host ABI classification of one kernel parameter, which every host emitter (CUDA launcher, CPU delegate, argument
/// checks, typed pointer wrappers) builds on.
/// </summary>
/// <remarks>
/// A value of the cached pipeline model: <see cref="Classify"/> reads the symbol once, in the generator's transform, and
/// keeps only names and flags, so that a cached kernel never refers to an earlier compilation.
/// </remarks>
internal readonly record struct KernelParameterShape
{
    private const string ArrayPinningType = HostTypeNames.ArrayPinning;

    /// <summary>The zero-based position of the parameter in the kernel's parameter list, which the launcher's locals (<c>__gsharp_d_0</c>, ...) build on.</summary>
    public int Ordinal { get; init; }

    /// <summary>The parameter name as a C# identifier, which every reference to the argument uses.</summary>
    public string Identifier { get; init; }

    /// <summary>
    /// The parameter name as metadata spells it (<c>class</c> for <c>@class</c>), which the argument checks report.
    /// </summary>
    public string Name { get; init; }

    public RefKind RefKind { get; init; }

    public KernelParameterKind Kind { get; init; }

    public ArrayContainerKind Container { get; init; }

    /// <summary>The fully qualified parameter type without a nullable annotation (<c>global::System.Single[]</c>).</summary>
    public string TypeName { get; init; }

    /// <summary>The <c>AotContexts</c> path of the native shadow struct of a user struct, otherwise <see langword="null"/>.</summary>
    public string? AotStructPath { get; init; }

    /// <summary><c>AotContexts.Marshal_{key}</c> of a user struct, otherwise <see langword="null"/>.</summary>
    public string? MarshalMethodName { get; init; }

    /// <summary><c>AotContexts.Unmarshal_{key}</c> of a user struct, otherwise <see langword="null"/>.</summary>
    public string? UnmarshalMethodName { get; init; }

    /// <summary>
    /// <c>AotContexts.UnmarshalArrays_{key}</c> of a user struct holding arrays or views, otherwise <see langword="null"/>.
    /// </summary>
    public string? UnmarshalArraysMethodName { get; init; }

    /// <summary>The fully qualified element type of an array-like parameter, otherwise <see langword="null"/>.</summary>
    public string? ElementTypeName { get; init; }

    /// <summary>
    /// The <c>T</c> of the <c>GpuBuffer&lt;T&gt;</c> that the typed pointer wrapper takes for a device pointer
    /// (array-like, <c>ref</c> or <c>out</c>) whose element is unmanaged, otherwise <see langword="null"/>.
    /// </summary>
    public string? BufferElementTypeName { get; init; }

    /// <summary>
    /// Whether <see cref="BufferElementTypeName"/> is the shadow struct of a user struct (<c>AotContexts.*</c>).
    /// </summary>
    public bool IsShadowStructBuffer { get; init; }

    /// <summary>A nullable reference type such as <c>float[]?</c>.</summary>
    public bool IsNullableReference { get; init; }

    /// <summary>A nullable value type such as <c>Memory&lt;float&gt;?</c>.</summary>
    public bool IsNullableValue { get; init; }

    /// <summary>
    /// A <c>Nullable&lt;T&gt;</c> of a value that is not array-like, which crosses through its own shadow struct like a
    /// user struct (<see cref="HostShadowStructs.TryGetNullableValue"/>).
    /// </summary>
    public bool IsNullableStruct { get; init; }

    /// <summary>
    /// A <c>ref struct</c> type such as <c>Span&lt;T&gt;</c>, which a lambda cannot capture (the C# execution of the
    /// launcher passes a span through a pinned pointer).
    /// </summary>
    public bool IsRefLike { get; init; }

    /// <summary>A <c>[GpuConstexpr]</c> parameter.</summary>
    public bool IsConstexpr { get; init; }

    /// <summary>Whether the parameter declares a default value.</summary>
    public bool HasExplicitDefault { get; init; }

    /// <summary>The C# literal of the default value, or <see langword="null"/> without one.</summary>
    public string? DefaultValueLiteral { get; init; }

    /// <summary>Whether the launcher copies an array argument to the device (see <see cref="ArrayCopyDirection"/>).</summary>
    public bool IsCopiedIn { get; init; }

    /// <summary>Whether the launcher copies an array argument back to the host (see <see cref="ArrayCopyDirection"/>).</summary>
    public bool IsCopiedOut { get; init; }

    /// <summary>
    /// Whether the parameter is a user struct with array fields at any depth
    /// (<see cref="TransferClassifier.TryFindArrayField"/>), which its <c>Marshal_</c> copies.
    /// </summary>
    public bool HasArrayFields { get; init; }

    /// <summary>
    /// Whether the parameter is a struct (or an array-like of structs) that holds a non-array view field
    /// (<c>Memory&lt;T&gt;</c>, <c>ReadOnlyMemory&lt;T&gt;</c>, <c>ArraySegment&lt;T&gt;</c>,
    /// <c>ImmutableArray&lt;T&gt;</c>, or a nullable one) at any depth.
    /// </summary>
    public bool HoldsViewFields { get; init; }

    /// <summary>
    /// Whether the parameter can hold two or more array-like values (arrays or views) across its fields, inline
    /// array elements, or elements of an array-like parameter.
    /// </summary>
    public bool HoldsSeveralArrayLikes { get; init; }

    /// <summary>
    /// <c>AotContexts.HoldsArray_{key}</c> of a user struct with <see cref="HasArrayFields"/>, or of the element of an
    /// array-like parameter whose element the CPU launcher converts and has array fields, otherwise
    /// <see langword="null"/>: the CPU method that tells whether the argument (or any of its elements) holds a given
    /// array in a field.
    /// </summary>
    public string? CpuHoldsArrayMethodName { get; init; }

    /// <summary>
    /// <c>AotContexts.AliasHeldArrays_{key}</c> of a user struct with <see cref="HasArrayFields"/>, or of the element
    /// of an array-like parameter whose element is such a struct, otherwise <see langword="null"/>: the method that
    /// adds the arrays that the argument (or any of its elements) holds in its fields to the launcher's comparison by
    /// address.
    /// </summary>
    public string? HeldArraysMethodName { get; init; }

    /// <summary>
    /// The accesses (<c>.Items</c>, <c>.Inner.Items</c>, <c>?.Items</c> after a <c>Nullable</c>) of the public
    /// <c>T[]</c> fields that a user struct parameter with <see cref="HasArrayFields"/> holds, through public struct
    /// fields at any depth: what the launcher appends to the parameter's name to tell that an empty array of the launch
    /// is one that the struct holds (<c>ReferenceEquals(array, struct.Items)</c>). Properties, non-public fields and
    /// the elements of an array parameter are not looked at.
    /// </summary>
    public EquatableArray<string> HeldArrayPaths { get; init; }

    /// <summary>How the parameter crosses to the CUDA device.</summary>
    public ParameterTransfer Cuda { get; init; }

    /// <summary>How the parameter crosses to the CPU (native C++) launcher.</summary>
    public ParameterTransfer Cpu { get; init; }

    /// <summary>
    /// The CUDA device alignment of the element of an array-like parameter, or of the value of a <c>ref</c> /
    /// <c>out</c> parameter, which the launcher passes when it compares arguments for overlaps; 0 for any other
    /// parameter.
    /// </summary>
    public int CudaAliasAlignment { get; init; }

    /// <summary>The same alignment in the native CPU layout.</summary>
    public int CpuAliasAlignment { get; init; }

    /// <summary>
    /// Whether the parameter is array-like: <see cref="KernelParameterKind.Array"/>, or
    /// <see cref="KernelParameterKind.ArrayReference"/>, which is marshaled the same way.
    /// </summary>
    public bool IsArray => Kind is KernelParameterKind.Array or KernelParameterKind.ArrayReference;

    /// <summary>
    /// Whether the kernel takes the parameter through a slot that the launcher reads back
    /// (<see cref="KernelParameterKind.ArrayReference"/>).
    /// </summary>
    public bool IsArrayReference => Kind == KernelParameterKind.ArrayReference;

    /// <summary>
    /// Whether the parameter is an array-like <c>ref</c> parameter that the kernel never assigns, which the device takes
    /// as a value (<c>ArrayReferenceParameters.IsPassedByValue</c>).
    /// </summary>
    public bool IsArrayPassedByValue => Kind == KernelParameterKind.Array && RefKind == RefKind.Ref;

    public bool IsCustomStruct => Kind == KernelParameterKind.CustomStruct;

    /// <summary>
    /// Whether the CUDA launcher converts the elements of this array-like parameter
    /// (<see cref="ParameterTransfer.ConvertedElementAotStructPath"/> of <see cref="Cuda"/>).
    /// </summary>
    public bool IsCudaConvertedArray => IsArray && Cuda.ConvertedElementAotStructPath is not null;

    /// <summary>
    /// Whether the parameter is a <c>T[]</c> passed by value, or a <c>ref</c> / <c>out</c> one (whose array the launcher
    /// passes as a value or through a slot), which another such argument or a struct field may hold as well: the
    /// launchers then give every holder the same array (one device region on CUDA, #721). Only a <c>T[]</c> has an
    /// identity to compare; a span or a segment over an array is a slice, whose overlaps are #857.
    /// </summary>
    public bool IsSharableArray => IsArray && Container == ArrayContainerKind.Array && !IsInReference;

    /// <summary>
    /// Whether the CUDA launcher's <c>Marshal_</c> calls for this parameter copy arrays: a user struct with
    /// <see cref="HasArrayFields"/>, or a converted array whose element has array fields.
    /// </summary>
    public bool MarshalsCudaArrays =>
        (IsCustomStruct && HasArrayFields) || (IsCudaConvertedArray && Cuda.ConvertedElementHasArrayFields);

    /// <summary>
    /// Whether the parameter is an <c>in</c> or <c>ref readonly</c> parameter that the kernel receives by address
    /// (<c>InParameterAliasing.IsAliasable</c>): a write through a <c>ref</c> or <c>out</c> parameter that
    /// refers to the same variable shows through it. The launchers handle it as a <c>ref</c> parameter that is copied
    /// in and never copied back.
    /// </summary>
    public bool IsInReference { get; init; }

    /// <summary>
    /// Whether the parameter is an <c>in</c> or <c>ref readonly</c> parameter of the kernel that the managed launcher
    /// takes as <c>in</c> (<c>InParameterAliasing.IsInReferenceOfKernel</c>): every one is, whether or not
    /// <see cref="IsInReference"/> makes the kernel receive it by address. A launcher that does not pass it by address
    /// hands the kernel a copy of the value (an <c>in</c> parameter is no variable whose address the launcher may take).
    /// </summary>
    public bool TakesInReference { get; init; }

    /// <summary>
    /// Whether the kernel can reach the parameter's memory other than by reading it (<c>ParameterPointerEscape</c>): through
    /// a pointer or a reference, or a view that it passes on. Such a read-only argument is not read-only for the launcher,
    /// which then does not copy it apart from the arguments that overlap it.
    /// </summary>
    public bool PointerEscapes { get; init; }

    /// <summary>
    /// Whether the kernel receives the parameter by address: <c>ref</c>, <c>out</c>, or an <c>in</c> parameter that is
    /// <see cref="IsInReference"/>.
    /// </summary>
    public bool IsByRef => RefKind is RefKind.Ref or RefKind.Out || IsInReference;

    /// <summary>
    /// The argument of a <c>ref</c> parameter of a generated helper that takes this parameter's variable, spelled
    /// <c>ref</c> <see cref="ReferenceExpression"/>.
    /// </summary>
    public string RefArgument => $"ref {ReferenceExpression}";

    /// <summary>
    /// The variable of a by-reference parameter as a <c>ref</c> value: the parameter, or <c>Unsafe.AsRef(in x)</c> for
    /// an <c>in</c> parameter, which C# does not pass as <c>ref</c> or take a <c>ref</c> to.
    /// </summary>
    public string ReferenceExpression => TakesInReference ? $"{HostTypeNames.Unsafe}.AsRef(in {Identifier})" : Identifier;

    /// <summary>Whether the parameter is a by-value user struct with <see cref="TransferClass.Identical"/> on CUDA, passed directly via <c>&amp;host</c>.</summary>
    public bool IsDirectCudaValueStruct => IsCustomStruct && !IsByRef && Cuda.IsIdenticalStruct;

    /// <summary>
    /// Whether the parameter is a user struct passed by value (<c>in</c> and <c>ref readonly</c> included), which the CPU
    /// launcher passes as a pointer, to the host value when it is <see cref="TransferClass.Identical"/> on the CPU dialect
    /// and to its native shadow struct otherwise (<see cref="IsCpuConvertedStruct"/>); the native launcher copies it into
    /// a local, so that the runtime marshaller never converts it.
    /// </summary>
    public bool IsCpuValueStruct => IsCustomStruct && !IsByRef;

    /// <summary>
    /// Whether the parameter is a user struct (by value or by reference) that is not <see cref="TransferClass.Identical"/>
    /// on the CPU dialect, which the CPU launcher converts into its native shadow struct (<c>Marshal_</c>) and, for
    /// <c>ref</c> / <c>out</c>, back (<c>Unmarshal_</c>).
    /// </summary>
    public bool IsCpuConvertedStruct => IsCustomStruct && !Cpu.IsIdenticalStruct;

    /// <summary>
    /// Whether the CPU launcher converts the elements of this array-like parameter through a shadow array
    /// (<see cref="ParameterTransfer.ConvertedElementAotStructPath"/> of <see cref="Cpu"/>).
    /// </summary>
    public bool IsCpuConvertedArray => IsArray && Cpu.ConvertedElementAotStructPath is not null;

    /// <summary>Whether the caller may pass <c>null</c>.</summary>
    public bool IsOptional => IsNullableReference || IsNullableValue;

    /// <summary>
    /// Whether the device never writes the data back: <c>ReadOnlySpan</c>, <c>ReadOnlyMemory</c> or
    /// <c>ImmutableArray</c>.
    /// </summary>
    public bool IsReadOnlyContainer =>
        Container is ArrayContainerKind.ReadOnlySpan
            or ArrayContainerKind.ReadOnlyMemory
            or ArrayContainerKind.ImmutableArray;

    /// <summary>The parameter type as a launch wrapper declares it: <see cref="TypeName"/> with <c>?</c> for a nullable reference.</summary>
    public string DeclaredTypeName => IsNullableReference ? TypeName + "?" : TypeName;

    /// <summary>
    /// The member that holds the element count: <c>Count</c> for <c>ArraySegment</c>, <c>Length</c> otherwise.
    /// </summary>
    public string LengthMember => Container == ArrayContainerKind.ArraySegment ? "Count" : "Length";

    /// <summary>The parameter value, with a nullable value type unwrapped by <c>GetValueOrDefault()</c>.</summary>
    public string ValueExpression => IsNullableValue ? $"{Identifier}.GetValueOrDefault()" : Identifier;

    /// <summary>
    /// The element count, 0 for a <c>null</c> array and for a default <c>ImmutableArray</c>, whose <c>Length</c>
    /// throws.
    /// </summary>
    public string LengthExpression => Container switch
    {
        ArrayContainerKind.Array => $"({Identifier}?.Length ?? 0)",
        ArrayContainerKind.ImmutableArray => $"{ValueExpression}.AsSpan().Length",
        _ => $"{ValueExpression}.{LengthMember}"
    };

    /// <summary>
    /// Whether the argument holds no array: a null array, or a span-like value over none (<c>default</c>, and a
    /// <see langword="null"/> nullable value). An empty array, or a span-like value over one, holds an array.
    /// </summary>
    public string NullTestExpression => $"{ArrayPinningType}.IsNull({SpanExpression})";

    /// <summary>
    /// The reference that a <c>fixed</c> statement pins as <c>&amp;&lt;reference&gt;</c>: null when the argument holds
    /// no array (<see cref="NullTestExpression"/>), the address of the array's data otherwise, also for an empty array.
    /// </summary>
    public string PinnableReferenceExpression => $"{ArrayPinningType}.GetPinnableReference({SpanExpression})";

    /// <summary>An expression that a <c>fixed</c> statement can pin.</summary>
    public string SpanExpression => Container switch
    {
        ArrayContainerKind.Memory or ArrayContainerKind.ReadOnlyMemory => $"{ValueExpression}.Span",
        ArrayContainerKind.ArraySegment or ArrayContainerKind.ImmutableArray => $"{ValueExpression}.AsSpan()",
        _ => ValueExpression
    };

    /// <summary>
    /// How the managed launch hands the data of the argument to the race detector: the data of an array or a span of
    /// unmanaged elements, the variable of a <c>ref</c>, <c>out</c> or <c>in</c> argument of an unmanaged scalar, or the
    /// variable of a <c>ref</c>, <c>in</c> or <c>ref readonly</c> argument of an unmanaged user struct (an <c>out</c> struct
    /// has none). Any other argument has no range (<see cref="RaceRangeKind.None"/>) and the detector does not see its data.
    /// </summary>
    public RaceRangeKind RaceRange { get; init; }

    /// <summary>
    /// The fields of a struct argument passed by value that hold an array of unmanaged elements and that the launcher can
    /// name: each is a range of its own. Empty for any other argument.
    /// </summary>
    public EquatableArray<RaceArrayField> RaceFields { get; init; }

    /// <summary>Classifies <paramref name="parameter"/>, without a semantic model: it <see cref="PointerEscapes"/>.</summary>
    public static KernelParameterShape Classify(IParameterSymbol parameter) => Classify(parameter, null);

    /// <summary>Classifies <paramref name="parameter"/>.</summary>
    /// <param name="parameter">The kernel parameter.</param>
    /// <param name="model">The semantic model of the kernel's syntax tree; without it every parameter <see cref="PointerEscapes"/>.</param>
    public static KernelParameterShape Classify(IParameterSymbol parameter, SemanticModel? model) =>
        PlanRaceRanges(ClassifyParameter(parameter, model), parameter);

    // The ranges that the managed launch hands to the race detector: an array, a span or a reference that is no ref struct
    // of its own and holds unmanaged elements, and the array fields of a struct passed by value. A variable the launcher
    // cannot pin (an in reference that may take the copy of its alias group, an out array that is assigned later) has none
    private static KernelParameterShape PlanRaceRanges(in KernelParameterShape shape, IParameterSymbol parameter)
    {
        var type = parameter.Type;
        if (shape is { RefKind: RefKind.None or RefKind.Ref, Container: ArrayContainerKind.Array } &&
            type is IArrayTypeSymbol { Rank: 1, ElementType.IsUnmanagedType: true })
        {
            return shape with { RaceRange = RaceRangeKind.Array };
        }

        if (shape is { RefKind: RefKind.None, Container: ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan } &&
            type is INamedTypeSymbol { TypeArguments: [{ IsUnmanagedType: true }] })
        {
            return shape with { RaceRange = RaceRangeKind.Span };
        }

        // A reference to a scalar, or a ref or in reference to a user struct (by value it has the ranges of its array fields
        // only). An out scalar had its range before this; an out struct gets none, because an out scalar or struct parameter
        // is to become a compile error and the kernels that assign an out struct from every thread would be rewritten for
        // a form that goes away
        if (shape is { Kind: KernelParameterKind.RefScalar, Container: ArrayContainerKind.None } or
            {
                Kind: KernelParameterKind.CustomStruct, IsNullableStruct: false, Container: ArrayContainerKind.None,
                RefKind: RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter
            } &&
            type is { IsUnmanagedType: true, IsRefLikeType: false })
        {
            return shape with { RaceRange = RaceRangeKind.Reference };
        }

        if (shape is { Kind: KernelParameterKind.CustomStruct, RefKind: RefKind.None, IsNullableStruct: false } &&
            type is INamedTypeSymbol { IsValueType: true, IsRefLikeType: false })
        {
            return shape with { RaceFields = FindRaceFields(type, parameter.ContainingAssembly) };
        }

        return shape;
    }

    // The fields of the struct itself (not of the structs it holds) that are arrays of unmanaged elements that the launcher
    // can write out
    private static EquatableArray<RaceArrayField> FindRaceFields(ITypeSymbol type, IAssemblySymbol launcherAssembly)
    {
        var fields = ImmutableArray.CreateBuilder<RaceArrayField>();
        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol
                {
                    IsStatic: false,
                    IsConst: false,
                    IsImplicitlyDeclared: false,
                    Type: IArrayTypeSymbol { Rank: 1, ElementType.IsUnmanagedType: true } array
                } field &&
                HostFieldAccess.CanName(field, launcherAssembly))
            {
                fields.Add(new RaceArrayField(field.Name.ToCSharpIdentifier(), array.ElementType.GetFullyQualifiedCsharpName()));
            }
        }

        return fields.ToImmutable().AsEquatableArray();
    }

    private static KernelParameterShape ClassifyParameter(IParameterSymbol parameter, SemanticModel? model)
    {
        var kernelClass = parameter.ContainingSymbol?.ContainingType;
        var marshaledType = parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type;
        var (copyIn, copyOut) = ArrayCopyDirection.Get(parameter);
        var isInReference = InParameterAliasing.IsAliasable(parameter);
        var shape = new KernelParameterShape
        {
            Ordinal = parameter.Ordinal,
            Identifier = parameter.Name.ToCSharpIdentifier(),
            Name = parameter.Name,
            RefKind = parameter.RefKind,
            IsInReference = isInReference,
            TakesInReference = InParameterAliasing.IsInReferenceOfKernel(parameter),
            PointerEscapes = ParameterPointerEscape.Escapes(parameter, model),
            Kind = parameter.RefKind is RefKind.Ref or RefKind.Out || isInReference
                ? KernelParameterKind.RefScalar
                : KernelParameterKind.Scalar,
            Container = ArrayContainerKind.None,
            TypeName = parameter.Type.GetFullyQualifiedCsharpName(),
            IsNullableReference =
                parameter.Type.IsReferenceType && parameter.NullableAnnotation == NullableAnnotation.Annotated,
            IsNullableValue = parameter.Type.IsNullableArrayLike(),
            IsRefLike = parameter.Type.IsRefLikeType,
            IsConstexpr = parameter.IsConstexprParameter(),
            HasExplicitDefault = parameter.HasExplicitDefaultValue,
            DefaultValueLiteral = parameter.HasExplicitDefaultValue
                ? FormatDefaultValue(parameter.Type, parameter.ExplicitDefaultValue)
                : null,
            IsCopiedIn = copyIn,
            IsCopiedOut = copyOut
        };

        // A user struct or a Nullable<T> wins over by-reference: ref MyStruct goes through the native shadow struct as
        // well
        if (HostShadowStructs.Has(marshaledType))
        {
            return ClassifyCustomStruct(parameter, shape, marshaledType, kernelClass);
        }

        if (marshaledType.TryGetArrayLikeElementType(out var elementType))
        {
            return ClassifyArray(shape with
            {
                Kind = ArrayReferenceParameters.IsWritten(parameter)
                    ? KernelParameterKind.ArrayReference
                    : KernelParameterKind.Array
            }, marshaledType, elementType, kernelClass);
        }

        return shape.IsByRef ? ClassifyReference(parameter, shape, kernelClass) : shape;
    }

    // A user struct or a Nullable of one, by value or by reference
    private static KernelParameterShape ClassifyCustomStruct(IParameterSymbol parameter,
        in KernelParameterShape shape, ITypeSymbol marshaledType, INamedTypeSymbol? kernelClass)
    {
        var hasArrayFields = HostShadowStructs.HoldsArrayFields(marshaledType);
        return shape with
        {
            Kind = KernelParameterKind.CustomStruct,
            IsNullableStruct = HostShadowStructs.TryGetNullableValue(marshaledType, out _),
            CudaAliasAlignment = shape.IsByRef ? GetAliasAlignment(marshaledType, HostDialects.Cuda) : 0,
            CpuAliasAlignment = shape.IsByRef ? GetAliasAlignment(marshaledType, HostDialects.Cpu) : 0,
            AotStructPath = AotHostNames.GetAotStructPath(marshaledType, kernelClass),
            MarshalMethodName = AotHostNames.GetQualifiedMarshalMethodName(marshaledType, kernelClass),
            UnmarshalMethodName = AotHostNames.GetQualifiedUnmarshalMethodName(marshaledType, kernelClass),
            UnmarshalArraysMethodName = hasArrayFields
                ? AotHostNames.GetQualifiedUnmarshalArraysMethodName(marshaledType, kernelClass)
                : null,
            BufferElementTypeName = shape.RefKind is RefKind.Ref or RefKind.Out
                ? GetBufferElementTypeName(parameter.Type, kernelClass)
                : null,
            IsShadowStructBuffer = shape.RefKind is RefKind.Ref or RefKind.Out &&
                IsShadowStructElement(parameter.Type),
            HasArrayFields = hasArrayFields,
            HoldsViewFields = HostShadowStructs.HoldsViewFields(marshaledType),
            HoldsSeveralArrayLikes = HostShadowStructs.HoldsSeveralArrayLikes(marshaledType),
            HeldArrayPaths = hasArrayFields ? CollectHeldArrayPaths(marshaledType) : default,
            CpuHoldsArrayMethodName = hasArrayFields
                ? AotHostNames.GetQualifiedHoldsArrayMethodName(marshaledType, kernelClass)
                : null,
            HeldArraysMethodName = hasArrayFields
                ? AotHostNames.GetQualifiedAliasHeldArraysMethodName(marshaledType, kernelClass)
                : null,
            Cuda = ParameterTransfer.Create(marshaledType, HostDialects.Cuda, kernelClass),
            Cpu = ParameterTransfer.Create(marshaledType, HostDialects.Cpu, kernelClass)
        };
    }

    // The accesses of the public T[] fields of a user struct, through public struct fields that hold arrays
    // [WHY] The launcher reads them from the caller's value; a field it cannot name from the generated code (private or
    // internal) is not read, so an empty array held there keeps the address of its own parameter. There is no depth
    // limit (a held array at any depth is one the device must compare), but a struct that holds itself (CS0523, which the
    // compiler still sees in the code it reports on) ends the walk where it meets itself on the path. The access after a
    // Nullable is ?. (a Nullable without a value holds no array): the generated check compiles for it and never reads
    // .Value of an empty one
    private static EquatableArray<string> CollectHeldArrayPaths(ITypeSymbol type)
    {
        var paths = ImmutableArray.CreateBuilder<string>();
        CollectHeldArrayPaths(type, "", null, paths);
        return paths.ToImmutable().AsEquatableArray();
    }

    private static void CollectHeldArrayPaths(ITypeSymbol type, string prefix, StructPath? structPath,
        ImmutableArray<string>.Builder paths)
    {
        if (type.UnwrapNullable() is not INamedTypeSymbol named)
        {
            return;
        }

        using var step = StructPath.Enter(structPath, named);
        if (step.IsCycle)
        {
            return;
        }

        var connector = HostShadowStructs.TryGetNullableValue(type, out _) ? "?." : ".";
        foreach (var member in named.GetMembers())
        {
            if (member is not IFieldSymbol { IsStatic: false, IsConst: false, DeclaredAccessibility: Accessibility.Public } field)
            {
                continue;
            }

            var path = prefix + connector + field.Name.ToCSharpIdentifier();
            if (field.Type is IArrayTypeSymbol { Rank: 1 })
            {
                paths.Add(path);
            }
            else if (HostShadowStructs.HoldsArrayFields(field.Type))
            {
                CollectHeldArrayPaths(field.Type, path, step.Path, paths);
            }
        }
    }

    // An array-like value: T[], Span, Memory, ArraySegment, ImmutableArray and their read-only forms
    private static KernelParameterShape ClassifyArray(in KernelParameterShape shape, ITypeSymbol marshaledType,
        ITypeSymbol elementType, INamedTypeSymbol? kernelClass)
    {
        var cpu = ParameterTransfer.Create(marshaledType, HostDialects.Cpu, kernelClass);
        return shape with
        {
            CudaAliasAlignment = GetAliasAlignment(elementType, HostDialects.Cuda),
            CpuAliasAlignment = GetAliasAlignment(elementType, HostDialects.Cpu),
            Container = GetContainer(marshaledType),
            ElementTypeName = elementType.GetFullyQualifiedCsharpName(),
            // A typed GpuBuffer<T> cannot take the array that the kernel assigns: the typed launcher takes the proxy
            BufferElementTypeName = shape.IsArrayReference ? null : GetBufferElementTypeName(elementType, kernelClass),
            IsShadowStructBuffer = !shape.IsArrayReference && IsShadowStructElement(elementType),
            HoldsViewFields = cpu.ConvertedElementHasArrayFields && HostShadowStructs.HoldsViewFields(elementType),
            HoldsSeveralArrayLikes = cpu.ConvertedElementHasArrayFields,
            CpuHoldsArrayMethodName = cpu.ConvertedElementHasArrayFields
                ? AotHostNames.GetQualifiedHoldsArrayMethodName(elementType, kernelClass)
                : null,
            HeldArraysMethodName = cpu.ConvertedElementHasArrayFields
                ? AotHostNames.GetQualifiedAliasHeldArraysMethodName(elementType, kernelClass)
                : null,
            Cuda = ParameterTransfer.Create(marshaledType, HostDialects.Cuda, kernelClass),
            Cpu = cpu
        };
    }

    // A scalar passed by ref, out or in
    private static KernelParameterShape ClassifyReference(IParameterSymbol parameter, in KernelParameterShape shape,
        INamedTypeSymbol? kernelClass) =>
        shape with
        {
            BufferElementTypeName = shape.RefKind is RefKind.Ref or RefKind.Out
                ? GetBufferElementTypeName(parameter.Type, kernelClass)
                : null,
            CudaAliasAlignment = GetAliasAlignment(parameter.Type, HostDialects.Cuda),
            CpuAliasAlignment = GetAliasAlignment(parameter.Type, HostDialects.Cpu),
            IsShadowStructBuffer = shape.RefKind is RefKind.Ref or RefKind.Out &&
                IsShadowStructElement(parameter.Type)
        };

    // The device alignment of an element or referenced value; a reference type, which no device memory holds as it is,
    // gets 0 (the runtime then derives it from the size)
    private static int GetAliasAlignment(ITypeSymbol type, ITranspilerDialect dialect) =>
        type.IsReferenceType ? 0 : TypeLayoutCalculator.GetDeviceLayout(type, dialect).Alignment;

    /// <summary>
    /// Whether an array of <paramref name="element"/> cannot be copied as one block on CUDA: a user struct whose host
    /// and device layouts differ (any class but <see cref="TransferClass.Identical"/>).
    /// </summary>
    public static bool IsConvertedOnCuda(ITypeSymbol element) => IsConverted(element, HostDialects.Cuda);

    /// <summary>
    /// Whether an array of <paramref name="element"/> cannot be copied as one block under <paramref name="dialect"/>: a
    /// user struct whose host and device layouts differ (any class but <see cref="TransferClass.Identical"/>).
    /// </summary>
    public static bool IsConverted(ITypeSymbol element, ITranspilerDialect dialect) =>
        HostShadowStructs.IsConverted(element, dialect);

    /// <summary>
    /// Whether the auto result array of a kernel returning <paramref name="returnType"/> is read back element by element
    /// under <paramref name="dialect"/> (#704): an unmanaged user struct that <see cref="IsConverted"/>. A managed return
    /// type is GSH0004 and gets no conversion.
    /// </summary>
    public static bool IsConvertedReturn(ITypeSymbol returnType, ITranspilerDialect dialect) =>
        returnType.IsUnmanagedType && IsConverted(returnType, dialect);

    // A user struct lives on the device in its native shadow layout, which the wrapper class declares as AotContexts.*
    private static string? GetBufferElementTypeName(ITypeSymbol element, INamedTypeSymbol? kernelClass) =>
        !element.IsUnmanagedType ? null
        : IsShadowStructElement(element) ? AotHostNames.GetAotStructPath(element, kernelClass)
        : element.GetFullyQualifiedCsharpName();

    // The GpuBuffer element that GetBufferElementTypeName spells as an AotContexts path: a user struct, and a
    // Nullable<T> whose CUDA layout differs from the host's (a GpuBuffer<int?> keeps its element type)
    private static bool IsShadowStructElement(ITypeSymbol element) =>
        element.IsUnmanagedType &&
        (TypeLayoutCalculator.IsUserStruct(element) || HostShadowStructs.IsConverted(element, HostDialects.Cuda));

    // The default as C# in the launcher's signature, whatever the build host's culture
    private static string FormatDefaultValue(ITypeSymbol type, object? value) => value switch
    {
        null => "default",
        string s => SymbolDisplay.FormatLiteral(s, true),
        _ when ConstexprLiteral.TryFormatConstant(type, value, out var literal) => literal.CSharp,
        // No device literal: the launcher still compiles, and GSH0003 reports the decimal in the kernel
        decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "default"
    };

    // Only reached for an array-like type, which TryGetArrayLikeElementType has already checked by namespace
#pragma warning disable HNT0003 // The namespace check is in TryGetArrayLikeElementType, the caller's guard
    /// <summary>The container of <paramref name="arrayLike"/>, an array-like type.</summary>
    internal static ArrayContainerKind GetContainer(ITypeSymbol arrayLike) => arrayLike switch
    {
        IArrayTypeSymbol => ArrayContainerKind.Array,
        { Name: TypeConstants.SpanType } => ArrayContainerKind.Span,
        { Name: TypeConstants.ReadOnlySpanType } => ArrayContainerKind.ReadOnlySpan,
        { Name: "Memory" } => ArrayContainerKind.Memory,
        { Name: "ReadOnlyMemory" } => ArrayContainerKind.ReadOnlyMemory,
        { Name: "ArraySegment" } => ArrayContainerKind.ArraySegment,
        { Name: "ImmutableArray" } => ArrayContainerKind.ImmutableArray,
        _ => throw new InvalidOperationException($"'{arrayLike.Name}' is not an array-like type.")
    };
#pragma warning restore HNT0003
}
