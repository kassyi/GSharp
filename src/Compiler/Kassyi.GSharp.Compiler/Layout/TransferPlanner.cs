using Kassyi.GSharp.Compiler.Marshaling;

namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>
/// Decides, once per type and dialect, how a value crosses the host-device boundary (<see cref="TransferPlan"/>).
/// </summary>
/// <remarks>
/// The sizes and offsets come from <see cref="TypeLayoutCalculator"/>; the planner only decides the kind. The launch
/// emitters decide whether a <c>Nullable&lt;T&gt;</c> is converted from its plan (<see cref="HostShadowStructs"/>); the
/// rest of the launch emitters and the layout diagnostics move onto it in later steps (#976).
/// </remarks>
internal static class TransferPlanner
{
    /// <summary>The transfer plan of <paramref name="type"/> under <paramref name="dialect"/>.</summary>
    /// <remarks>
    /// <paramref name="type"/> is a constructed type, as a kernel parameter or return type is. An unbound type
    /// parameter has no layout and is planned as <see cref="TransferPlan.Unsupported"/>, although
    /// <see cref="StructLayoutValidator.HasDeviceRepresentation"/> accepts it as a struct member.
    /// </remarks>
    public static TransferPlan Plan(ITypeSymbol type, ITranspilerDialect dialect) =>
        PlanType(type, dialect, new PlanScope());

    // The state of one Plan call: the structs being planned around the current one with their depth (the outermost is
    // 0), and the plans of the structs below that are finished, which a struct held twice shares instead of planning
    // again (the plan is an immutable tree). The same plans are kept for later calls (StructLayoutCache.AddPlan)
    private sealed class PlanScope
    {
        public Dictionary<ITypeSymbol, int> Open { get; } = new(SymbolEqualityComparer.Default);

        public Dictionary<ITypeSymbol, CachedStructPlan> Finished { get; } = new(SymbolEqualityComparer.Default);

        // The frame of the struct being planned; a frame of depth -1 stands for the type that Plan was asked about
        public PlanFrame Current { get; set; } = new(-1);
    }

    // What the planning of one struct has met below it. [WHY] A plan is shared only when it came out as it would for
    // the struct alone: no occurrence below it may be cut to a struct that is open around it (LowestCut), and the
    // structs it met are what a later context must not have open (CachedStructPlan.ConflictsWith)
    private sealed class PlanFrame(int depth)
    {
        public int Depth { get; } = depth;

        // The depth of the shallowest open struct that an occurrence below was cut to; int.MaxValue when there is none
        public int LowestCut { get; set; } = int.MaxValue;

        public HashSet<INamedTypeSymbol> Structs { get; } = new(SymbolEqualityComparer.Default);
    }

    private static TransferPlan PlanType(ITypeSymbol type, ITranspilerDialect dialect, PlanScope scope)
    {
        type = type.UnwrapNullableArrayLike() ?? type;

        if (type.TryGetArrayLikeElementType(out var element))
        {
            // [WHY] Unsupported anywhere in the tree is the plan of the whole tree, so that a check of the outermost
            // plan finds it; an array of an unsupported element is that element's plan
            var elementPlan = PlanType(element, dialect, scope);
            return elementPlan is TransferPlan.Unsupported
                ? elementPlan
                : new TransferPlan.ArrayView(elementPlan, dialect.ArrayViewLayout.Size);
        }

        if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol ||
            type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr ||
            type.TypeKind == TypeKind.Enum ||
            dialect.TryGetTypeLayout(type, out _))
        {
            return PlanLeaf(type, dialect);
        }

