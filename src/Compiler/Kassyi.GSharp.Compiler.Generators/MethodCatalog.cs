#nullable enable
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>Reads the methods with a body (a block or an expression body) of a C# file.</summary>
internal static class MethodCatalog
{
    /// <summary>
    /// The methods of <paramref name="text"/> in source order; abstract and interface methods have no body and are
    /// left out. Local functions are not listed: they are part of the body that holds them.
    /// </summary>
    public static ImmutableArray<MethodRecord> Read(string path, string text)
    {
        var tree = CSharpSyntaxTree.ParseText(text, CloneGroupFinder.s_parseOptions);
        var lines = tree.GetText().Lines;
        var methods = ImmutableArray.CreateBuilder<MethodRecord>();
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is not MethodDeclarationSyntax method)
            {
                continue;
            }

            var body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
            if (body is null)
            {
                continue;
            }

            var signatureStart = method.Modifiers.Count > 0 ? method.Modifiers[0] : method.ReturnType.GetFirstToken();
            var line = lines.GetLineFromPosition(signatureStart.SpanStart);
            methods.Add(new MethodRecord(
                path,
                method.Identifier.Text,
                line.LineNumber + 1,
                BodyNormalizer.Normalize(method, body),
                CalledNamesOf(body),
                text.AsSpan(line.Start, method.Span.End - line.Start).ToString(),
                SignatureOf(method),
                ParameterTypesOf(method)));
        }

        return methods.ToImmutable();
    }

    private static string SignatureOf(MethodDeclarationSyntax method)
    {
        var tokens = new List<string>();
        foreach (var token in method.ReturnType.DescendantTokens())
        {
            tokens.Add(token.Text);
        }

        tokens.Add(method.Identifier.Text);
        if (method.TypeParameterList is { } typeParameters)
        {
            foreach (var token in typeParameters.DescendantTokens())
            {
                tokens.Add(token.Text);
            }
        }

        foreach (var token in method.ParameterList.DescendantTokens())
        {
            tokens.Add(token.Text);
        }

        return string.Join(' ', tokens);
    }

    private static string ParameterTypesOf(MethodDeclarationSyntax method)
    {
        var types = new List<string>();
        foreach (var parameter in method.ParameterList.Parameters)
        {
            var parts = new List<string>();
            foreach (var modifier in parameter.Modifiers)
            {
                parts.Add(modifier.Text);
            }

            parts.Add(parameter.Type is { } type ? string.Join(' ', TokenTexts(type)) : "");
            types.Add(string.Join(' ', parts));
        }

        return string.Join(',', types);
    }

    private static List<string> TokenTexts(SyntaxNode node)
    {
        var texts = new List<string>();
        foreach (var token in node.DescendantTokens())
        {
            texts.Add(token.Text);
        }

        return texts;
    }

    private static ImmutableHashSet<string> CalledNamesOf(SyntaxNode body)
    {
        var names = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach (var node in body.DescendantNodesAndSelf())
        {
            if (node is not InvocationExpressionSyntax invocation)
            {
                continue;
            }

            var simple = invocation.Expression switch
            {
                MemberAccessExpressionSyntax access => access.Name,
                MemberBindingExpressionSyntax binding => binding.Name,
                var other => other,
            };
            if (simple is IdentifierNameSyntax identifier)
            {
                names.Add(identifier.Identifier.Text);
            }
            else if (simple is GenericNameSyntax generic)
            {
                names.Add(generic.Identifier.Text);
            }
        }

        return names.ToImmutable();
    }
}
