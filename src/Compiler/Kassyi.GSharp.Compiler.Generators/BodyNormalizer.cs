#nullable enable
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Turns the body of a method, constructor, accessor or local function into a token sequence that two copies of the
/// same code share: trivia is dropped, and each parameter or local variable (also those of a lambda, a local function,
/// a pattern, an <c>out var</c>, a <c>foreach</c>, a <c>for</c> and a <c>catch</c>, and the names of local
/// functions) is replaced by its number in order of first use. Called methods, types, members and literals stay as written, so a different callee or constant
/// is a different shape.
/// </summary>
internal static class BodyNormalizer
{
    /// <summary>
    /// Normalizes <paramref name="body"/>: a block or an expression body of <paramref name="unit"/>, preceded by the
    /// constructor initializer when there is one. <paramref name="unit"/> supplies the parameters.
    /// </summary>
    public static NormalizedBody Normalize(SyntaxNode unit, SyntaxNode body)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in unit.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case ParameterSyntax parameter:
                    AddName(declared, parameter.Identifier);
                    break;
                case VariableDeclaratorSyntax declarator:
                    AddName(declared, declarator.Identifier);
                    break;
                case SingleVariableDesignationSyntax designation:
                    AddName(declared, designation.Identifier);
                    break;
                case ForEachStatementSyntax forEach:
                    AddName(declared, forEach.Identifier);
                    break;
                case CatchDeclarationSyntax catchDeclaration:
                    AddName(declared, catchDeclaration.Identifier);
                    break;
                case LocalFunctionStatementSyntax localFunction:
                    AddName(declared, localFunction.Identifier);
                    break;
                case AccessorDeclarationSyntax accessor
                    when accessor.Keyword.IsKind(SyntaxKind.SetKeyword)
                        || accessor.Keyword.IsKind(SyntaxKind.InitKeyword)
                        || accessor.Keyword.IsKind(SyntaxKind.AddKeyword)
                        || accessor.Keyword.IsKind(SyntaxKind.RemoveKeyword):
                    declared.Add("value");
                    break;
            }
        }

        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        using var shape = new ShapeHasher();
        if (unit is ConstructorDeclarationSyntax { Initializer: { } initializer })
        {
            AppendTokens(initializer, declared, numbers, shape);
        }

        AppendTokens(body, declared, numbers, shape);
        return new NormalizedBody(shape.GetKey(), shape.TokenCount, IsForwarder(body));
    }

    private static void AddName(HashSet<string> declared, SyntaxToken identifier)
    {
        if (!identifier.IsKind(SyntaxKind.None) && identifier.Text.Length > 0)
        {
            declared.Add(identifier.Text);
        }
    }

    private static void AppendTokens(
        SyntaxNode node,
        HashSet<string> declared,
        Dictionary<string, int> numbers,
        ShapeHasher shape)
    {
        foreach (var token in node.DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.IdentifierToken) && declared.Contains(token.Text) && !NamesAMember(token))
            {
                if (!numbers.TryGetValue(token.Text, out var number))
                {
                    number = numbers.Count;
                    numbers.Add(token.Text, number);
                }

                shape.Add("$" + number);
            }
            else
            {
                shape.Add(token.Text);
            }
        }
    }

    // A name after a dot, a named argument and an object initializer member are not variables, whatever they are called.
    private static bool NamesAMember(SyntaxToken token) => token.Parent is IdentifierNameSyntax name && name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name == name,
        MemberBindingExpressionSyntax binding => binding.Name == name,
        QualifiedNameSyntax qualified => qualified.Right == name,
        NameColonSyntax => true,
        AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment => assignment.Left == name,
        _ => false,
    };

    // A body that only returns or runs one call: the work is in the callee, and a copy of the call is not a copy of the work.
    private static bool IsForwarder(SyntaxNode body)
    {
        var expression = body switch
        {
            ArrowExpressionClauseSyntax arrow => arrow.Expression,
            BlockSyntax { Statements: [ReturnStatementSyntax returned] } => returned.Expression,
            BlockSyntax { Statements: [ExpressionStatementSyntax statement] } => statement.Expression,
            _ => null,
        };
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is not InvocationExpressionSyntax invocation || IsNameOf(invocation))
        {
            return false;
        }

        // A callee that is itself reached through a call (a chain) is more than one step of work
        foreach (var node in invocation.Expression.DescendantNodesAndSelf())
        {
            if (node is InvocationExpressionSyntax)
            {
                return false;
            }
        }

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (!IsSimple(argument.Expression))
            {
                return false;
            }
        }

        return true;
    }

    // An argument that passes a value along without computing anything
    private static bool IsSimple(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax or LiteralExpressionSyntax or ThisExpressionSyntax or DefaultExpressionSyntax => true,
        MemberAccessExpressionSyntax access => IsSimple(access.Expression),
        InvocationExpressionSyntax invocation => IsNameOf(invocation),
        _ => false,
    };

    private static bool IsNameOf(InvocationExpressionSyntax invocation) =>
        invocation.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" };
}
