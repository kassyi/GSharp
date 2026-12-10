namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel;

/// <summary>
/// Decides where <c>[GpuKernel]</c> may be declared (GSH0111) and which kernel parameters have no device representation
/// (GSH0112). <see cref="KernelDeclarationAnalyzer"/> reports both, and the generator leaves out every kernel that
/// <see cref="IsLaunchable"/> rejects, so that the generated C# never has a declaration error that would hide the
/// analyzer diagnostics of the project.
/// </summary>
/// <remarks>
/// A kernel runs only through the launcher that the generator adds to the kernel's class. The launcher goes into a
/// <c>partial class</c> without type parameters, so the kernel must be an ordinary static, non-generic method of a
/// non-generic class. A declaration that C# or the runtime calls on its own (an operator, the entry point, a method
/// that implements an interface member, an extension method that C# calls by its name) would also run its body as
/// plain C# on the host, so it is rejected even where a launcher could be written.
/// </remarks>
internal static class KernelDeclaration
{
    // [WHY] TypeKind.Extension (a C# 14 extension block), written as its value from the time the compiler built
    // against Roslyn 4.8, which does not name it; Roslyn 5.9 does
    private const TypeKind ExtensionTypeKind = (TypeKind)14;

    /// <summary>Where <paramref name="kernel"/> is declared, and whether that place can have a launcher.</summary>
    public static KernelPlacement GetPlacement(IMethodSymbol kernel, Compilation compilation,
        CancellationToken cancellationToken)
    {
        var kind = GetKindPlacement(kernel);
        if (kind != KernelPlacement.Allowed)
        {
            return kind;
        }

        if (!kernel.IsStatic)
        {
            return KernelPlacement.InstanceMethod;
        }

        if (kernel.IsGenericMethod)
        {
            return KernelPlacement.GenericMethod;
        }

        for (var type = kernel.ContainingType; type is not null; type = type.ContainingType)
        {
            // [WHY] The parts of a file-local type are all in its file; the generated file cannot add one
            if (type.IsFileLocal)
            {
                return KernelPlacement.FileLocalTypeMember;
            }

            if (type.IsGenericType)
            {
                return KernelPlacement.MemberOfGenericType;
            }
        }

        return GetCallerPlacement(kernel, compilation, cancellationToken);
    }

    /// <summary>
    /// Whether the generator emits <paramref name="kernel"/>: its placement is <see cref="KernelPlacement.Allowed"/>,
    /// it has a body, its class and the types around it are partial (GSH0036), every parameter has a device
    /// representation, and its return type can be the element of the launcher's result array.
    /// </summary>
    public static bool IsLaunchable(IMethodSymbol kernel, Compilation compilation,
        CancellationToken cancellationToken) =>
        GetPlacement(kernel, compilation, cancellationToken) == KernelPlacement.Allowed &&
        HasBody(kernel) &&
        AreContainingTypesPartial(kernel, cancellationToken) &&
        !kernel.Parameters
            .AsStackEnumerable()
            .Any(static parameter => FindManagedReference(parameter.Type) is not null) &&
        HasLaunchableReturnType(kernel);

    /// <summary>
    /// The reference type that makes a kernel parameter of <paramref name="type"/> have no device representation: the
    /// type itself when it is a reference type other than an array (a class, <see cref="string"/>, an interface, a
    /// delegate, <see cref="object"/>, <c>dynamic</c>), or such a type inside it: the innermost element of an array or
    /// span, the value of a <see cref="Nullable{T}"/>, an element of a tuple; an array or span whose element is again
    /// an array or span (<c>int[][]</c>), whose rows the launcher would have to pass one buffer each; otherwise
    /// <see langword="null"/>. GSH0112 reports it, except <c>dynamic</c>, which GSH0003 reports.
    /// </summary>
    public static ITypeSymbol? FindManagedReference(ITypeSymbol type) =>
        FindManagedReference(type, skipDelegates: false, isLaunched: true);

