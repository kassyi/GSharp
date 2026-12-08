namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// How a kernel takes a <c>ref</c> or <c>out</c> parameter of an array-like type (<c>T[]</c>, a span, a memory, a
/// segment, an <c>ImmutableArray&lt;T&gt;</c>, or a <c>Nullable</c> of one): a <c>ref</c> parameter that the kernel
/// never assigns, and through which it cannot see an assignment to another parameter, is passed as a value, as a
/// parameter without <c>ref</c> is; an <c>out</c> parameter, or a <c>ref</c> one that the kernel may assign or that may
/// be the caller's variable of another assigned parameter, is passed as the address of a slot that the launcher reads
/// back and resolves to one of the launch's arrays, as C# would have assigned it.
/// </summary>
/// <remarks>
/// The device signature, the launchers of both dialects and the parameter space check read this one decision, so they
/// cannot disagree on whether the kernel takes a value or a pointer. It reads only the syntax of the kernel's
/// declaration, by name, so that every caller (with or without a compilation, before or after lowering) gets the same
/// answer. A lambda or local function whose own parameter has the name hides the kernel's parameter in its body; a local
/// of the same name declared in one still counts as the parameter, which only passes a value that is never assigned
/// through a slot as well.
/// </remarks>
internal static class ArrayReferenceParameters
{
    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> or <c>out</c> parameter of a kernel that goes
    /// through a slot: an <c>out</c> parameter; a <c>ref</c> one that the kernel's body writes (an assignment, also in a
    /// deconstruction, a <c>ref</c> or <c>out</c> argument, or a <c>ref</c> taken of it, in lambdas and local functions
    /// as well); or a <c>ref</c> one beside such a parameter of the same type, for which the caller may pass the same
    /// variable.
    /// </summary>
    public static bool IsWritten(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) &&
        (parameter.RefKind == RefKind.Out || BodyWrites(parameter) || MaySeeAnotherAssignment(parameter) ||
         MayBeStructField(parameter));

    /// <summary>
    /// Whether <paramref name="parameter"/> is an array-like <c>ref</c> parameter of a kernel that the device takes as a
    /// value: the kernel never assigns it, and no assigned parameter may be the same variable.
    /// </summary>
    public static bool IsPassedByValue(IParameterSymbol parameter) =>
        IsKernelArrayReference(parameter) && parameter.RefKind == RefKind.Ref && !BodyWrites(parameter) &&
        !MaySeeAnotherAssignment(parameter) && !MayBeStructField(parameter);

    /// <summary>
    /// The fields of the <c>ref</c> struct parameters of the kernel that the caller may pass for
    /// <paramref name="parameter"/>, a <c>ref</c> or <c>out</c> <c>T[]</c> parameter (<c>Launch(ref s, ref s.Items)</c>,
    /// <c>Launch(ref s, out s.Items)</c>): each
    /// struct parameter's ordinal and the path of the field (<see cref="ArrayFieldPaths"/>).
    /// </summary>
    public static ImmutableArray<(int Ordinal, string Path)> GetStructFields(IParameterSymbol parameter)
    {
        if (parameter is not
            {
                RefKind: RefKind.Ref or RefKind.Out, Type: IArrayTypeSymbol, ContainingSymbol: IMethodSymbol method
            } ||
            !method.HasAttribute(KnownAttributes.GpuKernel))
        {
            return [];
        }

        var fields = ImmutableArray.CreateBuilder<(int Ordinal, string Path)>();
        foreach (var other in method.Parameters)
        {
            if (other.RefKind != RefKind.Ref || other.Ordinal == parameter.Ordinal)
            {
                continue;
            }

            // A field the kernel never writes shows the parameter's own value, so only one the body may write (the
            // field, a struct field on its path, the struct, a ref to one of them, or a method of one of them) needs
            // the field as the parameter's slot; a parameter that may see another parameter's assignment keeps it too,
            // since that parameter may be the field as well
            var readOnly = parameter.RefKind == RefKind.Ref && !BodyWrites(parameter) &&
                !MaySeeAnotherAssignment(parameter);
            foreach (var path in ArrayFieldPaths.Find(other.Type, parameter.Type, method.ContainingAssembly))
            {
                if (!readOnly || BodyWritesInto(other, path))
                {
                    fields.Add((other.Ordinal, path));
                }
            }
        }

        return fields.ToImmutable();
    }

    // [WHY] C# lets a caller pass a field of a ref struct argument for a ref array parameter beside it, and an assignment
    // through either is then what the other reads; only a slot that is the field in the struct's own copy shows it
    private static bool MayBeStructField(IParameterSymbol parameter) => GetStructFields(parameter).Length > 0;

    private static bool IsKernelArrayReference(IParameterSymbol parameter) =>
        parameter is { RefKind: RefKind.Ref or RefKind.Out, ContainingSymbol: IMethodSymbol method } &&
        method.HasAttribute(KnownAttributes.GpuKernel) &&
        (parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type).IsArrayLikeType();

