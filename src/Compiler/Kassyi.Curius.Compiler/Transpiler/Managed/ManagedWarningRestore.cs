using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Kassyi.Curius.Compiler.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// A plan describing the warning and nullable directives to restore after an emitted managed method.
/// </summary>
internal readonly record struct ManagedWarningRestorePlan(
    bool HasDisableAll,
    EquatableArray<string> WarningCodes,
    bool HasNullableDirective)
{
    public bool IsEmpty => !HasDisableAll && WarningCodes.IsDefaultOrEmpty && !HasNullableDirective;
}

/// <summary>
/// Emits restore directives for any warnings disabled or nullable directives declared in a method body,
/// ensuring that suppressions do not leak across generated members in the same file.
/// </summary>
internal static class ManagedWarningRestore
{
    /// <summary>
    /// Creates a restore plan by scanning descendant directive trivia within the original method declaration.
    /// </summary>
    internal static ManagedWarningRestorePlan Create(MethodDeclarationSyntax declaration)
    {
        if (declaration is null)
        {
            return default;
        }

        SyntaxNode? bodyNode = (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody;
        if (bodyNode is null)
        {
            return default;
        }

        var hasDisableAll = false;
        var hasNullableDirective = false;
        ImmutableArray<string>.Builder? warningCodes = null;
        HashSet<string>? seenCodes = null;

        foreach (var trivia in bodyNode.DescendantTrivia(descendIntoTrivia: true))
        {
            if (!trivia.IsDirective)
            {
                continue;
            }

            var structure = trivia.GetStructure();
            if (structure is PragmaWarningDirectiveTriviaSyntax pragma)
            {
                if (pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
                {
                    if (pragma.ErrorCodes.Count == 0)
                    {
                        hasDisableAll = true;
                    }
                    else
                    {
                        foreach (var errorCode in pragma.ErrorCodes)
                        {
                            // The warnings of the file header are never restored (GeneratedWarningCodes)
                            if (GeneratedWarningCodes.IsHeaderCode(errorCode) || GetCodeText(errorCode) is not { } code)
                            {
                                continue;
                            }

                            warningCodes ??= ImmutableArray.CreateBuilder<string>();
                            seenCodes ??= new HashSet<string>(StringComparer.Ordinal);
                            if (seenCodes.Add(code))
                            {
                                warningCodes.Add(code);
                            }
                        }
                    }
                }
            }
            else if (structure is NullableDirectiveTriviaSyntax)
            {
                hasNullableDirective = true;
            }
        }

        var codes = warningCodes is { Count: > 0 }
            ? warningCodes.ToImmutable().AsEquatableArray()
            : default;

        return new ManagedWarningRestorePlan(hasDisableAll, codes, hasNullableDirective);
    }

    // #pragma warning restore <id1>, <id2>             (without the warnings of the file header)
    // #pragma warning restore
    // #pragma warning disable CS0162, CS0164, ...      (after a restore without codes)
    // #nullable restore
    /// <summary>
    /// Appends warning and nullable restore directives according to the specified plan.
    /// </summary>
    internal static void Append(SourceWriter writer, in ManagedWarningRestorePlan plan)
    {
        if (plan.IsEmpty)
        {
            return;
        }

        // Ensure we start at column 0 on a new line
        writer.AppendLine();

        if (!plan.WarningCodes.IsDefaultOrEmpty)
        {
            writer.Append("#pragma warning restore ");
            for (var i = 0; i < plan.WarningCodes.Length; i++)
            {
                if (i > 0)
                {
                    writer.Append(", ");
                }
                writer.Append(plan.WarningCodes[i]);
            }
            writer.AppendLine();
        }

        if (plan.HasDisableAll)
        {
            // The restore without codes also restores the warnings of the file header
            writer.AppendLine("#pragma warning restore");
            writer.AppendLine(GeneratedWarningCodes.DisableDirective);
        }

        if (plan.HasNullableDirective)
        {
            writer.AppendLine("#nullable restore");
        }
    }

    /// <summary>
    /// Keeps the warnings of the file header disabled where a copied body restores them: the codes of a
    /// <c>#pragma warning restore</c> lose the header codes (the directive goes when none is left), and a restore without
    /// codes is followed by the header's disable. Applied to the finished tree of a body, so that the code that the
    /// lowering generates after a restore of the user (the states of a state machine) does not warn either, and the
    /// rewrites that copy the trivia of a node onto the node they make (WithTriviaFrom) cannot bring a restore back.
    /// </summary>
    internal static SyntaxNode KeepHeaderWarningsDisabled(SyntaxNode node) =>
        node.ContainsDirectives ? HeaderWarningsRewriter.Instance.Visit(node) ?? node : node;

    private sealed class HeaderWarningsRewriter : CSharpSyntaxRewriter
    {
        public static readonly HeaderWarningsRewriter Instance = new();

        public override SyntaxToken VisitToken(SyntaxToken token) =>
            token.ContainsDirectives ? token.WithLeadingTrivia(Rewrite(token.LeadingTrivia)) : token;
    }

    private static SyntaxTriviaList Rewrite(SyntaxTriviaList trivia)
    {
        if (!NeedsRewrite(trivia))
        {
            return trivia;
        }

        var result = ImmutableArray.CreateBuilder<SyntaxTrivia>(trivia.Count + 1);
        foreach (var item in trivia)
        {
            if (item.GetStructure() is not PragmaWarningDirectiveTriviaSyntax pragma ||
                !pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.RestoreKeyword))
            {
                result.Add(item);
                continue;
            }

            if (pragma.ErrorCodes.Count == 0)
            {
                result.Add(item);
                result.Add(GeneratedWarningCodes.CreateDisableTrivia());
                continue;
            }

            var kept = pragma.ErrorCodes
                .AsStackEnumerable()
                .Where(static code => !DropsFromRestore(code))
                .ToArray();
            if (kept.Length == pragma.ErrorCodes.Count)
            {
                result.Add(item);
            }
            else if (kept.Length > 0)
            {
                result.Add(SyntaxFactory.Trivia(pragma.WithErrorCodes(SyntaxFactory.SeparatedList(kept))));
            }
        }

        return SyntaxFactory.TriviaList(result);
    }

    // A restore that names a header code or a code the parser had to invent, or none
    private static bool NeedsRewrite(SyntaxTriviaList trivia)
    {
        foreach (var item in trivia)
        {
            if (item.GetStructure() is PragmaWarningDirectiveTriviaSyntax pragma &&
                pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.RestoreKeyword) &&
                (pragma.ErrorCodes.Count == 0 || pragma.ErrorCodes.AsStackEnumerable().Any(DropsFromRestore)))
            {
                return true;
            }
        }

        return false;
    }

    // The parser recovers from a code that is not an identifier or a number ("CS0168", a block comment, an empty element of
    // "CS0162,,") with an identifier of no text. A restore that kept it would restore every warning
    private static bool IsMissingCode(ExpressionSyntax code) => code.IsMissing;

    private static bool DropsFromRestore(ExpressionSyntax code) =>
        IsMissingCode(code) || GeneratedWarningCodes.IsHeaderCode(code);

    // The code as the user wrote it: an identifier (CS0168) or a number (168); a pragma accepts nothing else
    private static string? GetCodeText(ExpressionSyntax code) => IsMissingCode(code)
        ? null
        : code switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            LiteralExpressionSyntax literal => literal.Token.Text,
            _ => null,
        };
}