    /// <summary>
    /// The reference type that makes a device function parameter of <paramref name="type"/> have no device
    /// representation: <see cref="FindManagedReference(ITypeSymbol)"/> without the delegates, which a device function
    /// takes as a callable value, without a <see cref="string"/> parameter, which it takes as a view of UTF-16
    /// code units (a string inside an array, a tuple or a nullable still has none), and without the arrays of arrays,
    /// which device code builds from views of its own (<c>int[][] rows = new int[2][]</c>) and passes on.
    /// </summary>
    public static ITypeSymbol? FindDeviceFunctionManagedReference(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_String
            ? null
            : FindManagedReference(type, skipDelegates: true, isLaunched: false);

    private static ITypeSymbol? FindManagedReference(ITypeSymbol type, bool skipDelegates, bool isLaunched,
        bool insideArrayLike = false)
    {
        var element = type.UnwrapNullable();
        var arrayOfArrays = StepIntoArrayLike(ref element, isLaunched, ref insideArrayLike);
        if (isLaunched && FindHoldingStruct(element) is { } holder)
        {
            return holder;
        }

        if (element is INamedTypeSymbol { IsTupleType: true } tuple)
        {
            return tuple.TupleElements
                .AsStackEnumerable()
                .Select(
                    (skipDelegates, isLaunched, insideArrayLike),
                    static (field, rules) => FindManagedReference(
                        field.Type, rules.skipDelegates, rules.isLaunched, rules.insideArrayLike))
                .FirstOrDefault(static reference => reference is not null) ?? arrayOfArrays;
        }

        return element is { IsReferenceType: true } and not (ITypeParameterSymbol or IErrorTypeSymbol) &&
               !(skipDelegates && element.TypeKind == TypeKind.Delegate)
            ? element
            : arrayOfArrays;
    }

    // Replaces element by the innermost element of the arrays and spans around it, and returns the first array or span
    // that is itself an element of another
    private static ITypeSymbol? StepIntoArrayLike(ref ITypeSymbol element, bool isLaunched, ref bool insideArrayLike)
    {
        ITypeSymbol? arrayOfArrays = null;
        while (true)
        {
            // [WHY] The launcher pins the outer array and passes its elements as they are: the row references of a
            // jagged array are 8-byte managed references, which the device reads as 16-byte views of its own. The same
            // holds for an array or span of tuples that hold an array. A reference type inside the rows (string,
            // dynamic) is reported first, as for a one-dimensional array of it
            if (isLaunched && insideArrayLike && element.IsArrayLikeType())
            {
                arrayOfArrays ??= element;
            }

            if (!element.TryGetArrayLikeElementType(out var inner))
            {
                return arrayOfArrays;
            }

            insideArrayLike = true;
            element = inner.UnwrapNullable();
        }
    }

    // The struct itself when the launcher cannot copy it to the device
    private static ITypeSymbol? FindHoldingStruct(ITypeSymbol element) => element switch
    {
        // [WHY] A ref struct with a field that holds a reference (an array, a span such as a StackLinq query, a ref
        // field, a pointer, a class) has nothing the launcher can copy to the device; its marshaling helpers fail to
        // build (CS0192, CS9244). A ref struct of plain values has no such field and launches
        INamedTypeSymbol { IsRefLikeType: true, IsTupleType: false } refStruct
            when HoldsField(refStruct, FieldHazard.ManagedReference) => refStruct,
        // [WHY] A struct that holds an array is marshaled element by element, but the rows of a field that is an array
        // of arrays are managed references, which the marshaling cannot pin (ArgumentException at the launch), as for a
        // parameter of that type
        INamedTypeSymbol
            {
                TypeKind: TypeKind.Struct, IsRefLikeType: false, IsTupleType: false, SpecialType: SpecialType.None
            } plain when HoldsField(plain, FieldHazard.JaggedArray) => plain,
        _ => null
    };

    // Whether an instance field of the struct, or of a struct in it, has the hazard. A struct cannot contain itself
    // (CS0523), so the walk ends; the set only keeps broken code from looping, and a struct met twice has been walked.
    // A larger construction of a generic struct that names itself (G<T> { G<G<T>> Inner; }) is never the same type
    // twice, so it stops there (GrowingGenericStructs)
    private static bool HoldsField(INamedTypeSymbol structType, FieldHazard hazard,
        HashSet<INamedTypeSymbol>? visited = null)
    {
        foreach (var member in structType.GetMembers())
        {
            if (member is not IFieldSymbol { IsStatic: false, IsConst: false } field)
            {
                continue;
            }

            if (IsHazard(field, hazard))
            {
                return true;
            }

            if (field.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } inner)
            {
                visited ??= new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) { structType };
                if (!GrowingGenericStructs.IsLargerConstruction(inner, visited) && visited.Add(inner) &&
                    HoldsField(inner, hazard, visited))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A reference type, a ref field or a pointer is a host address the device cannot use; an array of arrays has rows
    // that are such addresses (an array of views, Memory<int>[], is converted element by element; a view of arrays,
    // Memory<int[]>, is collected by the launch alias plan and is not diagnosed here)
    // [WHY] A fixed-size buffer is inline storage that the launcher copies with the struct, yet Roslyn gives its field
    // the pointer type of its first element, so the field is told apart by IsFixedSizeBuffer
    private static bool IsHazard(IFieldSymbol field, FieldHazard hazard) => hazard switch
    {
        FieldHazard.ManagedReference => field.RefKind != RefKind.None ||
                                        field.Type.IsReferenceType ||
                                        (!field.IsFixedSizeBuffer &&
                                         field.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer),
        _ => field.Type is IArrayTypeSymbol { ElementType: IArrayTypeSymbol }
    };

    private enum FieldHazard
    {
        ManagedReference,
        JaggedArray
    }

    /// <summary>The text of GSH0111 that names <paramref name="placement"/>.</summary>
    public static string Describe(KernelPlacement placement, IMethodSymbol kernel) => placement switch
    {
        KernelPlacement.Lambda => "a lambda",
        KernelPlacement.LocalFunction => "a local function",
        KernelPlacement.Operator => "an operator",
        KernelPlacement.ConversionOperator => "a conversion operator",
        KernelPlacement.Accessor => "an accessor",
        KernelPlacement.StructMember => "a member of a struct",
        KernelPlacement.InterfaceMember => "a member of an interface",
        KernelPlacement.ExtensionBlockMember => "a member of an extension block",
        KernelPlacement.OtherTypeMember => "a member of a type that is not a class",
        KernelPlacement.FileLocalTypeMember => "a member of a file-local type",
        KernelPlacement.InstanceMethod => "an instance method",
        KernelPlacement.GenericMethod => "a generic method",
        KernelPlacement.MemberOfGenericType => "a member of a generic type",
        KernelPlacement.EntryPoint => "the entry point",
        KernelPlacement.ModuleInitializer => "a [ModuleInitializer] method",
        KernelPlacement.UnmanagedCallersOnly => "an [UnmanagedCallersOnly] method",
        KernelPlacement.InterfaceImplementation => "a method that implements an interface member",
        KernelPlacement.PatternExtension => $"an extension method that C# calls by its name '{kernel.Name}'",
        KernelPlacement.CollectionBuilderMethod => "a method that [CollectionBuilder] names",
        _ => throw new ArgumentOutOfRangeException(nameof(placement), placement, null)
    };

    // The kind of method, and the type it is declared in
    private static KernelPlacement GetKindPlacement(IMethodSymbol kernel) => kernel.MethodKind switch
    {
        MethodKind.AnonymousFunction => KernelPlacement.Lambda,
        MethodKind.LocalFunction => KernelPlacement.LocalFunction,
        MethodKind.UserDefinedOperator => KernelPlacement.Operator,
        MethodKind.Conversion => KernelPlacement.ConversionOperator,
        MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove
            or MethodKind.EventRaise => KernelPlacement.Accessor,
        MethodKind.ExplicitInterfaceImplementation => KernelPlacement.InterfaceImplementation,
        _ => GetTypePlacement(kernel.ContainingType)
    };

    // The launcher is added to a partial class, which cannot extend another kind of type
    private static KernelPlacement GetTypePlacement(INamedTypeSymbol type) => type.TypeKind switch
    {
        TypeKind.Class => KernelPlacement.Allowed,
        TypeKind.Struct => KernelPlacement.StructMember,
        TypeKind.Interface => KernelPlacement.InterfaceMember,
        ExtensionTypeKind => KernelPlacement.ExtensionBlockMember,
        _ => KernelPlacement.OtherTypeMember
    };

    // A static method of a class that the runtime, native code or C# itself calls without a launcher
    private static KernelPlacement GetCallerPlacement(IMethodSymbol kernel, Compilation compilation,
        CancellationToken cancellationToken)
    {
        if (kernel.Name == WellKnownMemberNames.EntryPointMethodName &&
            kernel.IsEqualTo(compilation.GetEntryPoint(cancellationToken)))
        {
            return KernelPlacement.EntryPoint;
        }

        if (kernel.HasAttribute(KnownAttributes.ModuleInitializer))
        {
            return KernelPlacement.ModuleInitializer;
        }

        if (kernel.HasAttribute(KnownAttributes.UnmanagedCallersOnly))
        {
            return KernelPlacement.UnmanagedCallersOnly;
        }

        if (ImplementsInterfaceMember(kernel))
        {
            return KernelPlacement.InterfaceImplementation;
        }

        if (kernel.IsExtensionMethod && IsPatternMethodName(kernel.Name))
        {
            return KernelPlacement.PatternExtension;
        }

        return IsNamedByCollectionBuilder(kernel) ? KernelPlacement.CollectionBuilderMethod : KernelPlacement.Allowed;
    }

    // A static abstract or virtual interface member that the kernel implements is called as T.Member() in generic code
    private static bool ImplementsInterfaceMember(IMethodSymbol kernel) =>
        kernel.ContainingType.AllInterfaces
            .AsStackEnumerable()
            .Any(kernel, static (contract, method) => contract.GetMembers(method.Name)
                .AsStackEnumerable()
                .Any(method, static (member, implementation) => implementation.ContainingType
                    .FindImplementationForInterfaceMember(member)
                    .IsEqualTo(implementation)
                )
            );

    // The names of the extension methods that C# looks up to expand foreach, await foreach, a deconstruction, await,
    // fixed, a collection initializer and using
    private static bool IsPatternMethodName(string name) => name is
        WellKnownMemberNames.GetEnumeratorMethodName or WellKnownMemberNames.GetAsyncEnumeratorMethodName or
        WellKnownMemberNames.DeconstructMethodName or WellKnownMemberNames.GetAwaiter or
        WellKnownMemberNames.CollectionInitializerAddMethodName or WellKnownMemberNames.DisposeMethodName or
        WellKnownMemberNames.DisposeAsyncMethodName or "GetPinnableReference";

    // [CollectionBuilder(typeof(Builder), "Create")] on the collection type, which is what Create returns
    private static bool IsNamedByCollectionBuilder(IMethodSymbol kernel) =>
        CollectionBuilderMethod.TryGetDeclaration(kernel.ReturnType, out var builder, out var methodName) &&
        methodName == kernel.Name &&
        builder.IsEqualTo(kernel.ContainingType.OriginalDefinition);

    // An extern method, or a partial method without an implementing declaration, has nothing to launch (GSH0003)
    private static bool HasBody(IMethodSymbol kernel) =>
        !kernel.IsExtern && !kernel.IsAbstract && !kernel.IsPartialWithoutImplementation();

    // The generator reopens the class and every type around it with a partial declaration; GSH0036 reports the types
    // that are not partial
    private static bool AreContainingTypesPartial(IMethodSymbol kernel, CancellationToken cancellationToken)
    {
        for (var type = kernel.ContainingType; type is not null; type = type.ContainingType)
        {
            var partial = type.DeclaringSyntaxReferences
                .AsStackEnumerable()
                .All(cancellationToken, static (reference, token) =>
                    reference.GetSyntax(token) is TypeDeclarationSyntax declaration &&
                    declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
            if (!partial)
            {
                return false;
            }
        }

        return true;
    }

    // The launcher returns the results of all threads in an array of the return type
    private static bool HasLaunchableReturnType(IMethodSymbol kernel) =>
        kernel.ReturnsVoid ||
        IteratorTypeResolver.IsDeviceIteratorMethod(kernel) ||
        kernel.ReturnType is { IsUnmanagedType: true, IsRefLikeType: false };
}
