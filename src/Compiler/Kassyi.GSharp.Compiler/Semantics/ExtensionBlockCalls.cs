namespace Kassyi.GSharp.Compiler.Semantics;

using Microsoft.CodeAnalysis.Operations;

/// <summary>
/// Writes a call of a static member of an extension block as the call of the static method of the class around the
/// block that C# compiles the member to, so that the written call binds exactly that method.
/// </summary>
/// <remarks>
/// C# finds a block member through the namespace or the <c>using static</c> of the user's file, which a generated file
/// does not have, and the static call of the class also sees the class's own methods and the methods of its other
/// blocks. So the call is written with every parameter passed explicitly and exactly typed: each argument is cast to
/// its parameter's type (a typeless one too), an argument for an <c>in</c> parameter keeps <c>in</c>, and each omitted
/// optional parameter gets the value that C# used. <see cref="BindsToImplementation"/> checks the written call against
/// the compilation, so that a form that this cannot make exact is reported instead of silently calling another method.
/// </remarks>
internal static class ExtensionBlockCalls
{
    /// <summary>Whether <paramref name="node"/> calls a static member of an extension block (<c>int.Twice(x)</c>).</summary>
    public static bool IsBlockCall(InvocationExpressionSyntax node, SemanticModel semanticModel,
        [NotNullWhen(true)] out IMethodSymbol? method)
    {
        method = null;
        if (node.Expression is not MemberAccessExpressionSyntax ||
            semanticModel.GetSymbol(node) is not IMethodSymbol { IsStatic: true, ContainingType: { } block } called ||
            !ExtensionBlocks.IsExtensionBlock(block))
        {
            return false;
        }

        method = called;
        return true;
    }

    /// <summary>
    /// <c>global::&lt;class&gt;.&lt;name&gt;[&lt;type arguments&gt;](&lt;arguments&gt;)</c> for the call of
    /// <paramref name="method"/> written by <paramref name="node"/>.
    /// </summary>
    /// <param name="node">The call, a node that <paramref name="semanticModel"/> binds.</param>
    /// <param name="method">The member that the call binds to.</param>
    /// <param name="arguments">
    /// The arguments to write, in the order of <paramref name="node"/>'s: the written ones, or the ones that a rewriter
    /// made of them.
    /// </param>
    /// <param name="name">The name as the call wrote it (its identifier token is kept, escapes included).</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="arguments"/> are not as many as the arguments of <paramref name="node"/>: no caller changes the
    /// number, and the written call would pass them to other parameters.
    /// </exception>
    public static InvocationExpressionSyntax BuildCall(InvocationExpressionSyntax node, IMethodSymbol method,
        SeparatedSyntaxList<ArgumentSyntax> arguments, SimpleNameSyntax name, SemanticModel semanticModel) =>
        BuildCall(node, method, arguments, name, semanticModel, out _);

