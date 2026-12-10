namespace Kassyi.GSharp.Compiler.Transpiler.Rules.DeclarationRules;

/// <summary>
/// Transpiles C# variable declaration syntax nodes into target dialect variable definitions,
/// supporting type inference (<c>auto</c>), pointer declarations, stack allocations, and multiple declarators.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and safe for concurrent execution across threads.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class VariableDeclarationTranspilerRule : SyntaxNodeTranspilerRuleBase<VariableDeclarationSyntax>
{
    // How many var locals HoldsReadOnlyArray follows back to the array they were initialized from
    private const int MaxReadOnlyLocalChain = 8;

    private readonly struct VariableMapping(
        ITypeSymbol? typeSymbol,
        bool isVar,
        bool isPointer,
        bool shouldSplit)
    {
        public ITypeSymbol? TypeSymbol { get; } = typeSymbol;
        public bool IsVar { get; } = isVar;
        public bool IsPointer { get; } = isPointer;
        public bool ShouldSplit { get; } = shouldSplit;
    }

    /// <inheritdoc />
    public override void Transpile(VariableDeclarationSyntax node, ref TranspileContext context)
    {
        var typeSymbol = GetDeclaredType(node.Type, ref context);
        ValidateAndTrackVariableType(typeSymbol, node.Type, ref context);

        var mapping = AnalyzeVariableMapping(node, typeSymbol);

        if (mapping.ShouldSplit)
        {
            TranspileSplitVariableDeclarations(node.Variables, mapping.TypeSymbol, mapping.IsVar, ref context);
        }
        else
        {
            TranspileCombinedVariableDeclarations(node.Variables, mapping.TypeSymbol, mapping.IsVar, mapping.IsPointer,
                ref context);
        }
    }

    /// <summary>
    /// Writes <c>&lt;type&gt; &lt;name&gt; = &lt;initializer&gt;</c> for one declarator of a <c>using</c> on the CPU,
    /// which declares its resources one at a time so that a failure of a later initializer disposes the earlier ones
    /// (<see cref="UsingCpuEmitter"/>).
    /// </summary>
    internal static void WriteUsingResource(VariableDeclarationSyntax declaration, VariableDeclaratorSyntax variable,
        ref TranspileContext context)
    {
        var typeSymbol = GetDeclaredType(declaration.Type, ref context);
        if (variable == declaration.Variables[0])
        {
            ValidateAndTrackVariableType(typeSymbol, declaration.Type, ref context);
        }

        WriteDeclaredType(variable, typeSymbol, declaration.Type.IsVar, ref context);
        context.Emitter.Writer.Append(' ');
        CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
        DeclarationTranspilerHelper.WriteDeclaratorInitializer(variable, ref context);
    }

    /// <summary>
    /// The type of the locals that a declaration of type <paramref name="type"/> declares. A predefined type names its
    /// keyword's type without a lookup: one that a lowering pass wrote (the locals of a <c>Gpu.GridStrideLoop</c>
    /// expansion in the body of a CPU stack form) carries the original span of the statement it came from, whose type
    /// is another one.
    /// </summary>
    internal static ITypeSymbol? GetDeclaredType(TypeSyntax type, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        return type is PredefinedTypeSyntax predefined &&
               HoistedFieldTypeResolver.TryGetSpecialType(predefined.Keyword.Kind()) is { } specialType
            ? model.Compilation.GetSpecialType(specialType)
            : model.GetTypeSymbol(type);
    }

    private static VariableMapping AnalyzeVariableMapping(VariableDeclarationSyntax node, ITypeSymbol? typeSymbol)
    {
        var isVar = node.Type.IsVar;
        var isPointer = typeSymbol?.TypeKind == TypeKind.Pointer;
        var shouldSplit = node.Parent is LocalDeclarationStatementSyntax or FixedStatementSyntax;

        return new VariableMapping(typeSymbol, isVar, isPointer, shouldSplit);
    }

    private static void ValidateAndTrackVariableType(ITypeSymbol? typeSymbol, TypeSyntax typeSyntax,
        ref TranspileContext context)
    {
        if (GpuCodeConstraints.IsString(typeSymbol))
        {
            context.Reporter.Fail(GSharpDiagnostics.StringNotSupported, typeSyntax);
        }

        if (GpuCodeConstraints.IsFunctionPointer(typeSymbol))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, typeSyntax, typeSyntax.Kind().ToString());
        }

        StructOrdering.RegisterUsedStructIfApplicable(typeSymbol, ref context);
    }

    private static void TranspileSplitVariableDeclarations(SeparatedSyntaxList<VariableDeclaratorSyntax> variables,
        ITypeSymbol? typeSymbol, bool isVar, ref TranspileContext context)
    {
        var hasEmittedAny = false;
        foreach (var v in variables)
        {
            // A const local writes nothing: every reference is its value (IdentifierNameTranspiler)
            if (IsConst(v))
            {
                continue;
            }

            if (TryTranspileIteratorLocal(v, typeSymbol, ref hasEmittedAny, ref context))
            {
                continue;
            }

            if (RefLocals.TryWriteDeclaration(v, ref hasEmittedAny, ref context))
            {
                continue;
            }

            // A local that another switch section uses or jumps into is declared in a block around the switch
            // (SwitchSectionLocals); a struct with a C++ constructor that a goto jumps past is declared at the start
            // of its C++ scope (JumpedOverDeclarations)
            var declaredAhead =
                SwitchSectionLocals.IsDeclaredBeforeSwitch(v, context.Query.SemanticModel) ||
                JumpedOverDeclarations.IsDeclaredAtScopeStart(v, context.Query.SemanticModel);
            if (declaredAhead && v.Initializer == null)
            {
                continue;
            }

            if (hasEmittedAny)
            {
                context.Emitter.Writer.AppendLine(";");
            }

            hasEmittedAny = true;
            if (declaredAhead)
            {
                WriteDeclaredAheadAssignment(v, ref context);
                continue;
            }

            if (!TryTranspileStackArrayDeclaration(v, typeSymbol, ref context))
            {
                WriteSplitDeclarator(v, typeSymbol, isVar, ref context);
            }
        }
    }

    // <name> = <initializer>: the local was declared ahead of its statement
    private static void WriteDeclaredAheadAssignment(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
        DeclarationTranspilerHelper.WriteDeclaratorInitializer(variable, ref context);
    }

    // <type> <name> = <initializer>, or <type> <name>; <name> = <initializer> for a local that a goto jumps over; a
    // fixed declarator that pins through GetPinnableReference writes the copy of its receiver first, then the call
    private static void WriteSplitDeclarator(VariableDeclaratorSyntax variable, ITypeSymbol? typeSymbol, bool isVar,
        ref TranspileContext context)
    {
        var pin = PinnableReferenceMethod.Plan(variable, typeSymbol, context.Query.SemanticModel);
        if (pin is { } plan)
        {
            PinnableReferenceMethod.WriteSpill(variable, in plan, ref context);
        }

        // A split declaration has no initializer to deduce auto from, so it names the type: for a var temporary that a
        // lowering pass wrote (the result of Warp.ActiveMask() in the stack body), whose var names no type, the type of
        // its initializer (JumpedOverDeclarations.GetLocalType)
        var splitType = typeSymbol ??
                        (variable.Parent is VariableDeclarationSyntax declaration
                            ? JumpedOverDeclarations.GetLocalType(declaration, variable, context.Query.SemanticModel)
                            : null);
        var splitInitialization = context.Query.SemanticModel.GetOriginalNode(variable) is not ParameterSyntax &&
                                  IsJumpedOverInitialization(variable, splitType);
        WriteDeclaredType(variable, splitInitialization ? splitType : typeSymbol, isVar && !splitInitialization,
            ref context);
        context.Emitter.Writer.Append(' ');
        CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
        if (splitInitialization)
        {
            // <type> <name>;
            // <name> = <initializer>
            context.Emitter.Writer.AppendLine(";");
            CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
        }

        if (pin is { } pinned)
        {
            PinnableReferenceMethod.WriteInitializer(variable, in pinned, ref context);
        }
        else if (FixedString.Plan(variable, context.Query.SemanticModel) is { } fixedString)
        {
            FixedString.WriteInitializer(in fixedString, ref context);
        }
        else
        {
            DeclarationTranspilerHelper.WriteDeclaratorInitializer(variable, ref context);
        }
    }

    // An iterator local is inlined where it is enumerated: it declares only the locals that back the arguments of its
    // source call, and nothing for an iterator of another assembly. Returns false for any other local.
    private static bool TryTranspileIteratorLocal(VariableDeclaratorSyntax variable, ITypeSymbol? typeSymbol,
        ref bool hasEmittedAny, ref TranspileContext context)
    {
        if (typeSymbol == null ||
            !IteratorTypeResolver.IsGenericIEnumerable(typeSymbol, out _) ||
            variable.Initializer == null)
        {
            return false;
        }

        if (IteratorTypeResolver.TryResolveIteratorSource(
                variable.Initializer.Value,
                context.Query.SemanticModel,
                out var sourceInvocation,
                out var iteratorMethod))
        {
            TranspileIteratorArgumentBackingLocals(variable, iteratorMethod, sourceInvocation, ref hasEmittedAny,
                ref context);
            return true;
        }

        return IteratorTypeResolver.TryResolveExternalIteratorSource(
            variable.Initializer.Value,
            context.Query.SemanticModel,
            out _);
    }

    // auto, the declaration of the parameter that a lowered local stands for, or the type
    private static void WriteDeclaredType(VariableDeclaratorSyntax variable, ITypeSymbol? typeSymbol, bool isVar,
        ref TranspileContext context)
    {
        if (isVar)
        {
            context.Emitter.Writer.Append("auto");
        }
        else if (typeSymbol != null &&
                 context.Query.SemanticModel.GetOriginalNode(variable) is ParameterSyntax paramSyntax)
        {
            var paramSymbol = context.Query.SemanticModel.GetDeclaredSymbol<IParameterSymbol>(variable);
            MethodSignatureTranspiler.WriteParameterDeclaration(paramSyntax, typeSymbol, paramSymbol, ref context);
        }
        else
        {
            if (PinsReadOnlyArray(variable, ref context))
            {
                context.Emitter.Writer.Append("const ");
            }

            context.Emitter.Dialect.AppendType(ref context, typeSymbol);
        }
    }

    // fixed (T* p = a) or fixed (T* p = &a[i]) where a holds a [GpuReadOnly] array: the device holds a as a GSharpArray
    // of const elements, so the pointer points at const T (C# forbids nothing here, and a write through the pointer is
    // already a write to a read-only array)
    private static bool PinsReadOnlyArray(VariableDeclaratorSyntax variable, ref TranspileContext context)
    {
        if (variable.Parent?.Parent is not FixedStatementSyntax || variable.Initializer is not { } initializer)
        {
            return false;
        }

        var pinned = initializer.Value is PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.AddressOfExpression,
            Operand: ElementAccessExpressionSyntax element
        }
            ? element.Expression
            : initializer.Value;
        return HoldsReadOnlyArray(pinned, ref context);
    }

    // Whether the device holds the array of expression as a GSharpArray of const elements: a [GpuReadOnly] parameter,
    // field or property, or a var local initialized from one (auto keeps the const elements)
    private static bool HoldsReadOnlyArray(ExpressionSyntax expression, ref TranspileContext context)
    {
        for (var depth = 0; depth < MaxReadOnlyLocalChain; depth++)
        {
            switch (context.Query.SemanticModel.GetSymbol(expression))
            {
                case (IParameterSymbol or IFieldSymbol or IPropertySymbol) and var symbol:
                    return symbol.HasAttribute(KnownAttributes.GpuReadOnly);
                case ILocalSymbol local when local.DeclaringSyntaxReferences.Length == 1 &&
                                             local.DeclaringSyntaxReferences[0].GetSyntax() is VariableDeclaratorSyntax
                                             {
                                                 Parent: VariableDeclarationSyntax { Type.IsVar: true },
                                                 Initializer.Value: var value
                                             }:
                    expression = value;
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    private static bool IsConst(VariableDeclaratorSyntax declarator) =>
        declarator.Parent?.Parent is LocalDeclarationStatementSyntax { IsConst: true };

    // [WHY] A goto may jump past this initialized declaration (GotoJumpAnalysis); C++ forbids that jump, so the
    // declaration and the initialization become two statements. Only a type that C++ can declare without an initializer
    // and assign later is split: a primitive, an enum, a pointer or a struct that is not a ref struct (a struct with a
    // C++ default constructor is declared at the start of its list instead, JumpedOverDeclarations). A const local is
    // not declared in C++ at all (its references are its value), so it never gets here. A ref local, a using
    // declaration and a ref struct local (a Span that is not a stackalloc, which TryWriteFixedSizeArray handles) keep
    // their form: a goto past them stays ill-formed C++.
    private static bool IsJumpedOverInitialization(VariableDeclaratorSyntax declarator, ITypeSymbol? typeSymbol) =>
        declarator.Initializer != null &&
        IsAssignableAfterDeclaration(typeSymbol) &&
        IsJumpedOver(declarator);

    // Whether the declarator is in a plain local declaration or the pointer of a fixed statement (not ref, not using)
    // that a goto may jump past
    private static bool IsJumpedOver(VariableDeclaratorSyntax declarator) =>
        declarator.Parent is VariableDeclarationSyntax
        {
            Type: not RefTypeSyntax,
            Parent: (LocalDeclarationStatementSyntax { UsingKeyword.RawKind: (int)SyntaxKind.None } or
                FixedStatementSyntax) and StatementSyntax statement
        } &&
        GotoJumpAnalysis.MayBeJumpedOver(statement);

    private static bool IsAssignableAfterDeclaration(ITypeSymbol? typeSymbol) => typeSymbol switch
    {
        null or { TypeKind: TypeKind.Error } => false,
        IPointerTypeSymbol => true,
        { TypeKind: TypeKind.Enum } => true,
        { IsRefLikeType: true } => false,
        { TypeKind: TypeKind.Struct } structType when structType.IsSharedMemoryType() ||
                                                        structType.IsWmmaFragmentType() ||
                                                        structType.IsWmmaMarkerType() => false,
        { TypeKind: TypeKind.Struct } => true,
        _ => false
    };

    private static void TranspileIteratorArgumentBackingLocals(
        VariableDeclaratorSyntax declarator,
        IMethodSymbol iteratorMethod,
        InvocationExpressionSyntax sourceInvocation,
        ref bool hasEmittedAny,
        ref TranspileContext context)
    {
        if (!IteratorInliner.TryGetInlinableSyntax(
                iteratorMethod,
                context.Query.SemanticModel.Compilation,
                out var iteratorDecl))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, declarator, IteratorInliner.IteratorWithoutBody);
            return;
        }

        if (iteratorMethod.Parameters.Length == 0)
        {
            return;
        }

        var localCppName = CppNameResolver.Resolve(declarator, context.Query.SemanticModel, context.Emitter.Dialect).ToString();
        var annotatedParamList = LoweringAnnotations.AnnotateOriginalSpans(
            iteratorDecl.ParameterList,
            context.Query.SemanticModel.Compilation);

        // [WHY] Two loops: the arguments in the order they are written, which is the C# order of evaluation also for named
        // arguments, then the defaults of the parameters left out. One loop over the parameters would change the order.
        var provided = EmitProvidedArguments(localCppName, iteratorMethod.Parameters, annotatedParamList,
            sourceInvocation.ArgumentList.Arguments, ref hasEmittedAny, ref context);
        EmitDefaultArguments(localCppName, iteratorMethod.Parameters, annotatedParamList, sourceInvocation, provided,
            ref hasEmittedAny, ref context);
    }

    // The backing local of each written argument; returns which parameters received one
    private static bool[] EmitProvidedArguments(string localCppName, ImmutableArray<IParameterSymbol> parameters,
        ParameterListSyntax annotatedParamList, SeparatedSyntaxList<ArgumentSyntax> arguments, ref bool hasEmittedAny,
        ref TranspileContext context)
    {
        var provided = new bool[parameters.Length];
        for (var lexIdx = 0; lexIdx < arguments.Count; lexIdx++)
        {
            var arg = arguments[lexIdx];
            var paramIdx = arg.NameColon is { } nameColon
                ? parameters
                    .AsStackEnumerable()
                    .IndexOf(nameColon.Name.Identifier.ValueText, static (p, name) => p.Name == name)
                : lexIdx;
            if ((uint)paramIdx >= (uint)parameters.Length)
            {
                continue;
            }

            provided[paramIdx] = true;
            EmitBackingArgumentLocal(
                localCppName,
                paramIdx,
                parameters[paramIdx],
                annotatedParamList,
                arg.Expression,
                ref hasEmittedAny,
                ref context);
        }

        return provided;
    }

    // The backing local of each parameter left out, with the call site's value of a caller-info parameter or its
    // default value
    private static void EmitDefaultArguments(string localCppName, ImmutableArray<IParameterSymbol> parameters,
        ParameterListSyntax annotatedParamList, InvocationExpressionSyntax call, bool[] provided,
        ref bool hasEmittedAny, ref TranspileContext context)
    {
        for (var paramIdx = 0; paramIdx < parameters.Length; paramIdx++)
        {
            if (provided[paramIdx])
            {
                continue;
            }

            var paramSyntax = paramIdx < annotatedParamList.Parameters.Count
                ? annotatedParamList.Parameters[paramIdx]
                : null;
            var defaultExpr = IteratorInliner.GetDefaultArgumentExpression(parameters[paramIdx], paramSyntax, call,
                context.Query.SemanticModel);
            EmitBackingArgumentLocal(
                localCppName,
                paramIdx,
                parameters[paramIdx],
                annotatedParamList,
                defaultExpr,
                ref hasEmittedAny,
                ref context);
        }
    }

    private static void EmitBackingArgumentLocal(
        string localCppName,
        int paramIdx,
        IParameterSymbol paramSymbol,
        ParameterListSyntax annotatedParamList,
        ExpressionSyntax valueExpression,
        ref bool hasEmittedAny,
        ref TranspileContext context)
    {
        if (hasEmittedAny)
        {
            context.Emitter.Writer.AppendLine(";");
        }

        var paramType = paramSymbol.Type;
        StructOrdering.RegisterUsedStructIfApplicable(paramType, ref context);

        if (paramIdx < annotatedParamList.Parameters.Count)
        {
            MethodSignatureTranspiler.WriteParameterDeclaration(
                annotatedParamList.Parameters[paramIdx],
                paramType,
                paramSymbol,
                ref context);
        }
        else
        {
            context.Emitter.Dialect.AppendType(ref context, paramType);
        }

        context.Emitter.Writer.Append($" {localCppName}_arg_{paramIdx} = ");
        context.Visitor.Visit(valueExpression);
        hasEmittedAny = true;
    }

    private static bool TryTranspileStackArrayDeclaration(VariableDeclaratorSyntax variable, ITypeSymbol? typeSymbol,
        ref TranspileContext context)
    {
        if (typeSymbol is IPointerTypeSymbol pointerType &&
            variable.Initializer?.Value is { } pointerValue &&
            ResumeLocals.ContainsStackAlloc(pointerValue))
        {
            WriteStackAllocPointer(variable, pointerType, pointerValue, ref context);
            return true;
        }

        if (variable.Initializer == null ||
            !InitializationSyntaxExtractor.TryGetArrayElementType(typeSymbol, out var elemType, out var isConst) ||
            elemType == null)
        {
            return false;
        }

        if (GpuCodeConstraints.GetStackArrayShapeProblem(variable.Initializer.Value, typeSymbol,
                context.Query.SemanticModel) is { } problem)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, variable.Initializer.Value, problem);
            return true;
        }

        if (!InitializationSyntaxExtractor.TryGetArrayInitialization(variable.Initializer.Value, out var count,
                out var sizeExpr, out var initializerNode))
        {
            return false;
        }

        // An empty span (stackalloc T[0], []) has no storage, as in Roslyn (LocalRewriter_StackAlloc), and C++ has no
        // array of length zero: GSharpArray<T> name{}. An empty array is GSH0003 (GetStackArrayShapeProblem)
        if (count == 0 ||
            (sizeExpr != null &&
             context.Query.SemanticModel.GetSafeConstantValue(sizeExpr) is { HasValue: true, Value: 0 }))
        {
            context.Emitter.Dialect.AppendType(ref context, typeSymbol);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
            context.Emitter.Writer.Append("{}");
            return true;
        }

        if (initializerNode != null && count.HasValue)
        {
            WriteArrayWithInitializer(variable, elemType, isConst, count.Value, initializerNode, ref context);
            return true;
        }

        return TryWriteFixedSizeArray(variable, variable.Initializer.Value, elemType, isConst, sizeExpr, ref context);
    }

    // int* p = stackalloc int[4];            ->  int __gsharp_stack_p[4]; int* p = __gsharp_stack_p;
    // int* p = stackalloc int[] { 1, 2 };    ->  int __gsharp_stack_p[2]={1,2}; int* p = __gsharp_stack_p;
    // int* p = stackalloc int[0];            ->  int* p = nullptr;  (a zero-length array is ill-formed in C++)
    // [WHY] The array has a name of its own, so that the pointer can be incremented and assigned as in C#. A size that
    // is not a constant, or a stackalloc inside another expression (a cast), is a dynamic array size.
    private static void WriteStackAllocPointer(VariableDeclaratorSyntax variable, IPointerTypeSymbol pointerType,
        ExpressionSyntax value, ref TranspileContext context)
    {
        if (!ResumeLocals.TryGetStackAllocLength(value, context.Query.SemanticModel, out var length, out var unsupported))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, unsupported ?? value, GpuCodeConstraints.DynamicArraySize);
            return;
        }

        var name = CppNameResolver.Resolve(variable, context.Query.SemanticModel, context.Emitter.Dialect).ToString();
        InitializationSyntaxExtractor.TryGetArrayInitialization(value, out _, out _, out var elements);
        // As any other stack array (#748): zeroed unless [SkipLocalsInit] applies
        ResumeLocalEmitter.WriteStackAllocPointer(name, pointerType, length, elements,
            zeroed: context.Query.SemanticModel.AreLocalsZeroedAt(value), bind: true, ref context);
    }

    private static void WriteArrayDeclarationHeader(ITypeSymbol elemType, VariableDeclaratorSyntax variable,
        bool isConst, ref TranspileContext context)
    {
        if (isConst)
        {
            context.Emitter.Writer.Append("const ");
        }

        context.Emitter.Dialect.AppendType(ref context, elemType);
        context.Emitter.Writer.Append(' ');
        CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
    }

    private static void WriteArrayWithInitializer(VariableDeclaratorSyntax variable, ITypeSymbol elemType, bool isConst,
        int count, SyntaxNode initializerNode, ref TranspileContext context)
    {
        WriteArrayDeclarationHeader(elemType, variable, isConst, ref context);
        using (context.Emitter.Writer.Brackets())
        {
            context.Emitter.Writer.Append(count);
        }

        context.Emitter.Writer.Append("=");
        context.Visitor.Visit(initializerNode);
    }

    // Span<int> s = stackalloc int[4];          ->  int s[4]{};
    // the same under [SkipLocalsInit]            ->  int s[4];
    // ReadOnlySpan<int> r = stackalloc int[4];  ->  const int r[4]{};  (a const array needs an initializer)
    // int[] a = new int[4];                     ->  int a[4]{};        (a C# array is zeroed whatever the attribute says)
    private static bool TryWriteFixedSizeArray(VariableDeclaratorSyntax variable, ExpressionSyntax creation,
        ITypeSymbol elemType, bool isConst, ExpressionSyntax? sizeExpr, ref TranspileContext context)
    {
        if (sizeExpr == null)
        {
            return false;
        }

        if (!GpuCodeConstraints.IsConstantArraySize(sizeExpr, context.Query.SemanticModel))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, sizeExpr, GpuCodeConstraints.DynamicArraySize);
            return true;
        }

        // [WHY] A zero-length array is ill-formed in C++ (MSVC C2466, nvcc): the local is an empty span instead
        if (context.Query.SemanticModel.GetSafeConstantValue(sizeExpr) is { HasValue: true, Value: 0 } &&
            context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(variable) is { } local)
        {
            context.Emitter.Dialect.AppendType(ref context, local.Type);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
            context.Emitter.Writer.Append("{}");
            return true;
        }

        WriteArrayDeclarationHeader(elemType, variable, isConst, ref context);
        using (context.Emitter.Writer.Brackets())
        {
            // [WHY] The value, not the expression: a const local is an ordinary C++ variable, which is no array size
            if (context.Query.SemanticModel.GetSafeConstantValue(sizeExpr) is { HasValue: true, Value: int size })
            {
                context.Emitter.Writer.Append(size);
            }
            else
            {
                context.Visitor.Visit(sizeExpr);
            }
        }

        var zeroed = creation is not StackAllocArrayCreationExpressionSyntax ||
                     isConst ||
                     context.Query.SemanticModel.AreLocalsZeroedAt(creation);
        if (zeroed && !isConst && IsJumpedOver(variable))
        {
            // [WHY] A goto may jump past the declaration, and C++ forbids jumping past its {} initialization. The zero
            // fill becomes a statement at the same place, so the array is zeroed again whenever control passes there,
            // as in C#. A const array (ReadOnlySpan<T> = stackalloc) needs its initializer and keeps its form.
            // <type> <name>[<size>];
            // memset(<name>, 0, sizeof(<name>))
            context.Emitter.Writer.AppendLine(";");
            context.Emitter.Writer.Append("memset");
            using (context.Emitter.Writer.Parentheses())
            {
                CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
                context.Emitter.Writer.Append(",0,sizeof");
                using (context.Emitter.Writer.Parentheses())
                {
                    CppNameResolver.AppendDeclaredName(variable, variable.Identifier, ref context);
                }
            }

            return true;
        }

        context.Emitter.Writer.AppendIf(zeroed, "{}");
        return true;
    }

    private static void TranspileCombinedVariableDeclarations(SeparatedSyntaxList<VariableDeclaratorSyntax> variables,
        ITypeSymbol? typeSymbol, bool isVar, bool isPointer, ref TranspileContext context) =>
        DeclarationTranspilerHelper.TranspileCombinedDeclarations(variables, typeSymbol, isVar, isPointer, ref context);
}
