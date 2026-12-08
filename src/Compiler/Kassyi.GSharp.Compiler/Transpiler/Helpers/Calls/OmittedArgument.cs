using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

/// <summary>
/// What the C++ output passes for an optional parameter that a call omits, decided before anything is written
/// (<see cref="Plan"/>) and written from that decision alone (<see cref="Append"/>): the call site's value of a
/// caller-info parameter (<see cref="CallerInfoArgument"/>), the default value as a constant, or <c>default(T)</c>.
/// </summary>
/// <param name="Kind">Which of the sources the argument comes from.</param>
/// <param name="Constant">
/// The value of <see cref="OmittedArgumentKind.CallerInfo"/> and <see cref="OmittedArgumentKind.Constant"/>.
/// </param>
internal readonly record struct OmittedArgument(OmittedArgumentKind Kind, object? Constant = null)
{
    /// <summary>
    /// Decides the argument of <paramref name="parameter"/>, which <paramref name="call"/> omits (no call: the default
    /// value only). <paramref name="isMethodCall"/> is set for a call of a method, whose <c>params</c> parameter takes
    /// nothing when it has no arguments. The default value is the constant that the compiler bound at the declaration:
    /// the clause itself is never written, since it may belong to another syntax tree than the call and be bound by no
    /// model the call can ask (an enum member, <c>long.MinValue</c>, a const expression, <c>default</c>, <c>new T()</c>).
    /// </summary>
    public static OmittedArgument Plan(IParameterSymbol parameter, SyntaxNode? call, SemanticModel semanticModel,
        bool isMethodCall)
    {
        if (call is not null && CallerInfoArgument.GetDeviceValue(parameter, call, semanticModel) is { } callerInfo)
        {
            return new OmittedArgument(OmittedArgumentKind.CallerInfo, callerInfo);
        }

        if (parameter.HasExplicitDefaultValue && parameter.ExplicitDefaultValue is { } value)
        {
            return new OmittedArgument(OmittedArgumentKind.Constant, value);
        }

        // [Optional] without a value, a default of null, or a default of a struct (default, default(T), new T())
        return isMethodCall && !parameter.IsOptional
            ? new OmittedArgument(OmittedArgumentKind.None)
            : new OmittedArgument(OmittedArgumentKind.DefaultOfType);
    }

    /// <summary>
    /// Writes the argument as <see cref="Plan"/> decided it for <paramref name="parameter"/>. An <c>in</c> or
    /// <c>ref readonly</c> parameter is a C++ pointer, and C# passes a reference to a temporary that holds the value,
    /// so the value is wrapped in <c>__gsharp_temp_address&lt;T&gt;(</c>.
    /// </summary>
    public void Append(IParameterSymbol parameter, ref TranspileContext context)
    {
        var byAddress = Kind != OmittedArgumentKind.None &&
                        parameter.RefKind is RefKind.In or RefKind.RefReadOnlyParameter;
        if (byAddress)
        {
            context.Emitter.Writer.Append(GSharpInternalNames.Prelude.TempAddress);
            context.Emitter.Writer.Append('<');
            context.Emitter.Dialect.AppendType(ref context, parameter.Type);
            context.Emitter.Writer.Append(">(");
        }

        switch (Kind)
        {
            case OmittedArgumentKind.CallerInfo or OmittedArgumentKind.Constant
                when GpuCodeConstraints.IsString(parameter.Type):
                // A string parameter takes the view of the constant text (or of null)
                if (Constant is string text)
                {
                    DeviceStringEmitter.AppendConstant(text, ref context);
                }
                else
                {
                    context.Emitter.Writer.Append(GSharpInternalNames.Prelude.StringView).Append("{}");
                }

                break;
            case OmittedArgumentKind.CallerInfo or OmittedArgumentKind.Constant:
                context.Emitter.Writer.Append(ConstexprLiteral.FormatCppConstant(parameter.Type, Constant));
                break;
            case OmittedArgumentKind.DefaultOfType:
                context.Emitter.Writer.Append("{}");
                break;
        }

        if (byAddress)
        {
            context.Emitter.Writer.Append(')');
        }
    }
}

/// <summary>Where the argument of an omitted optional parameter comes from (<see cref="OmittedArgument"/>).</summary>
internal enum OmittedArgumentKind
{
    /// <summary>The value C# passes for a caller-info parameter at the call site.</summary>
    CallerInfo,

    /// <summary>The default value as a constant (<c>[DefaultParameterValue]</c>, or a method from metadata).</summary>
    Constant,

    /// <summary><c>default(T)</c>: <c>[Optional]</c> without a value, or a default of <c>null</c>.</summary>
    DefaultOfType,

    /// <summary>Nothing: a <c>params</c> parameter without arguments.</summary>
    None
}
