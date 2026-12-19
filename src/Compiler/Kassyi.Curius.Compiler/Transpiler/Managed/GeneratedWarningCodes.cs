namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The warnings that every generated C# file disables at its top, because the lowered code trips them. They stay disabled
/// at every point of the file outside the user's own disabled regions, whatever a copied body does with the warning
/// pragmas (<see cref="ManagedWarningRestore"/>).
/// </summary>
internal static class GeneratedWarningCodes
{
    // CS0162 = Lowered state machines emit statements or 'goto case' transitions immediately after unconditional throw or goto
    // CS0164 = Lowered state machines preserve user labels (e.g. sync:) or synthesized branch targets (__curius_sg_next_<n>) that no jump targets
    // CS0219 = Lowered state machines declare locals (e.g. int unused = 0) that are assigned but never read
    // CS0649 = Internal frame fields are populated by the runtime rather than C# assignment
    // CS1718 = Lowered switch/pattern dispatch performs __curius_switch_temp_<n> != __curius_switch_temp_<n> self-comparisons for NaN detection
    private static readonly int[] s_numbers = [162, 164, 219, 649, 1718];

    /// <summary>The line at the top of a generated file: <c>#pragma warning disable CS0162, CS0164, ...</c>.</summary>
    public static readonly string DisableDirective = "#pragma warning disable " + string.Join(", ", GetCodes());

    /// <summary>
    /// Whether a code of a <c>#pragma warning</c> names one of the warnings above. C# reads CS0162, 162 and 0162 as the
    /// same warning, so the numbers are compared.
    /// </summary>
    public static bool IsHeaderCode(ExpressionSyntax code) =>
        TryGetNumber(code, out var number) && Array.IndexOf(s_numbers, number) >= 0;

    /// <summary>The directive trivia <see cref="DisableDirective"/> with its line break, to put in a copied body.</summary>
    public static SyntaxTrivia CreateDisableTrivia()
    {
        var names = GetCodes()
            .AsStackEnumerable()
            .Select(static code => (ExpressionSyntax)SyntaxFactory.IdentifierName(code))
            .ToArray();
        var codes = SyntaxFactory.SeparatedList(names);
        var directive = SyntaxFactory.PragmaWarningDirectiveTrivia(SyntaxFactory.Token(SyntaxKind.DisableKeyword), codes, true);
        return SyntaxFactory.Trivia(directive.WithEndOfDirectiveToken(
            directive.EndOfDirectiveToken.WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed)));
    }

    private static string[] GetCodes() =>
        s_numbers
            .AsStackEnumerable()
            .Select(static number => "CS" + number.ToString("D4", CultureInfo.InvariantCulture))
            .ToArray();

    // 162 and 0162 are numbers; CS0162 is the letters CS and the digits. Anything else (an analyzer ID) is no C# number
    private static bool TryGetNumber(ExpressionSyntax code, out int number)
    {
        number = 0;
        if (code is LiteralExpressionSyntax { Token.Value: int value })
        {
            number = value;
            return true;
        }

        if (code is not IdentifierNameSyntax identifier)
        {
            return false;
        }

        var text = identifier.Identifier.ValueText;
        if (text.Length < 3 || text[0] != 'C' || text[1] != 'S')
        {
            return false;
        }

        for (var i = 2; i < text.Length; i++)
        {
            if (text[i] is < '0' or > '9' || number > 99999)
            {
                return false;
            }

            number = number * 10 + (text[i] - '0');
        }

        return true;
    }
}
