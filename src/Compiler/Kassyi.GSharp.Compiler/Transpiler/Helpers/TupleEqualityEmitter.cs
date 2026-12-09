using Kassyi.GSharp.Compiler.Transpiler.Helpers.NullChecks;
using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the tuple comparison <c>(a, b) == (c, d)</c> and <c>!=</c> (C# spec §12.12.9): every element of the left
/// tuple and then of the right one is evaluated once, left to right, and then the elements are compared pairwise,
/// <c>==</c> as the conjunction and <c>!=</c> as the negation of it (Roslyn <c>LocalRewriter_TupleBinaryOperator</c>).
/// </summary>
/// <remarks>
/// <c>([&amp;]() { int __gsharp_seq_0 = &lt;a&gt;; long long __gsharp_seq_1 = &lt;b&gt;; ...; return (__gsharp_seq_0 ==
/// __gsharp_seq_2) &amp;&amp; (__gsharp_seq_1 == __gsharp_seq_3); }())</c>. The temporaries of a pair have the type that
/// C# converts the pair to, so that <c>(i, -1) == (i, u)</c> of <c>int</c> and <c>uint</c> compares <c>long</c> values.
/// An element of a <c>Nullable</c> type is compared as a lifted <c>==</c>, an element that is a tuple element by element.
/// </remarks>
internal static class TupleEqualityEmitter
{
    /// <summary>The GSH0003 text for a comparison of a tuple that may be null.</summary>
    public const string NullableTuple = "comparison of a nullable tuple (compare the elements, or its HasValue and Value)";

    /// <summary>The GSH0003 text for a comparison of tuples with an element that has no device equality.</summary>
    public const string UncomparableElement =
        "tuple comparison with an element whose type has no == in device code (compare the element separately)";

    private delegate void WriteValue(ref TranspileContext context);

    /// <summary>Writes the comparison <paramref name="operation"/> of <paramref name="node"/>.</summary>
    public static void Append(BinaryExpressionSyntax node, ITupleBinaryOperation operation,
        ref TranspileContext context)
    {
        if (!IsTupleOperand(operation.LeftOperand) || !IsTupleOperand(operation.RightOperand))
        {
            DeconstructionAssignment.Fail(node, NullableTuple, ref context);
            return;
        }

        var leftTypes = new List<ITypeSymbol?>();
        var rightTypes = new List<ITypeSymbol?>();
        if (!CollectOperandTypes(operation.LeftOperand, leftTypes) ||
            !CollectOperandTypes(operation.RightOperand, rightTypes) ||
            leftTypes.Count != rightTypes.Count)
        {
            DeconstructionAssignment.Fail(node, UncomparableElement, ref context);
            return;
        }

        var compilation = context.Query.SemanticModel.Compilation;
        var targets = new List<(ITypeSymbol Left, ITypeSymbol Right)>(leftTypes.Count);
        for (var i = 0; i < leftTypes.Count; i++)
        {
            if (!TryGetPairTypes(compilation, leftTypes[i], rightTypes[i], out var pair))
            {
                DeconstructionAssignment.Fail(node, UncomparableElement, ref context);
                return;
            }

            targets.Add(pair);
        }

        var writer = context.Emitter.Writer;
        using var sequence = EvaluationOrder.BeginSequence(writer);
        var left = new List<LiftedOperatorEmitter.LiftedTemp>(targets.Count);
        var right = new List<LiftedOperatorEmitter.LiftedTemp>(targets.Count);
        var index = 0;
        Flatten(operation.LeftOperand, targets, isLeft: true, left, ref index, operation.Syntax, node, ref context);
        index = 0;
        Flatten(operation.RightOperand, targets, isLeft: false, right, ref index, operation.Syntax, node, ref context);
        sequence.Return();
        writer.AppendIf(operation.OperatorKind == BinaryOperatorKind.NotEquals, "!");
        using (writer.Parentheses())
        {
            for (var i = 0; i < left.Count; i++)
            {
                writer.AppendIf(i > 0, " && ");
                LiftedOperatorEmitter.AppendComparison(BinaryOperatorKind.Equals, left[i], right[i], ref context);
            }
        }
    }

    // A tuple value, or a tuple literal: (null, 1) has no type of its own (it converts to the type of the other side),
    // a Nullable tuple is neither
    private static bool IsTupleOperand(IOperation operand) =>
        Unwrap(operand) is ITupleOperation || operand.Type is INamedTypeSymbol { IsTupleType: true };

    // The types of the leaf elements of <operand>, nested tuples flattened: those of its tuple type, and for a literal
    // with no type of its own ((null, 1)) those that its elements are converted to; false for a type that has no device
    // equality
    private static bool CollectOperandTypes(IOperation operand, List<ITypeSymbol?> leaves)
    {
        var source = Unwrap(operand);
        if (source.Type is INamedTypeSymbol { IsTupleType: true } tuple)
        {
            return CollectLeafTypes(tuple, leaves);
        }

        if (source is not ITupleOperation literal)
        {
            return false;
        }

        foreach (var element in literal.Elements)
        {
            if (element.Type is INamedTypeSymbol { IsTupleType: true } || Unwrap(element) is ITupleOperation)
            {
                if (!CollectOperandTypes(element, leaves))
                {
                    return false;
                }

                continue;
            }

            // A null literal has no type of its own: it takes the type of the element it is paired with (null here)
            if (element.Type is { } type && !HasDeviceEquality(type))
            {
                return false;
            }

            leaves.Add(element.Type);
        }

        return true;
    }

    // The types of the leaf elements of <tuple>, nested tuples flattened; false for a type that has no device equality
    private static bool CollectLeafTypes(INamedTypeSymbol tuple, List<ITypeSymbol?> leaves)
    {
        foreach (var element in tuple.TupleElements)
        {
            if (element.Type is INamedTypeSymbol { IsTupleType: true } nested)
            {
                if (!CollectLeafTypes(nested, leaves))
                {
                    return false;
                }

                continue;
            }

            if (!HasDeviceEquality(element.Type))
            {
                return false;
            }

            leaves.Add(element.Type);
        }

        return true;
    }

    private static bool HasDeviceEquality(ITypeSymbol elementType)
    {
        var type = elementType.UnwrapNullable();
        return type.TypeKind == TypeKind.Enum ||
               type.SpecialType is not (SpecialType.None or SpecialType.System_String or SpecialType.System_Object or
                   SpecialType.System_Decimal or SpecialType.System_IntPtr or SpecialType.System_UIntPtr);
    }

    // The types the two elements of a pair are converted to: their binary numeric promotion, each one nullable as it was.
    // A null literal (no type) takes the Nullable of the type of the other element
    private static bool TryGetPairTypes(Compilation compilation, ITypeSymbol? left, ITypeSymbol? right,
        out (ITypeSymbol Left, ITypeSymbol Right) pair)
    {
        pair = default;
        if (left == null || right == null)
        {
            var other = left ?? right;
            if (other == null || !other.IsValueType)
            {
                return false;
            }

            var nullable = compilation.GetSpecialType(SpecialType.System_Nullable_T)
                .Construct(other.UnwrapNullable());
            pair = (left ?? nullable, right ?? nullable);
            return true;
        }

        var leftValue = left.UnwrapNullable();
        var rightValue = right.UnwrapNullable();
        ITypeSymbol? common = SymbolEqualityComparer.Default.Equals(leftValue, rightValue)
            ? leftValue
            : Promote(compilation, leftValue.SpecialType, rightValue.SpecialType);
        if (common == null)
        {
            return false;
        }

        pair = (Rewrap(compilation, left, common), Rewrap(compilation, right, common));
        return true;
    }

    private static ITypeSymbol Rewrap(Compilation compilation, ITypeSymbol original, ITypeSymbol value) =>
        original.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(value)
            : value;

    // The type C# converts two numeric operands to (C# spec §12.4.7.3); null when the types are not numeric
    private static ITypeSymbol? Promote(Compilation compilation, SpecialType x, SpecialType y)
    {
        if (!IsNumeric(x) || !IsNumeric(y))
        {
            return null;
        }

        var result = (x, y) switch
        {
            (SpecialType.System_Double, _) or (_, SpecialType.System_Double) => SpecialType.System_Double,
            (SpecialType.System_Single, _) or (_, SpecialType.System_Single) => SpecialType.System_Single,
            (SpecialType.System_UInt64, _) or (_, SpecialType.System_UInt64) => SpecialType.System_UInt64,
            (SpecialType.System_Int64, _) or (_, SpecialType.System_Int64) => SpecialType.System_Int64,
            (SpecialType.System_UInt32, SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32) or
                (SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32,
                    SpecialType.System_UInt32) => SpecialType.System_Int64,
            (SpecialType.System_UInt32, _) or (_, SpecialType.System_UInt32) => SpecialType.System_UInt32,
            _ => SpecialType.System_Int32
        };
        return compilation.GetSpecialType(result);
    }

    private static bool IsNumeric(SpecialType type) => type is
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
        SpecialType.System_Char or SpecialType.System_Single or SpecialType.System_Double;

    // Declares the elements of <operand> into temporaries in evaluation order, one per leaf element
    private static void Flatten(IOperation operand, List<(ITypeSymbol Left, ITypeSymbol Right)> targets, bool isLeft,
        List<LiftedOperatorEmitter.LiftedTemp> leaves, ref int index, SyntaxNode original, SyntaxNode lowered,
        ref TranspileContext context)
    {
        var source = Unwrap(operand);
        if (source is ITupleOperation literal)
        {
            foreach (var element in literal.Elements)
            {
                if (Unwrap(element) is { Type: INamedTypeSymbol { IsTupleType: true } } nested)
                {
                    Flatten(nested, targets, isLeft, leaves, ref index, original, lowered, ref context);
                    continue;
                }

                var target = GetTarget(targets, index++, isLeft);
                leaves.Add(DeclareLeaf(target, ref context,
                    (ref TranspileContext ctx) => TupleValues.AppendElement(element, target, original, lowered, ref ctx)));
            }

            return;
        }

        // A value of a tuple type is evaluated once, and its elements are read from the copy
        if (source.Syntax is not ExpressionSyntax sourceSyntax ||
            source.Type is not INamedTypeSymbol { IsTupleType: true } sourceType)
        {
            return;
        }

        var syntax = LoweredOperands.Counterpart(sourceSyntax, original, lowered) ?? sourceSyntax;

        var number = EvaluationOrder.BeginDeclaration(ref context);
        context.Visitor.Visit(syntax);
        context.Emitter.Writer.AppendLine(";");
        FlattenPath(sourceType, number, string.Empty, targets, isLeft, leaves, ref index, ref context);
    }

    // Reads each element of the tuple copy __gsharp_seq_<number> (of the type <sourceType>) into a temporary
    private static void FlattenPath(INamedTypeSymbol sourceType, int number, string path,
        List<(ITypeSymbol Left, ITypeSymbol Right)> targets, bool isLeft,
        List<LiftedOperatorEmitter.LiftedTemp> leaves, ref int index, ref TranspileContext context)
    {
        for (var i = 0; i < sourceType.TupleElements.Length; i++)
        {
            var elementPath = path + "." + TupleElementNames.SpellIndex(i);
            if (sourceType.TupleElements[i].Type is INamedTypeSymbol { IsTupleType: true } nested)
            {
                FlattenPath(nested, number, elementPath, targets, isLeft, leaves, ref index, ref context);
                continue;
            }

            var target = GetTarget(targets, index++, isLeft);
            leaves.Add(DeclareLeaf(target, ref context, (ref TranspileContext ctx) =>
            {
                EvaluationOrder.AppendTempName(ctx.Emitter.Writer, number);
                ctx.Emitter.Writer.Append(elementPath);
            }));
        }
    }

    // The implicit conversion of a whole tuple, (int, int) to (long, long), converts each element on its own
    private static IOperation Unwrap(IOperation operation) =>
        operation is IConversionOperation { OperatorMethod: null, Operand.Type.IsTupleType: true } conversion
            ? conversion.Operand
            : operation;

    private static ITypeSymbol GetTarget(List<(ITypeSymbol Left, ITypeSymbol Right)> targets, int index, bool isLeft) =>
        isLeft ? targets[index].Left : targets[index].Right;

    // <type> __gsharp_seq_<n> = <value>;
    private static LiftedOperatorEmitter.LiftedTemp DeclareLeaf(ITypeSymbol type, ref TranspileContext context,
        WriteValue writeValue)
    {
        var number = EvaluationOrder.BeginTypedDeclaration(ref context, type);
        writeValue(ref context);
        context.Emitter.Writer.AppendLine(";");
        var isNullable = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        return new LiftedOperatorEmitter.LiftedTemp(
            isNullable ? LiftedOperandKind.Nullable : LiftedOperandKind.NonNull, number);
    }
}
