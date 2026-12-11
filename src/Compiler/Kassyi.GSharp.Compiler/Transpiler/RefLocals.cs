using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Writes the declarations of ref locals: a pointer (<c>T* a = &amp;x;</c>), as a <c>ref</c> / <c>out</c> parameter is
/// (<see cref="RefSyntaxHelper"/>).
/// </summary>
/// <remarks>
/// [WHY] The uses of a ref local are already written as <c>(*a)</c> (<c>IdentifierNameTranspiler</c>); a C++ reference
/// cannot be rebound (<c>a = ref y;</c>), so the local is a pointer. The initializer <c>ref x</c> is the address of
/// <c>x</c> (a <c>ref</c> / <c>out</c> parameter or another ref local, already a pointer, is not wrapped twice); a
/// conditional <c>ref (c ? ref a : ref b)</c> is the address of the conditional, which the conditional expression
/// already writes as the dereference of the chosen address. A ref local that a <c>goto</c>
/// may jump past is declared and assigned apart, as the other locals are (<see cref="GotoJumpAnalysis"/>). Roslyn does
/// the same in IL: a ref local is a managed pointer local, and the iteration variable of <c>foreach (ref ...)</c> is
/// declared in the body of each iteration.
/// </remarks>
internal static class RefLocals
{
    /// <summary>Writes the pointer that the ref expression <paramref name="node"/> stands for.</summary>
    public static void AppendReferenced(RefExpressionSyntax node, ref TranspileContext context)
    {
        RefSyntaxHelper.TranspileAsByRefArgument(ref context, node.Expression);
    }

    /// <summary>
    /// Writes <c>&lt;type&gt;* &lt;name&gt; = &lt;pointer&gt;</c> for the declarator of a ref local, or
    /// <see langword="false"/> when <paramref name="declarator"/> is not one.
    /// </summary>
    public static bool TryWriteDeclaration(VariableDeclaratorSyntax declarator, ref bool hasEmittedAny,
        ref TranspileContext context)
    {
        if (declarator.Parent is not VariableDeclarationSyntax declaration ||
            RefTypeOf(declaration) is not { } refType)
        {
            return false;
        }

        // A reference that a lowering pass made has no symbol: it is a pointer of the type of what it selects
        var compilerMade = IsCompilerMade(declarator);
        var local = context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(declarator);
        if (local is null && !compilerMade)
        {
            return false;
        }

        if (hasEmittedAny)
        {
            context.Emitter.Writer.AppendLine(";");
        }

        hasEmittedAny = true;

        // The block around the switch declares the pointer that another switch section uses: <name> = <pointer>
        if (!compilerMade && SwitchSectionLocals.IsDeclaredBeforeSwitch(declarator, context.Query.SemanticModel))
        {
            CppNameResolver.AppendDeclaredName(declarator, declarator.Identifier, ref context);
            DeclarationTranspilerHelper.WriteDeclaratorInitializer(declarator, ref context);
            return true;
        }

        if (local is null)
        {
            WriteCompilerMadeType(declarator, refType, ref context);
        }
        else
        {
            WriteType(local, ref context);
        }

        CppNameResolver.AppendDeclaredName(declarator, declarator.Identifier, ref context);
        if (declarator.Initializer == null)
        {
            return true;
        }

        // <type>* <name>;
        // <name> = <pointer>
        if (declaration.Parent is StatementSyntax statement && GotoJumpAnalysis.MayBeJumpedOver(statement))
        {
            context.Emitter.Writer.AppendLine(";");
            CppNameResolver.AppendDeclaredName(declarator, declarator.Identifier, ref context);
        }

        DeclarationTranspilerHelper.WriteDeclaratorInitializer(declarator, ref context);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="declaration"/> declares ref locals: <c>ref int x = ref y</c>, also <c>scoped ref</c> and
    /// <c>ref readonly</c>.
    /// </summary>
    public static bool IsRefDeclaration(VariableDeclarationSyntax declaration) => RefTypeOf(declaration) is not null;

    private static RefTypeSyntax? RefTypeOf(VariableDeclarationSyntax declaration) =>
        declaration.Type switch
        {
            RefTypeSyntax refType => refType,
            ScopedTypeSyntax { Type: RefTypeSyntax refType } => refType,
            _ => null,
        };

    /// <summary>
    /// Writes <c>[const ]&lt;type&gt; *&lt;name&gt; = &lt;pointer&gt;, *&lt;name&gt; = &lt;pointer&gt;</c>, the ref
    /// locals that a <c>for</c> statement declares (<c>for (ref int x = ref p, y = ref q; ...)</c>), or
    /// <see langword="false"/> when <paramref name="declaration"/> declares no ref local. A declaration of C++ names
    /// the type of its declarators once, so a pointer type is split: the type it points at is written once and each
    /// declarator carries the stars (<c>for (ref int* x = ref p, y = ref q; ...)</c> is <c>int **x = p, **y = q</c>),
    /// with the <c>const</c> of a <c>ref readonly</c> pointer after the stars of the pointer that it makes constant
    /// (<c>int *const *x</c>).
    /// </summary>
    public static bool TryWriteForDeclaration(VariableDeclarationSyntax declaration, ref TranspileContext context)
    {
        if (!IsRefDeclaration(declaration) ||
            declaration.Variables is not [var first, ..] ||
            context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(first) is not { } local)
        {
            return false;
        }

        var isReadOnly = local.RefKind == RefKind.RefReadOnly;
        var pointedAt = local.Type;
        var depth = 0;
        while (pointedAt is IPointerTypeSymbol pointer)
        {
            pointedAt = pointer.PointedAtType;
            depth++;
        }

        context.Emitter.Writer.AppendIf(isReadOnly && depth == 0, "const ");
        context.Emitter.Dialect.AppendType(ref context, pointedAt);
        context.Emitter.Writer.Append(' ');
        for (var i = 0; i < declaration.Variables.Count; i++)
        {
            var variable = declaration.Variables[i];
            context.Emitter.Writer.AppendIf(i > 0, ",");
            for (var star = 0; star < depth; star++)
            {
                context.Emitter.Writer.Append('*');
            }

            context.Emitter.Writer.AppendIf(isReadOnly && depth > 0, "const ");
            context.Emitter.Writer.Append('*');
            CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
            DeclarationTranspilerHelper.WriteDeclaratorInitializer(variable, ref context);
        }

        return true;
    }

    /// <summary>
    /// Writes <c>&lt;name&gt; = &lt;pointer&gt;</c> for <c>a = ref y;</c>, or <see langword="false"/> when
    /// <paramref name="node"/> is not the rebinding of a ref local.
    /// </summary>
    public static bool TryWriteRebinding(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
            node.Right is not RefExpressionSyntax ||
            node.Left is not IdentifierNameSyntax left ||
            context.Query.SemanticModel.GetSymbol(left) is not ILocalSymbol { IsRef: true } local)
        {
            return false;
        }

        CppNameResolver.AppendSymbolName(local, ref context);
        context.Emitter.Writer.Append('=');
        context.Visitor.Visit(node.Right);
        return true;
    }

