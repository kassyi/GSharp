namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>A struct member that a kernel reaches and whose managed copy cannot be written (CURI0134).</summary>
/// <param name="Member">The member whose copy is needed.</param>
/// <param name="Reason">Why it cannot be written, as the end of a sentence that starts with "it".</param>
/// <param name="Site">The <c>using</c> that reaches it.</param>
internal readonly record struct ManagedMemberObstacle(IMethodSymbol Member, string Reason, SyntaxNode Site);

/// <summary>
/// The forms that Curius cannot write a managed copy of a struct member for (CURI0134), found in the body of the member
/// (<see cref="FindInBody"/>) and on the way from a kernel (<see cref="FindReachable(IMethodSymbol, Compilation)"/>).
/// </summary>
/// <remarks>
/// [WHY] The copy lives in a static class beside the struct and takes the struct by reference as <c>this</c>. It names
/// what the user's body names through that class, so it cannot reach a member that is private to the struct unless
/// the stub of <see cref="ManagedAccessorSet"/> does, and it cannot capture the reference in a lambda.
/// </remarks>
internal static class ManagedMemberObstacles
{
    /// <summary>
    /// Why the body of <paramref name="member"/> cannot be copied into the holder of <paramref name="plan"/>, or
    /// <see langword="null"/> when it can.
    /// </summary>
    public static string? FindInBody(IMethodSymbol member, ManagedHolderPlan plan, Compilation compilation)
    {
        if (!member.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return "it has no body in this assembly";
        }

        if (FileLocalNames.FindOwnName(member, compilation) is { } fileLocal)
        {
            return $"its body names the file-local type '{TypeLayoutCalculator.FormatTypeName(fileLocal)}', " +
                   "which generated code cannot name";
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var self = member.ContainingType.OriginalDefinition;
        foreach (var node in declaration.DescendantNodes())
        {
            if (node is ThisExpressionSyntax or BaseExpressionSyntax && IsInClosure(node, declaration))
            {
                return ClosureReason;
            }

            if (node is not SimpleNameSyntax name || IsInNameof(name, model) || model.GetSymbol(name) is not { } symbol)
            {
                continue;
            }

            if (IsMemberOf(symbol, self))
            {
                // A member of the struct is read through the reference that the copy takes, which a lambda cannot capture
                if (!symbol.IsStatic && IsImplicitSelfPosition(name) && IsInClosure(name, declaration))
                {
                    return ClosureReason;
                }
            }
            else if (symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } &&
                     SymbolEqualityComparer.Default.Equals(constructor.ContainingType.OriginalDefinition, self))
            {
                return "its body reads a parameter of the primary constructor, which a copy cannot reach";
            }

            if (symbol is ILocalSymbol or IParameterSymbol or ITypeParameterSymbol or INamespaceSymbol or ILabelSymbol or
                IRangeVariableSymbol or IDiscardSymbol or IAliasSymbol or IPreprocessingSymbol or IMethodSymbol
                {
                    MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction
                })
            {
                continue;
            }

            if (!CanReach(symbol, self, plan, compilation))
            {
                return $"its body names '{symbol.Name}', which generated code outside the struct cannot reach";
            }
        }

        return null;
    }