    // exact is false when an omitted default has no C# constant: the call then passes default(<type>) for it and binds
    // the member with a value that C# did not pass
    private static InvocationExpressionSyntax BuildCall(InvocationExpressionSyntax node, IMethodSymbol method,
        SeparatedSyntaxList<ArgumentSyntax> arguments, SimpleNameSyntax name, SemanticModel semanticModel,
        out bool exact)
    {
        if (arguments.Count != node.ArgumentList.Arguments.Count)
        {
            throw new InvalidOperationException(
                $"G#: internal error: the call of {MessageText.Name(method)} was rewritten from " +
                $"{node.ArgumentList.Arguments.Count} to {arguments.Count} arguments (please report this G# bug)");
        }

        var typeArguments = method.ContainingType.TypeArguments.AddRange(method.TypeArguments);
        if (typeArguments.IsEmpty)
        {
            name = name.WithoutTrivia();
        }
        else
        {
            var written = new List<TypeSyntax>(typeArguments.Length);
            typeArguments
                .AsStackEnumerable()
                .Select(static type => type.ToCsharpTypeSyntax())
                .AddTo(written);
            name = SyntaxFactory.GenericName(
                name.Identifier.WithoutTrivia(),
                SyntaxFactory.TypeArgumentList(SyntaxFactory.SeparatedList(written)));
        }

        return SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.ParseExpression(
                    ExtensionBlocks.GetHostType(method.ContainingType).GetFullyQualifiedCsharpName()),
                name),
            SyntaxFactory.ArgumentList(
                BindArguments(node.ArgumentList.Arguments, arguments, method, semanticModel, out exact))
        ).WithTriviaFrom(node);
    }

    /// <summary>
    /// A method group of a static member of an extension block (<c>int.Twice</c> as a delegate), written through the
    /// class around the block and cast to the delegate type that it converts to, which selects the member by its
    /// parameters; <see langword="null"/> for any other node.
    /// </summary>
    public static ExpressionSyntax? TryRewriteMethodGroup(MemberAccessExpressionSyntax node, SemanticModel semanticModel)
    {
        if (node.Parent is InvocationExpressionSyntax invocation && invocation.Expression == node ||
            semanticModel.GetSymbol(node) is not IMethodSymbol { IsStatic: true, ContainingType: { } block } method ||
            !ExtensionBlocks.IsExtensionBlock(block))
        {
            return null;
        }

        var typeArguments = block.TypeArguments.AddRange(method.TypeArguments);
        SimpleNameSyntax name = node.Name;
        if (!typeArguments.IsEmpty)
        {
            var written = new List<TypeSyntax>(typeArguments.Length);
            typeArguments
                .AsStackEnumerable()
                .Select(static type => type.ToCsharpTypeSyntax())
                .AddTo(written);
            name = SyntaxFactory.GenericName(
                node.Name.Identifier.WithoutTrivia(),
                SyntaxFactory.TypeArgumentList(SyntaxFactory.SeparatedList(written)));
        }
        else
        {
            name = name.WithoutTrivia();
        }

        ExpressionSyntax group = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.ParseExpression(ExtensionBlocks.GetHostType(block).GetFullyQualifiedCsharpName()),
            name);
        if (semanticModel.GetConvertedTypeSymbol(node) is { TypeKind: TypeKind.Delegate } delegateType)
        {
            // (<delegate type>)<group>
            group = SyntaxFactory.CastExpression(delegateType.ToCsharpTypeSyntax(), group);
        }

        return group.WithTriviaFrom(node);
    }

    /// <summary>
    /// Whether the call that <see cref="BuildCall"/> writes for <paramref name="node"/>, bound where the user wrote
    /// it, resolves to the method that C# compiles <paramref name="method"/> to. A form that cannot be written exactly
    /// (an <c>in</c> argument that is not a variable, a parameter default that has no constant) does not.
    /// </summary>
    public static bool BindsToImplementation(InvocationExpressionSyntax node, IMethodSymbol method,
        SemanticModel semanticModel)
    {
        var name = ((MemberAccessExpressionSyntax)node.Expression).Name;
        var call = BuildCall(node, method, node.ArgumentList.Arguments, name, semanticModel, out var exact);
        // The rewriter adds the caller-info arguments after the call is written: bind the call as it will stand
        call = call.AddArgumentListArguments(
            [.. ManagedCallForms.CreateCallerInfoArguments(method, node, semanticModel)]);
        var info = semanticModel.GetSpeculativeSymbolInfo(node.SpanStart, call, SpeculativeBindingOption.BindAsExpression);
        return exact && info.Symbol is IMethodSymbol bound &&
               SymbolEqualityComparer.Default.Equals(
                   bound.OriginalDefinition, ExtensionBlocks.GetImplementation(method).OriginalDefinition);
    }

    // Every parameter passed, each exactly typed. <written> are the arguments to write; <original> the call's own, which
    // the semantic model gives the types of
    private static SeparatedSyntaxList<ArgumentSyntax> BindArguments(SeparatedSyntaxList<ArgumentSyntax> original,
        SeparatedSyntaxList<ArgumentSyntax> written, IMethodSymbol method, SemanticModel semanticModel, out bool exact)
    {
        exact = true;
        // A node of <written> may not be replaced inside the list after the first replacement (it is no longer in it), so
        // the arguments are collected in a list of their own
        var result = new List<ArgumentSyntax>(written.Count + method.Parameters.Length);
        var matched = new bool[method.Parameters.Length];
        for (var i = 0; i < written.Count; i++)
        {
            var parameter = method.FindParameter(original, i);
            if (parameter is null)
            {
                result.Add(written[i]);
                continue;
            }

            matched[parameter.Ordinal] = true;
            result.Add(BindArgument(written[i], original[i].Expression, parameter, semanticModel));
        }

        foreach (var parameter in method.Parameters)
        {
            if (matched[parameter.Ordinal] || !parameter.IsOptional || IsCallerInfo(parameter))
            {
                continue;
            }

            // <name>: <value>, whatever the call wrote: an omitted caller-info parameter (the rewriter adds its value by name
            // later) or a parameter that comes before one makes the position of a bare value another parameter
            exact &= TryCreateDefaultValue(parameter, out var value);
            result.Add(SyntaxFactory.Argument(value)
                .WithNameColon(SyntaxFactory.NameColon(parameter.Name.ToCSharpIdentifier())));
        }

        return SyntaxFactory.SeparatedList(result);
    }

    // (<parameter type>)(<argument>) unless the argument already has the parameter's type; an explicit ref, out or in is
    // kept; an argument for an in parameter that is a variable of the type gets in
    private static ArgumentSyntax BindArgument(ArgumentSyntax argument, ExpressionSyntax original,
        IParameterSymbol parameter, SemanticModel semanticModel)
    {
        if (parameter.RefKind == RefKind.Out && argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
        {
            return TypeOutVariable(argument, original, parameter, semanticModel);
        }

        if (parameter.IsParams || !argument.RefKindKeyword.IsKind(SyntaxKind.None))
        {
            return argument;
        }

        var type = semanticModel.GetTypeSymbol(original);
        var sameType = type is not null && type.IsEqualTo(parameter.Type);
        if (parameter.RefKind is RefKind.In or RefKind.RefReadOnlyParameter)
        {
            return sameType && semanticModel.GetSafeOperation(original).IsVariable()
                ? argument.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword))
                : sameType ? argument : Cast(argument, parameter);
        }

        if (parameter.RefKind != RefKind.None)
        {
            return argument;
        }

        return sameType ? argument : Cast(argument, parameter);
    }

    // out var x and out _ declare the type of the parameter that C# found, which another overload of the class need not
    // share: out <parameter type> x, out <parameter type> _. An explicit type, a variable and a discard that is a variable
    // named _ are already exact
    private static ArgumentSyntax TypeOutVariable(ArgumentSyntax argument, ExpressionSyntax original,
        IParameterSymbol parameter, SemanticModel semanticModel)
    {
        var type = parameter.Type.ToCsharpTypeSyntax();
        return argument.Expression switch
        {
            DeclarationExpressionSyntax { Type.IsVar: true } declaration =>
                argument.WithExpression(declaration.WithType(type.WithTriviaFrom(declaration.Type))),
            IdentifierNameSyntax { Identifier.ValueText: "_" } discard
                when semanticModel.GetSafeOperation(original) is IDiscardOperation =>
                argument.WithExpression(SyntaxFactory.DeclarationExpression(type, SyntaxFactory.DiscardDesignation())
                    .WithTriviaFrom(discard)),
            _ => argument
        };
    }

    private static ArgumentSyntax Cast(ArgumentSyntax argument, IParameterSymbol parameter) =>
        argument.WithExpression(SyntaxFactory.CastExpression(
            parameter.Type.ToCsharpTypeSyntax(),
            SyntaxFactory.ParenthesizedExpression(argument.Expression.WithoutTrivia())));

    private static bool IsCallerInfo(IParameterSymbol parameter) =>
        parameter.GetAttributes()
            .AsStackEnumerable()
            .Any(static a => a.AttributeClass is { Name: "CallerFilePathAttribute" or "CallerLineNumberAttribute"
                or "CallerMemberNameAttribute" or "CallerArgumentExpressionAttribute" });

    // The value that C# passes for an omitted optional parameter: (<type>)(<constant>), where the constant is the exact C#
    // literal of the value; default(<type>) when it has none or is null; Missing.Value for an [Optional] object. False
    // (and default(<type>)) where C# passes something that has no constant: the wrapper of an [IUnknownConstant] or an
    // [IDispatchConstant] parameter, or a value that no writer takes
    private static bool TryCreateDefaultValue(IParameterSymbol parameter, out ExpressionSyntax value)
    {
        var type = parameter.Type.ToCsharpTypeSyntax();
        value = SyntaxFactory.DefaultExpression(type);
        if (HasWrapperConstant(parameter))
        {
            return false;
        }

        if (!parameter.HasExplicitDefaultValue)
        {
            if (parameter.Type.SpecialType == SpecialType.System_Object)
            {
                value = SyntaxFactory.ParseExpression("global::System.Reflection.Missing.Value");
            }

            return true;
        }

        var text = parameter.ExplicitDefaultValue switch
        {
            null => null,
            // [DecimalConstant] and [DateTimeConstant] are the constants that a decimal and a DateTime parameter have
            decimal number => number.ToString(CultureInfo.InvariantCulture) + "m",
            DateTime moment => "new global::System.DateTime(" + moment.Ticks.ToString(CultureInfo.InvariantCulture) + "L)",
            string characters => SymbolDisplay.FormatLiteral(characters, quote: true),
            var constant when Backends.Cpp.ConstexprLiteral.TryFormatConstant(parameter.Type, constant, out var literal) =>
                literal.CSharp,
            _ => string.Empty
        };
        if (text is null)
        {
            // A default of null is default(<type>), exactly
            return true;
        }

        if (text.Length == 0)
        {
            return false;
        }

        value = SyntaxFactory.CastExpression(type, SyntaxFactory.ParenthesizedExpression(SyntaxFactory.ParseExpression(text)));
        return true;
    }

    private static bool HasWrapperConstant(IParameterSymbol parameter) =>
        parameter.GetAttributes()
            .AsStackEnumerable()
            .Any(static a => a.AttributeClass is { Name: "IUnknownConstantAttribute" or "IDispatchConstantAttribute" });
}