    /// <summary>
    /// Writes <c>{ &lt;type&gt;* e = &amp;__gsharp_foreach_e_&lt;n&gt;; &lt;body&gt; }</c>, the body of a
    /// <c>foreach (ref ...)</c> whose loop variable is the pointer to the element.
    /// </summary>
    public static void WriteForEachElementBody(ForEachStatementSyntax node, int rawElement,
        ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            if (context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(node) is { } local)
            {
                WriteType(local, ref context);
            }

            CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
            context.Emitter.Writer.AppendLine($" = &{GSharpInternalNames.Lowering.ForEachElementPrefix}{rawElement};");
            LoopBodyWriter.WriteInOpenScope(node, node.Statement, visitBlockDirectlyWhenUnlabeled: true, ref context);
        }
    }

    /// <summary>
    /// Writes <c>-&gt; [const ]&lt;type&gt;&amp; </c> for the lambda of a local function that returns <c>ref</c> or
    /// <c>ref readonly</c>, so that the lambda returns the lvalue and not a copy of it; nothing for another function.
    /// </summary>
    public static void AppendReferenceReturn(IMethodSymbol? method, ref TranspileContext context)
    {
        if (method is not { RefKind: RefKind.Ref or RefKind.RefReadOnly })
        {
            return;
        }

        context.Emitter.Writer.Append("-> ");
        AppendReturnType(method, ref context);
        context.Emitter.Writer.Append(' ');
    }

    /// <summary><c>[const ]&lt;type&gt;[&amp;]</c> (<c>&lt;type&gt; const[&amp;]</c> for a pointer): the C++ return type of a local function.</summary>
    public static void AppendReturnType(IMethodSymbol? method, ref TranspileContext context)
    {
        var isReadOnly = method is { RefKind: RefKind.RefReadOnly };
        CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, isReadOnly, method?.ReturnType);
        context.Emitter.Dialect.AppendType(ref context, method?.ReturnType);
        CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, isReadOnly, method?.ReturnType);
        context.Emitter.Writer.AppendIf(method is { RefKind: RefKind.Ref or RefKind.RefReadOnly }, "&");
    }

    /// <summary>
    /// Whether <paramref name="node"/>, the declarator or a use of a reference that a lowering pass made, is one: it
    /// has no symbol to say that it is a ref local, so the pass marks it
    /// (<see cref="LoweringAnnotations.RefTempAnnotationKind"/>), as it records the type of a temporary
    /// (<see cref="LoweringAnnotations.SpilledTypeSpanAnnotationKind"/>).
    /// </summary>
    internal static bool IsCompilerMade(SyntaxNode node) =>
        node.HasAnnotations(LoweringAnnotations.RefTempAnnotationKind);

    // [const ]<type>* , the type of the pointer that a compiler-made reference holds: the type of what it selects, which
    // its declarator records, or auto* (the address of the initializer) when that is not known
    private static void WriteCompilerMadeType(VariableDeclaratorSyntax declarator, RefTypeSyntax refType,
        ref TranspileContext context)
    {
        var isReadOnly = refType.ReadOnlyKeyword.IsKind(SyntaxKind.ReadOnlyKeyword);
        var type = context.Query.SemanticModel.GetTypeSymbol(declarator);
        CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, isReadOnly, type);
        if (type is not null)
        {
            context.Emitter.Dialect.AppendType(ref context, type);
            CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, isReadOnly, type);
        }
        else
        {
            context.Emitter.Writer.AppendIf(isReadOnly, "const ");
            context.Emitter.Writer.Append("auto");
        }

        context.Emitter.Writer.Append("* ");
    }

    // [const ]<type>* , the type of the pointer that the ref local holds
    internal static void WriteType(ILocalSymbol local, ref TranspileContext context)
    {
        // A SharedMemory<T> is the pointer to its memory: the ref local holds a T**, and a readonly one a T* const*
        // (the handle is readonly, the elements are not; #2406)
        var isReadOnly = local.RefKind == RefKind.RefReadOnly;
        var isSharedMemory = local.Type.IsSharedMemoryType();
        CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, isReadOnly && !isSharedMemory, local.Type);
        SharedMemoryStorageType.Append(ref context, local.Type);
        context.Emitter.Writer.AppendIf(isReadOnly && isSharedMemory, " const");
        CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, isReadOnly && !isSharedMemory, local.Type);
        context.Emitter.Writer.Append("* ");
    }
}