    // [WHY] C# lets a caller pass one variable for two ref / out parameters of one type, and an assignment through one
    // is then what the other reads; only a slot shared by both (the launchers compare the two references) shows it, so
    // a parameter that may see such an assignment goes through a slot even when the kernel only reads it
    private static bool MaySeeAnotherAssignment(IParameterSymbol parameter) =>
        parameter.RefKind == RefKind.Ref && parameter.ContainingSymbol is IMethodSymbol method &&
        method.Parameters
            .AsStackEnumerable()
            .Any(parameter, static (other, p) => other.Ordinal != p.Ordinal &&
                other.RefKind is RefKind.Ref or RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(other.Type, p.Type) &&
                (other.RefKind == RefKind.Out || BodyWrites(other)));

    // A kernel without syntax (from metadata) is never transpiled; it counts as written, the form that is always correct
    private static bool BodyWrites(IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        return method.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(parameter.Name, static (reference, name) => ContainsWrite(reference.GetSyntax(), name));
    }

    // Whether a node below node writes the name, outside the lambdas and local functions whose own parameter hides it;
    // with a field path, a write to a member of it on that path (name.Inner or name.Inner.Items for Inner.Items) counts
    // as well
    private static bool ContainsWrite(SyntaxNode node, string name, string? path = null)
    {
        foreach (var child in node.ChildNodes())
        {
            if (!DeclaresParameter(child, name) &&
                (WritesName(child, name, path) || ContainsWrite(child, name, path)))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the kernel's body writes struct parameter structParameter, or one of its fields on the path of the array
    // field (ArrayFieldPaths): a write to another field (s.Count++) leaves the array field as it was
    private static bool BodyWritesInto(IParameterSymbol structParameter, string path)
    {
        if (structParameter.ContainingSymbol is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        return method.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any((structParameter.Name, path),
                static (reference, state) => ContainsWrite(reference.GetSyntax(), state.Name, state.path));
    }

    private static bool DeclaresParameter(SyntaxNode node, string name) => node switch
    {
        LocalFunctionStatementSyntax function => HasParameter(function.ParameterList, name),
        ParenthesizedLambdaExpressionSyntax lambda => HasParameter(lambda.ParameterList, name),
        SimpleLambdaExpressionSyntax lambda => lambda.Parameter.Identifier.ValueText == name,
        AnonymousMethodExpressionSyntax { ParameterList: { } parameters } => HasParameter(parameters, name),
        _ => false
    };

    private static bool HasParameter(ParameterListSyntax parameters, string name) =>
        parameters.Parameters
            .AsStackEnumerable()
            .Any(name, static (parameter, n) => parameter.Identifier.ValueText == n);

    private static bool WritesName(SyntaxNode node, string name, string? path = null) => node switch
    {
        AssignmentExpressionSyntax assignment => TargetsName(assignment.Left, name, path),
        // A method of the struct or of a struct on the field's path may assign its fields; the syntax cannot tell, so
        // it counts
        InvocationExpressionSyntax
        {
            Expression: MemberAccessExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
            } method
        } when path is not null => TargetsName(method.Expression, name, path),
        ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
            TargetsName(argument.Expression, name, path),
        RefExpressionSyntax refExpression => TargetsName(refExpression.Expression, name, path),
        ForEachVariableStatementSyntax forEach => TargetsName(forEach.Variable, name, path),
        PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
        } prefix => TargetsName(prefix.Operand, name, path),
        PostfixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
        } postfix => TargetsName(postfix.Operand, name, path),
        _ => false
    };

    // Whether target is the name, or a tuple that names it (a deconstruction assigns each of its elements); the
    // null-forgiving operator leaves a variable, which C# takes in a deconstruction, a ref / out argument and a ref.
    // With a field path, a member access chain on the name counts when it is the path or a struct field that holds it
    private static bool TargetsName(ExpressionSyntax target, string name, string? path = null)
    {
        target = target.UnwrapParentheses();
        // name.Field, name.Inner.Field: the member access chain down to the name, through ! at any link
        var chain = "";
        while (true)
        {
            if (path is not null && target is MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
                } member)
            {
                var segment = member.Name.Identifier.ValueText.ToCSharpIdentifier();
                chain = chain.Length == 0 ? segment : segment + "." + chain;
                target = member.Expression.UnwrapParentheses();
            }
            else if (target is PostfixUnaryExpressionSyntax
                     {
                         RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                     } suppressed)
            {
                target = suppressed.Operand.UnwrapParentheses();
            }
            else
            {
                break;
            }
        }

        if (target is TupleExpressionSyntax tuple)
        {
            return tuple.Arguments
                .AsStackEnumerable()
                .Any((name, path), static (argument, state) =>
                    TargetsName(argument.Expression, state.name, state.path));
        }

        return target is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == name &&
            (path is null || IsOnPath(chain, path));
    }

    // Whether the member chain (Inner) is empty, the field path (Inner.Items) or a struct field that holds it
    private static bool IsOnPath(string chain, string path) =>
        chain.Length == 0 || chain == path || path.StartsWith(chain + ".", StringComparison.Ordinal);
}