    /// <summary>
    /// The first struct member whose copy is needed and cannot be written that <paramref name="root"/> (a kernel or a
    /// device function) reaches through its device functions and the copies of the members it routes, or
    /// <see langword="null"/>.
    /// </summary>
    public static ManagedMemberObstacle? FindReachable(IMethodSymbol root, Compilation compilation) =>
        FindReachable(root.OriginalDefinition, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    private const string ClosureReason =
        "its body uses the struct inside a lambda or local function, " +
        "which a copy that takes the struct by reference cannot capture";

    private static ManagedMemberObstacle? FindReachable(IMethodSymbol method, Compilation compilation,
        HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(method) || !TryGetBodies(method, compilation, out var bodies))
        {
            return null;
        }

        foreach (var site in DirectCallees.Of(bodies, TypeArgumentMap.None, compilation))
        {
            var callee = site.Callee.OriginalDefinition;
            if (site.Site is UsingStatementSyntax or LocalDeclarationStatementSyntax &&
                ManagedMemberKinds.Classify(callee) != ManagedMemberKind.None)
            {
                var route = ManagedMemberRoutes.Of(callee, compilation);
                if (route.Form == ManagedRouteForm.Unavailable)
                {
                    return new ManagedMemberObstacle(callee, route.UnavailableReason ?? "", site.Site);
                }

                if (route.Form == ManagedRouteForm.StaticDispose &&
                    FindReachable(callee, compilation, visited) is { } deeper)
                {
                    return deeper;
                }
            }
            else if (ManagedVersionAnalysis.GetDefinition(callee) is var definition &&
                     definition.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
                     FindReachable(definition, compilation, visited) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // The body of a device function or struct member, or of a kernel, which is no device function
    private static bool TryGetBodies(IMethodSymbol method, Compilation compilation, out ImmutableArray<SyntaxNode> bodies)
    {
        if (DeviceFunctionBodies.TryGet(method, compilation, out bodies))
        {
            return true;
        }

        if (method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) &&
            compilation.ContainsSyntaxTree(declaration.SyntaxTree) && declaration.HasBody())
        {
            bodies = [ManagedMemberAnalysis.BodyOf(declaration)];
            return true;
        }

        bodies = default;
        return false;
    }

    private static bool IsMemberOf(ISymbol symbol, INamedTypeSymbol self) =>
        symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingType?.OriginalDefinition, self);

    // Whether the copy can name the symbol: it is reachable from the holder, or it is an instance field or auto-property
    // of the struct, which a stub reaches
    private static bool CanReach(ISymbol symbol, INamedTypeSymbol self, ManagedHolderPlan plan, Compilation compilation)
    {
        if (plan.CanName(symbol, compilation))
        {
            return true;
        }

        return symbol switch
        {
            IFieldSymbol { IsStatic: false, IsConst: false } field when IsMemberOf(field, self) =>
                CanNameType(field.Type, plan, compilation),
            IPropertySymbol { IsStatic: false } property when IsMemberOf(property, self) &&
                                                              StructAbiMembers.TryGetBackingField(property, out _) =>
                CanNameType(property.Type, plan, compilation),
            _ => false
        };
    }

    private static bool CanNameType(ITypeSymbol type, ManagedHolderPlan plan, Compilation compilation) => type switch
    {
        IArrayTypeSymbol array => CanNameType(array.ElementType, plan, compilation),
        IPointerTypeSymbol pointer => CanNameType(pointer.PointedAtType, plan, compilation),
        INamedTypeSymbol named => plan.CanName(named, compilation) &&
                                  named.TypeArguments.AsStackEnumerable()
                                      .All((plan, compilation), static (t, s) => CanNameType(t, s.plan, s.compilation)),
        _ => true
    };

    private static bool IsInClosure(SyntaxNode node, SyntaxNode body)
    {
        for (var current = node.Parent; current is not null && current != body; current = current.Parent)
        {
            if (current is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the name stands where an instance member of the enclosing type is read through an implicit <c>this</c>:
    /// not after a qualifier, not the label of an argument, and not the member that an object initializer sets.
    /// </summary>
    internal static bool IsImplicitSelfPosition(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name != name,
        QualifiedNameSyntax qualified => qualified.Right != name,
        MemberBindingExpressionSyntax or AliasQualifiedNameSyntax or NameColonSyntax or NameEqualsSyntax => false,
        AssignmentExpressionSyntax
        {
            Parent: InitializerExpressionSyntax
            {
                Parent: BaseObjectCreationExpressionSyntax or WithExpressionSyntax
            }
        } assignment => assignment.Left != name,
        _ => true
    };

    private static bool IsInNameof(SyntaxNode node, SemanticModel model)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is InvocationExpressionSyntax invocation && NameofOperator.Is(invocation, model))
            {
                return true;
            }

            if (current is StatementSyntax or MemberDeclarationSyntax)
            {
                return false;
            }
        }

        return false;
    }
}
