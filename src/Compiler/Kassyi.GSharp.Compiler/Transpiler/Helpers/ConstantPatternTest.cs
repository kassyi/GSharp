using Kassyi.GSharp.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>How a constant pattern is written, decided by <see cref="ConstantPatternTest.Plan"/>.</summary>
internal enum ConstantPatternForm
{
    /// <summary>No form: the input is not a primitive, an enum, a string, a pointer or a nullable of those.</summary>
    Unsupported,

    /// <summary><c>t==&lt;constant&gt;</c>.</summary>
    Equality,

    /// <summary><c>t!=t</c>: a NaN constant matches a NaN input (C# spec 11.2.3).</summary>
    NotANumber,

    /// <summary><c>t==nullptr</c>: the <see langword="null"/> constant on a pointer.</summary>
    NullPointer,

    /// <summary><c>!t.HasValue</c>: the <see langword="null"/> constant on a <c>Nullable&lt;T&gt;</c>.</summary>
    NullNullable,

    /// <summary><c>t.HasValue&amp;&amp;t.Value==&lt;constant&gt;</c>.</summary>
    NullableEquality,

    /// <summary><c>t.HasValue&amp;&amp;t.Value!=t.Value</c>.</summary>
    NullableNotANumber,

    /// <summary><c>__gsharp_string_equals(t,&lt;view of the constant&gt;)</c>.</summary>
    StringEquality
}

/// <summary>The decision how a constant pattern is written.</summary>
/// <param name="Form">The shape of the test.</param>
/// <param name="ValueType">The type the constant is written as: the input type, or <c>T</c> of <c>Nullable&lt;T&gt;</c>.</param>
/// <param name="Value">The constant, converted to the input type as C# does; <see langword="null"/> for the null constant.</param>
/// <param name="InputType">The type of the tested value.</param>
internal readonly record struct ConstantPatternPlan(
    ConstantPatternForm Form,
    ITypeSymbol? ValueType,
    object? Value,
    ITypeSymbol? InputType)
{
    /// <summary>
    /// Whether the test reads the tested value once, so that the operand may stand where it is written; a test that
    /// reads it twice needs it in a temporary.
    /// </summary>
    public bool ReadsInputOnce => Form is not
        (ConstantPatternForm.NotANumber or ConstantPatternForm.NullableEquality or ConstantPatternForm.NullableNotANumber);
}

/// <summary>Where a constant pattern reads the tested value: a temporary of a sequence, or the operand itself.</summary>
internal readonly record struct ConstantPatternInput(int Temp, ExpressionSyntax? Operand)
{
    public static ConstantPatternInput OfTemp(int temp) => new(temp, null);

    public static ConstantPatternInput OfOperand(ExpressionSyntax operand) => new(-1, operand);

    internal void Append(ref TranspileContext context)
    {
        if (Operand is { } operand)
        {
            context.Visitor.Visit(operand);
            return;
        }

        EvaluationOrder.AppendTempName(context.Emitter.Writer, Temp);
    }
}

/// <summary>
/// A constant pattern against a value, as the comparison C# lowers it to (Roslyn lowers <c>x is K</c> to <c>x == K</c> for
/// a primitive, to <c>x.HasValue &amp;&amp; x.GetValueOrDefault() == K</c> for a nullable, and a NaN constant matches a
/// NaN input through <c>Equals</c>). The same test serves a switch expression arm and <c>x is K</c> where <c>K</c> is
/// written as a name.
/// </summary>
internal static class ConstantPatternTest
{
    /// <summary>
    /// Decides how the constant <paramref name="value"/> (<paramref name="hasValue"/>) is tested against a value of
    /// <paramref name="inputType"/>: <see cref="ConstantPatternForm.Unsupported"/> when the input is a heap object or
    /// any type the device has no comparison for.
    /// </summary>
    public static ConstantPatternPlan Plan(ITypeSymbol? inputType, object? value, bool hasValue)
    {
        var unsupported = new ConstantPatternPlan(ConstantPatternForm.Unsupported, null, null, inputType);
        if (inputType is null || !hasValue)
        {
            return unsupported;
        }

        var valueType = inputType.UnwrapNullable();
        var isNullable = !valueType.IsEqualTo(inputType);
        var form = Decide(inputType, valueType, value, isNullable);
        return form == ConstantPatternForm.Unsupported
            ? unsupported
            : new ConstantPatternPlan(form, valueType, value, inputType);
    }