        if (type is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1
            } nullableType)
        {
            return PlanNullable(nullableType, dialect, scope);
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Struct } structType)
        {
            // [WHY] A struct cannot contain itself by value (CS0523), only through an array; the plan is a tree, so the
            // inner occurrence refers back to the enclosing plan by name
            scope.Current.Structs.Add(structType);
            if (TryFindOpen(structType, scope.Open, out var openDepth))
            {
                scope.Current.LowestCut = Math.Min(scope.Current.LowestCut, openDepth);
                return new TransferPlan.StructRef(
                    structType.GetFullyQualifiedCsharpName(),
                    AotHostNames.GetAotStructPath(structType),
                    HostLayoutCalculator.TryGetHostLayout(structType, out var host) ? host.Size : null,
                    TypeLayoutCalculator.GetDeviceLayout(structType, dialect).Size
                );
            }

            if (TryReuse(structType, dialect, scope, out var reused))
            {
                scope.Current.Structs.UnionWith(reused.Structs);
                return reused.Plan;
            }

            return PlanOpenedStruct(structType, dialect, scope);
        }

        return Unsupported($"'{TypeLayoutCalculator.FormatTypeName(type)}' has no layout on the device");
    }

    // Whether the struct is open around the current one, or is a larger construction of one that is (a walk over it
    // would never end); the depth of the shallowest such struct, so that a plan with this cut is known to depend on it
    private static bool TryFindOpen(INamedTypeSymbol structType, Dictionary<ITypeSymbol, int> open, out int depth)
    {
        var found = open.TryGetValue(structType, out depth);
        if (!found)
        {
            depth = int.MaxValue;
        }

        if (GrowingGenericStructs.TryFindGrownFrom(structType, open, out var grownFromDepth))
        {
            depth = Math.Min(depth, grownFromDepth);
            found = true;
        }

        return found;
    }

    // The plan this struct came out with before, if it is the same in the context of the current one: a struct that
    // the plan met is not open around it (a plan that met an open struct cut there, or would have)
    private static bool TryReuse(INamedTypeSymbol structType, ITranspilerDialect dialect, PlanScope scope,
        [NotNullWhen(true)] out CachedStructPlan? reused)
    {
        if ((scope.Finished.TryGetValue(structType, out reused) ||
             StructLayoutCache.TryGetPlan(structType, dialect, out reused)) &&
            !reused.ConflictsWith(scope.Open))
        {
            return true;
        }

        reused = null;
        return false;
    }

    // Plans a struct that is not open and has no plan to reuse, one level deeper than the current one. The plan is
    // kept when no occurrence below it was cut to a struct around it: it is then the plan of the struct alone
    private static TransferPlan PlanOpenedStruct(INamedTypeSymbol structType, ITranspilerDialect dialect,
        PlanScope scope)
    {
        var parent = scope.Current;
        var frame = new PlanFrame(scope.Open.Count);
        frame.Structs.Add(structType);
        scope.Open.Add(structType, frame.Depth);
        scope.Current = frame;

        var plan = PlanStruct(structType, dialect, scope);

        scope.Current = parent;
        scope.Open.Remove(structType);
        parent.LowestCut = Math.Min(parent.LowestCut, frame.LowestCut);
        parent.Structs.UnionWith(frame.Structs);

        // [WHY] A plan that is Unsupported ends at the first member that is, so the structs it met are only those up to
        // there, not all of the struct's. It is not kept, so that every kept plan has the complete set of structs it
        // met; keeping it would give the same results today, since the walk order is fixed
        if (frame.LowestCut >= frame.Depth && plan is not TransferPlan.Unsupported)
        {
            var finished = new CachedStructPlan(plan, frame.Structs);
            scope.Finished[structType] = finished;
            StructLayoutCache.AddPlan(structType, dialect, finished);
        }

        return plan;
    }

    // A primitive, an enum, a pointer or a type of the dialect's type map: one block when both sides have its size
    private static TransferPlan PlanLeaf(ITypeSymbol type, ITranspilerDialect dialect)
    {
        var device = TypeLayoutCalculator.GetDeviceLayout(type, dialect);
        if (!HostLayoutCalculator.TryGetHostLayout(type, out var host))
        {
            return Unsupported($"the host layout of '{TypeLayoutCalculator.FormatTypeName(type)}' is not known");
        }

        // [WHY] No entry of the dialect tables has a size other than the host's today. A leaf has no shadow struct
        // to convert through, so an entry that did would have to be reported rather than copied with the wrong size
        if (host.Size != device.Size)
        {
            return Unsupported($"'{TypeLayoutCalculator.FormatTypeName(type)}' is {host.Size} bytes on the host " +
                               $"and {device.Size} bytes on the device");
        }

        return new TransferPlan.Blit(
            host.Size,
            type.GetFullyQualifiedCsharpName(),
            null,
            ImmutableArray<MemberPlan>.Empty.AsEquatableArray()
        );
    }

    private static TransferPlan PlanNullable(INamedTypeSymbol nullableType, ITranspilerDialect dialect,
        PlanScope scope)
    {
        var valueType = nullableType.TypeArguments[0];
        var value = PlanType(valueType, dialect, scope);
        if (value is TransferPlan.Unsupported)
        {
            return value;
        }

        // [WHY] A Nullable converts through HasValue and GetValueOrDefault (design Q2 a), so it needs no host layout:
        // a LayoutKind.Auto value, or a value that holds an array (#972), crosses as its own Convert plan
        var device = TypeLayoutCalculator.GetDeviceLayout(nullableType, dialect);
        var valueOffset = TypeLayoutCalculator.AlignUp(1, TypeLayoutCalculator.GetDeviceLayout(valueType, dialect).Alignment);
        int? hostValueOffset = HostLayoutCalculator.TryGetHostLayout(valueType, out var hostValue)
            ? TypeLayoutCalculator.AlignUp(1, hostValue.Alignment)
            : null;
        return new TransferPlan.Nullable(
            value,
            valueOffset,
            hostValueOffset,
            HostLayoutCalculator.TryGetHostLayout(nullableType, out var host) ? host.Size : null,
            device.Size
        );
    }

    private static TransferPlan PlanStruct(INamedTypeSymbol structType, ITranspilerDialect dialect,
        PlanScope scope)
    {
        var isUserStruct = TypeLayoutCalculator.IsUserStruct(structType);
        if (!isUserStruct && !StructLayoutValidator.HasDeviceRepresentation(structType, dialect))
        {
            var typeName = TypeLayoutCalculator.FormatTypeName(structType);
            return new TransferPlan.Unsupported(
                GSharpDiagnostics.StructLayoutNotRepresentable.Id,
                $"'{typeName}' has no device representation",
                null,
                typeName
            );
        }

        var layout = TypeLayoutCalculator.GetStructLayout(structType, dialect);
        if (layout.Unsupported is { } unsupported)
        {
            return unsupported is { IsMissingDeviceType: true, FieldType: { } fieldType }
                ? new TransferPlan.Unsupported(
                    GSharpDiagnostics.FieldTypeHasNoDeviceRepresentation.Id,
                    unsupported.Reason,
                    unsupported.FieldPath,
                    TypeLayoutCalculator.FormatTypeName(fieldType)
                )
                : Unsupported(unsupported.Reason);
        }

        var members = PlanMembers(layout, dialect, scope, out var unsupportedMember);
        if (unsupportedMember is { } problem)
        {
            return problem;
        }

        var csharpType = structType.GetFullyQualifiedCsharpName();

        if (layout.Transfer == TransferClass.Identical)
        {
            var displayName = isUserStruct ? GlobalCppNames.GetTypePath(structType).ToDisplayString() : null;
            return new TransferPlan.Blit(layout.Host.Size, csharpType, displayName, members);
        }

        // [WHY] Only a user struct has a native shadow struct to convert through
        if (!isUserStruct)
        {
            return Unsupported(TransferClassifier.DescribeLayoutDifference(structType, dialect));
        }

        return new TransferPlan.Convert(
            csharpType,
            AotHostNames.GetAotStructPath(structType),
            members,
            layout.Host.IsKnown ? layout.Host.Size : null,
            layout.Device.Size
        );
    }

    // [WHY] An index loop: the host and device fields are two arrays in the same member order. The layout model does
    // not look into a Nullable or an array member, so the first member whose own plan is unsupported is passed up as
    // the struct's plan (unsupported)
    private static EquatableArray<MemberPlan> PlanMembers(StructLayoutInfo layout, ITranspilerDialect dialect,
        PlanScope scope, out TransferPlan.Unsupported? unsupported)
    {
        unsupported = null;
        var members = ImmutableArray.CreateBuilder<MemberPlan>(layout.DeviceFields.Length);
        for (var i = 0; i < layout.DeviceFields.Length; i++)
        {
            var field = layout.DeviceFields[i];
            var member = field.Member;
            var plan = PlanType(member.Type, dialect, scope);
            if (plan is TransferPlan.Unsupported memberProblem)
            {
                unsupported = FromMember(member, memberProblem);
                return default;
            }

            var access = GetAccess(member, out var accessAssembly);
            members.Add(new MemberPlan(
                member.Name,
                layout.Host.IsKnown ? layout.Host.Fields[i].Offset : null,
                field.Offset,
                member.ElementCount,
                member.Kind,
                member.Type.GetFullyQualifiedCsharpName(),
                access,
                accessAssembly,
                plan
            ));
        }

        return members.MoveToImmutable().AsEquatableArray();
    }

    // The plan of a struct whose member cannot cross, worded as the layout model words a nested struct's problem
    // (TypeLayoutCalculator.FindUnsupportedLayout): a type without a device representation below the member is
    // GSH0079 with the path from the struct, anything else GSH0078 with the member's reason
    private static TransferPlan.Unsupported FromMember(StructAbiMember member, TransferPlan.Unsupported problem)
    {
        var reason = $"field '{member.Name}' of type '{TypeLayoutCalculator.FormatTypeName(member.Type)}': {problem.Reason}";
        if (problem.FieldTypeName is null)
        {
            return Unsupported(reason);
        }

        var path = problem.FieldPath is null
            ? member.Name
            : member.Kind == StructAbiMemberKind.InlineArrayElement
                ? problem.FieldPath
                : $"{member.Name}.{problem.FieldPath}";
        return new TransferPlan.Unsupported(
            GSharpDiagnostics.FieldTypeHasNoDeviceRepresentation.Id,
            reason,
            path,
            problem.FieldTypeName
        );
    }

    // An ordinary field that a launcher can name: public, or internal in its own assembly. A pointer cannot be a type
    // argument of Unsafe.As, so a pointer field is left to the size check (KernelHostModel.IsNameableField).
    private static MemberAccess GetAccess(StructAbiMember member, out string accessAssembly)
    {
        accessAssembly = string.Empty;
        if (member is not { Kind: StructAbiMemberKind.Field, Symbol: IFieldSymbol field } ||
            field.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
        {
            return MemberAccess.NotNameable;
        }

        switch (field.DeclaredAccessibility)
        {
            case Accessibility.Public:
                return MemberAccess.Public;
            case Accessibility.Internal or Accessibility.ProtectedOrInternal:
                accessAssembly = field.ContainingAssembly.Name;
                return MemberAccess.Internal;
            default:
                return MemberAccess.NotNameable;
        }
    }

    private static TransferPlan.Unsupported Unsupported(string reason) =>
        new(GSharpDiagnostics.StructLayoutNotRepresentable.Id, reason, null, null);
}