    private static ConstantPatternForm Decide(ITypeSymbol inputType, ITypeSymbol valueType, object? value,
        bool isNullable)
    {
        if (inputType.TypeKind == TypeKind.Pointer)
        {
            return value is null ? ConstantPatternForm.NullPointer : ConstantPatternForm.Unsupported;
        }

        if (GpuCodeConstraints.IsString(inputType))
        {
            return value is string ? ConstantPatternForm.StringEquality : ConstantPatternForm.Unsupported;
        }

        // The null constant tests HasValue, whatever T is (a Nullable<struct> is matched by its null arm)
        if (value is null)
        {
            return isNullable ? ConstantPatternForm.NullNullable : ConstantPatternForm.Unsupported;
        }

        if (!valueType.SpecialType.IsPrimitiveValue() && valueType.TypeKind != TypeKind.Enum)
        {
            return ConstantPatternForm.Unsupported;
        }

        return (IsNaN(value), isNullable) switch
        {
            (true, true) => ConstantPatternForm.NullableNotANumber,
            (true, false) => ConstantPatternForm.NotANumber,
            (false, true) => ConstantPatternForm.NullableEquality,
            _ => ConstantPatternForm.Equality
        };
    }

    /// <summary>
    /// Decides the test of <c>x is K</c> when the right side of the <see langword="is"/> expression is a constant (a name
    /// such as a const local, a const field or an enum member) rather than a type.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when the right side is a type; otherwise <paramref name="plan"/> is the test, which is
    /// <see cref="ConstantPatternForm.Unsupported"/> when the tested value has no comparison on the device.
    /// </returns>
    public static bool TryPlanIsConstant(BinaryExpressionSyntax node, SemanticModel model, out ConstantPatternPlan plan)
    {
        var constant = model.GetSafeConstantValue(node.Right);
        if (!constant.HasValue)
        {
            plan = default;
            return false;
        }

        // The constant as C# converts it to the type of the tested value
        var converted = model.GetSafeOperation(node) is IIsPatternOperation
        {
            Pattern: IConstantPatternOperation { Value.ConstantValue: { HasValue: true } value }
        }
            ? value
            : constant;
        plan = Plan(model.GetTypeSymbol(node.Left), converted.Value, hasValue: true);
        return true;
    }

    /// <summary>
    /// Writes <c>x is K</c> as the test of <paramref name="plan"/>: where the test reads the tested value once it stands
    /// in place, otherwise it is evaluated once into a temporary of a sequence.
    /// </summary>
    public static void AppendTest(in ConstantPatternPlan plan, ExpressionSyntax operand, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        if (plan.ReadsInputOnce)
        {
            using (writer.Parentheses())
            {
                Append(in plan, ConstantPatternInput.OfOperand(operand), ref context);
            }

            return;
        }

        using var sequence = EvaluationOrder.BeginSequence(writer);
        var temp = EvaluationOrder.DeclareTemp(ref context, operand, reference: false, plan.InputType);
        sequence.Return();
        Append(in plan, ConstantPatternInput.OfTemp(temp), ref context);
    }

    /// <summary>Writes the test of <paramref name="plan"/>, reading the tested value from <paramref name="input"/>.</summary>
    public static void Append(in ConstantPatternPlan plan, ConstantPatternInput input, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        switch (plan.Form)
        {
            case ConstantPatternForm.Equality:
                input.Append(ref context);
                writer.Append("==").Append(Literal(in plan));
                break;
            case ConstantPatternForm.NotANumber:
                input.Append(ref context);
                writer.Append("!=");
                input.Append(ref context);
                break;
            case ConstantPatternForm.NullPointer:
                input.Append(ref context);
                writer.Append("==nullptr");
                break;
            case ConstantPatternForm.NullNullable:
                writer.Append('!');
                input.Append(ref context);
                writer.Append(".HasValue");
                break;
            case ConstantPatternForm.NullableEquality:
                input.Append(ref context);
                writer.Append(".HasValue&&");
                input.Append(ref context);
                writer.Append(".Value==").Append(Literal(in plan));
                break;
            case ConstantPatternForm.NullableNotANumber:
                input.Append(ref context);
                writer.Append(".HasValue&&");
                input.Append(ref context);
                writer.Append(".Value!=");
                input.Append(ref context);
                writer.Append(".Value");
                break;
            case ConstantPatternForm.StringEquality:
                writer.Append(GSharpInternalNames.Prelude.StringEquals);
                using (writer.Parentheses())
                {
                    // A string operand is a device string value: a conditional or a coalesce is written by its parts
                    if (input.Operand is { } operand)
                    {
                        DeviceStringEmitter.AppendValue(operand, ref context);
                    }
                    else
                    {
                        input.Append(ref context);
                    }

                    writer.Append(',');
                    DeviceStringEmitter.AppendConstant(plan.Value as string ?? string.Empty, ref context);
                }

                break;
        }
    }

    // The constant as the value type writes it: an enum as its underlying type, a narrow integer cast to its type
    private static string Literal(in ConstantPatternPlan plan) =>
        plan.ValueType is { } type ? ConstexprLiteral.FormatCppConstant(type, plan.Value) : "nullptr";

    private static bool IsNaN(object constant) => constant switch
    {
        double number => double.IsNaN(number),
        float single => float.IsNaN(single),
        _ => false
    };
}
