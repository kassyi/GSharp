using System.Buffers;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Keeps the C# order of evaluation (C# spec §12.4.1: operands from left to right; §12.6.2.3: arguments in order) in the
/// C++ that Curius emits, where the order of function arguments and of the operands of most binary operators is unspecified
/// and the right side of an assignment is evaluated first (#608).
/// </summary>
/// <remarks>
/// <para>
/// A form whose operands interfere (<see cref="ExpressionEffects.InterferesWith"/>) is emitted as an immediately invoked
/// lambda that stores the operands in temporaries in the C# order and then evaluates the form on them, Roslyn's
/// <c>BoundSequence</c>:
/// <c>([&amp;]() { &lt;T0&gt; __curius_seq_0 = &lt;e0&gt;; &lt;T1&gt; __curius_seq_1 = &lt;e1&gt;; return &lt;form over the temporaries&gt;; }())</c>.
/// Every operand up to the last one that takes part in an interference is stored, constants and other operands without
/// effects excepted; the operands after it stay in place, since nothing they read or write is touched by another.
/// </para>
/// <para>
/// The arguments of a call are evaluated in a braced list instead (<see cref="SequencedOperands"/>), each written as it
/// is in the call: the sequence changes when an argument is evaluated, not how it is passed or how long its temporaries
/// live, which a call that returns one of them by reference shows. The null check of an argument stays in the call.
/// </para>
/// <para>
/// [WHY] The emission stage rather than lowering: CUDA does not go through lowering, an expression in a loop condition or
/// an operand of <c>&amp;&amp;</c> cannot be moved to a statement before it, and the C# tree (analysis, diagnostics,
/// managed output) stays as written. See #608 (Device calls evaluate arguments in an unspecified order).
/// </para>
/// </remarks>
internal static class EvaluationOrder
{
    /// <summary>
    /// The index of the last operand that must be evaluated into a temporary, or -1 when no two operands interfere.
    /// <paramref name="operands"/> are in the C# order of evaluation.
    /// </summary>
    public static int LastSpilledOperand(ReadOnlySpan<ExpressionEffects> operands) =>
        OperandEvaluationOrder.LastSpilledOperand(operands);

    /// <summary>
    /// The index of the last operand that must be evaluated into a temporary when two operands that each run a check
    /// also keep the C# order, or -1. <paramref name="operands"/> are in the C# order of evaluation.
    /// </summary>
    public static int LastSequencedOperand(ReadOnlySpan<ExpressionEffects> operands) =>
        OperandEvaluationOrder.LastSequencedOperand(operands);

    /// <summary>
    /// Opens the lambda of a sequence: <c>([&amp;]() {</c>, or <c>([&amp;]() -&gt; &lt;returnType&gt; {</c>.
    /// <see cref="SequenceScope.Return"/> starts its value and <see cref="SequenceScope.Dispose"/> closes it:
    /// <c>; }())</c>.
    /// </summary>
    public static SequenceScope BeginSequence(SourceWriter writer, string? returnType = null) => new(writer, returnType);

    /// <summary>
    /// The return type of the lambda around a call of <paramref name="callee"/>: <c>decltype(auto)</c> for a call that
    /// returns by reference, which stays a reference (an assignment target, a <c>ref</c> argument), otherwise none (the
    /// value).
    /// </summary>
    public static string? GetReturnType(IMethodSymbol? callee) =>
        callee is { RefKind: not RefKind.None } ? ReferenceReturnType : null;

    private const string ReferenceReturnType = "decltype(auto)";

    /// <summary>
    /// Writes <c>auto __curius_seq_&lt;n&gt; = &lt;expression&gt;;</c>, or <c>auto&amp;&amp;</c> for a
    /// <paramref name="reference"/> to the location (an assignment target), and returns <c>n</c>. A value is declared
    /// with <paramref name="type"/> when one is given (it is converted when it is evaluated, as in C#, and a brace
    /// initializer such as <c>{}</c> needs a type), except a type parameter or an enum, which keep <c>auto</c>. The
    /// declaration ends with a line break, or with a space when <paramref name="lineBreak"/> is false.
    /// </summary>
    public static int DeclareTemp(ref TranspileContext context, ExpressionSyntax expression, bool reference,
        ITypeSymbol? type = null, bool lineBreak = true)
    {
        var temp = BeginDeclaration(ref context, type, reference);
        context.Visitor.Visit(expression);
        if (lineBreak)
        {
            context.Emitter.Writer.AppendLine(";");
        }
        else
        {
            context.Emitter.Writer.Append("; ");
        }

        return temp;
    }

    /// <summary>
    /// A location bound by <see cref="DeclareLocation"/>: the temporary, and, when the location names a field that a
    /// reference must not be bound to (<see cref="UnalignedMemberPath"/>), the members that
    /// <see cref="AppendLocation"/> selects from the temporary, which then refers to the aligned struct around them.
    /// </summary>
    public readonly record struct LocationTemp(int Temp, UnalignedMemberPath? Path);

    /// <summary>
    /// Binds the location <paramref name="target"/> (an assignment target) for the rest of a sequence:
    /// <c>auto&amp;&amp; __curius_seq_&lt;n&gt; = &lt;target&gt;;</c>, as <see cref="DeclareTemp"/> with a reference. A field
    /// of a packed struct that its type's alignment does not divide is not bound itself, since a reference to it is read
    /// and written with the type's alignment (CUDA error 716); the struct that holds it is
    /// (<c>auto&amp;&amp; __curius_seq_&lt;n&gt; = &lt;struct&gt;;</c>), and <see cref="AppendLocation"/> selects the field.
    /// C# finds the location once and checks an element or a null before the right side (C# spec §12.21); the fields
    /// selected afterwards are neither. <paramref name="bindsMemberFunctionSelf"/> binds <c>(*this)</c> for a field of
    /// <c>this</c> in a member function of a struct (a getter or a setter, which sets no
    /// <see cref="Emitter.StructSelf"/>) as well.
    /// </summary>
    public static LocationTemp DeclareLocation(ref TranspileContext context, ExpressionSyntax target,
        bool bindsMemberFunctionSelf = false)
    {
        if (!UnalignedMemberPath.TryFind(target, context.Query.SemanticModel, context.Emitter.Dialect, out var path) ||
            (path.Base is null && context.Emitter.StructSelf.Type is null && !bindsMemberFunctionSelf))
        {
            return new LocationTemp(DeclareTemp(ref context, target, reference: true), null);
        }

        // [WHY] A holder that is a value in C# but a C++ lvalue (an element of an [InlineArray] that a call returns, a
        // conditional expression) is bound as a copy: a reference would dangle past the declaration, or name a variable
        // that C# only reads. A ref conditional (f ? ref a : ref b) is a variable in C#, which the location writes
        context.Emitter.Writer.Append(path.Base is { } valueHolder &&
                                      RefSyntaxHelper.NeedsTemporaryValueCopy(valueHolder, context.Query.SemanticModel)
            ? "auto"
            : "auto&&");
        var temp = AppendDeclaredName(ref context);
        if (path.Base is { } holder)
        {
            context.Visitor.Visit(holder);
        }
        else
        {
            // The struct that the body belongs to: __curius_self, (*__curius_this) or (*this)
            Rules.ExpressionRules.ThisExpressionTranspilerRule.AppendSelf(ref context);
        }

        context.Emitter.Writer.AppendLine(";");
        return new LocationTemp(temp, path);
    }

    /// <summary>Writes the location of <paramref name="location"/>: <c>__curius_seq_&lt;n&gt;</c>, and its members after it.</summary>
    public static void AppendLocation(ref TranspileContext context, in LocationTemp location)
    {
        AppendTempName(context.Emitter.Writer, location.Temp);
        if (location.Path is not { } path)
        {
            return;
        }

        foreach (var member in path.Members)
        {
            // The name that an ordinary member access writes: a vector component is x, not X
            var name = member.ContainingType is { } owner &&
                       context.Emitter.Dialect.TryMapMemberAccess(owner, member.Name, out var mapped, out var isCall) &&
                       !isCall && mapped is not null
                ? mapped
                : StructMemberEmitter.GetMemberName(member, ref context);
            context.Emitter.Writer.Append('.').Append(name);
        }
    }

    /// <summary>Writes <c>auto __curius_seq_&lt;n&gt; = &lt;location&gt;;</c> (a read of a location) and returns <c>n</c>.</summary>
    public static int DeclareCopy(ref TranspileContext context, in LocationTemp source)
    {
        context.Emitter.Writer.Append("auto");
        var temp = AppendDeclaredName(ref context);
        AppendLocation(ref context, in source);
        context.Emitter.Writer.AppendLine(";");
        return temp;
    }

    /// <summary>
    /// Writes <c>auto __curius_seq_&lt;n&gt; = </c> and returns <c>n</c>; the caller writes the value and <c>;</c>
    /// (a value that is not the translation of one expression, such as a getter call or an operation on temporaries);
    /// <c>auto&amp;&amp;</c> when <paramref name="reference"/>.
    /// </summary>
    public static int BeginDeclaration(ref TranspileContext context, bool reference = false)
    {
        context.Emitter.Writer.Append(reference ? "auto&&" : "auto");
        return AppendDeclaredName(ref context);
    }

    /// <summary>
    /// Writes the start of the declaration of a temporary, <c>&lt;type&gt; __curius_seq_&lt;n&gt; = </c>, and returns
    /// <c>n</c>; the caller writes the value and <c>;</c>. The type is written as <see cref="DeclareTemp"/> writes it:
    /// <paramref name="type"/> when it has a C++ type that is not an enum, <c>auto</c> otherwise, <c>auto&amp;&amp;</c>
    /// for a <paramref name="reference"/>.
    /// </summary>
    public static int BeginDeclaration(ref TranspileContext context, ITypeSymbol? type, bool reference = false)
    {
        if (!reference && type is not { TypeKind: TypeKind.Enum } && TypeMapping.HasDirectCppType(type))
        {
            // A SharedMemory<T> temporary is the T* that a local holds, not the CPU wrapper type (#2295)
            context.Emitter.Dialect.AppendType(ref context, type);
        }
        else
        {
            context.Emitter.Writer.Append(reference ? "auto&&" : "auto");
        }

        return AppendDeclaredName(ref context);
    }

    /// <summary>
    /// Writes <c>&lt;type&gt; __curius_seq_&lt;n&gt; = </c> and returns <c>n</c>; the caller writes the value and
    /// <c>;</c>. The temporary has <paramref name="type"/> whatever the type of the value, so that C++ converts it as
    /// C# does (a <c>Nullable&lt;short&gt;</c> to <c>Nullable&lt;int&gt;</c>).
    /// </summary>
    public static int BeginTypedDeclaration(ref TranspileContext context, ITypeSymbol type)
    {
        context.Emitter.Dialect.AppendType(ref context, type);
        return AppendDeclaredName(ref context);
    }

    /// <summary>Writes <c>auto __curius_seq_&lt;n&gt; = __curius_seq_&lt;source&gt;;</c> (a read of a location) and returns <c>n</c>.</summary>
    public static int DeclareCopy(ref TranspileContext context, int source)
    {
        context.Emitter.Writer.Append("auto");
        var temp = AppendDeclaredName(ref context);
        AppendTempName(context.Emitter.Writer, source);
        context.Emitter.Writer.AppendLine(";");
        return temp;
    }

    /// <summary>Writes <c>__curius_seq_&lt;temp&gt;</c>.</summary>
    public static void AppendTempName(SourceWriter writer, int temp) =>
        writer.Append($"{CuriusInternalNames.Lowering.SequenceTempPrefix}{temp}");

    // " __curius_seq_<n> = " with the next number of the method
    private static int AppendDeclaredName(ref TranspileContext context)
    {
        var temp = context.Emitter.SequenceTempCounter++;
        context.Emitter.Writer.Append(' ');
        AppendTempName(context.Emitter.Writer, temp);
        context.Emitter.Writer.Append(" = ");
        return temp;
    }

    /// <summary>
    /// Starts the arguments of a call (or of a brace initialization, when <paramref name="isCall"/> is
    /// <see langword="false"/>) whose arguments, in the written order, are <paramref name="arguments"/>: when two of
    /// them interfere, or <paramref name="spillAll"/> (they are passed in another order than written), writes the
    /// operands and the start of the lambda that passes them (<see cref="SequencedOperands"/>). The caller then writes
    /// the call, emitting each argument with <see cref="CallSequence.AppendArgument"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="receiver"/> is the receiver of an instance call, which C++ evaluates before the arguments. The
    /// moved arguments would be evaluated first, so the call is left as it is when one of them interferes with the
    /// receiver. <paramref name="call"/> is the call node, which an omitted argument with caller information reads;
    /// a call without written arguments has no argument to find it through.
    /// </remarks>
    public static CallSequence BeginCall(ref TranspileContext context, SyntaxNode? call,
        SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol? callee, ExpressionSyntax? receiver, bool spillAll,
        bool isCall = true) =>
        BeginCallCore(ref context, call, default, arguments, callee, spillAll, isCall, instanceReceiver: receiver);

    /// <summary>
    /// Whether <see cref="BeginCall"/> would leave the arguments of an instance call on <paramref name="receiver"/> in the
    /// order C++ picks: two arguments interfere, and an argument, moved into a temporary or not, interferes with the
    /// receiver, which the call evaluates after the temporaries and nvcc not always before the rest. A call on a copy of
    /// its receiver has no such limit: the copy is the first temporary (<see cref="BeginReceiverCall"/> with
    /// <see cref="ReceiverForm.Copy"/>).
    /// </summary>
    public static bool LeavesArgumentsUnsequenced(ExpressionSyntax receiver,
        SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol? callee, SemanticModel model)
    {
        if (arguments.Count < 2)
        {
            return false;
        }

        var effects = ArrayPool<ExpressionEffects>.Shared.Rent(arguments.Count);
        try
        {
            var effectsSpan = effects.AsSpan(0, arguments.Count);
            CollectCallEffects(default, arguments, callee, model, effectsSpan);
            var last = LastSpilledOperand(effectsSpan);
            return last >= 0 && InterferesWithReceiver(receiver, effectsSpan, arguments.Count - 1, model);
        }
        finally
        {
            ArrayPool<ExpressionEffects>.Shared.Return(effects, clearArray: true);
        }
    }

    /// <summary>
    /// Starts a call in reduced extension form (<c>receiver.M(arguments)</c>) that C++ emits as a static call
    /// (<c>M(receiver, arguments)</c>): when the receiver and arguments (or two arguments) interfere, writes them
    /// in the C# evaluation order (receiver first, then arguments left-to-right) and the start of the lambda that passes them.
    /// The caller then writes the call, emitting the receiver with <see cref="CallSequence.AppendReceiver(ExpressionSyntax, bool, ref TranspileContext)"/> and each
    /// argument with <see cref="CallSequence.AppendArgument"/>.
    /// </summary>
    public static CallSequence BeginExtensionCall(
        ref TranspileContext context,
        SyntaxNode call,
        ExpressionSyntax? receiver,
        IParameterSymbol? receiverParameter,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol? callee)
    {
        if (receiver == null)
        {
            return BeginCall(ref context, call, arguments, callee, receiver: null, spillAll: false);
        }

        var byReference = receiverParameter is { RefKind: not RefKind.None };
        var plan = new ReceiverPlan(
            byReference ? ReceiverForm.Address : ReceiverForm.Value,
            receiver,
            default,
            CopyType: null,
            ReadOnlyCallee: receiverParameter?.RefKind is not RefKind.Ref,
            IsExtensionReceiver: true,
            ValueType: receiverParameter?.Type);
        return BeginReceiverCall(ref context, call, in plan, arguments, callee);
    }

    /// <summary>
    /// Starts a call whose receiver is planned by <see cref="ReceiverPlanner"/> and emitted as the first argument of a
    /// free C++ function (<c>M(receiver, arguments)</c>).
    /// </summary>
    public static CallSequence BeginReceiverCall(
        ref TranspileContext context,
        SyntaxNode call,
        scoped in ReceiverPlan receiver,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol? callee) =>
        receiver.HasSequencedOperand
            ? BeginCallCore(ref context, call, in receiver, arguments, callee, spillAll: false, isCall: true,
                instanceReceiver: null)
            : BeginCall(ref context, call, arguments, callee, receiver: null, spillAll: false);

    /// <summary>
    /// Evaluates every argument of a call of <paramref name="callee"/> into a temporary, in the written order, inside a
    /// lambda that the caller has opened (<c>&lt;P&gt; __curius_seq_&lt;n&gt; = &lt;argument&gt;;</c>), for a call that must
    /// do something between its arguments and the call itself (<see cref="UnalignedReceiverEmitter"/>). The caller writes
    /// the call with <see cref="CallSequence.AppendArgument"/>; disposing the sequence writes nothing.
    /// </summary>
    public static CallSequence DeclareArguments(ref TranspileContext context,
        SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol callee)
    {
        // One per argument, then one per parameter that the call may omit (CallSequence.AppendOmittedArgument)
        var temps = RentTemps(arguments.Count + callee.Parameters.Length);
        for (var i = 0; i < arguments.Count; i++)
        {
            // [WHY] An out discard evaluates nothing; the argument passes the address of its storage
            // (DiscardOutArgument), which a temporary of the bare _ would not name
            if (context.Query.SemanticModel.GetSafeOperation(arguments[i].Expression) is IDiscardOperation)
            {
                continue;
            }

            temps[i] = DeclareArgument(ref context, arguments[i], callee.FindParameter(arguments, i));
        }

        return new CallSequence(arguments, temps);
    }

    private static CallSequence BeginCallCore(
        ref TranspileContext context,
        SyntaxNode? call,
        scoped in ReceiverPlan receiverPlan,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol? callee,
        bool spillAll,
        bool isCall,
        ExpressionSyntax? instanceReceiver)
    {
        var count = arguments.Count;
        var hasReceiver = receiverPlan.HasSequencedOperand;
        var total = hasReceiver ? count + 1 : count;
        if (total < 2 && !spillAll)
        {
            return default;
        }

        var model = context.Query.SemanticModel;
        var effects = ArrayPool<ExpressionEffects>.Shared.Rent(total);
        try
        {
            var effectsSpan = effects.AsSpan(0, total);
            CollectCallEffects(in receiverPlan, arguments, callee, model, effectsSpan);
            if (!NeedsSequence(effectsSpan, instanceReceiver, spillAll, model))
            {
                return default;
            }

            return SequenceCall(ref context, call, in receiverPlan, arguments, callee, effectsSpan, isCall);
        }
        finally
        {
            ArrayPool<ExpressionEffects>.Shared.Return(effects, clearArray: true);
        }
    }

    private static void CollectCallEffects(
        in ReceiverPlan receiverPlan,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol? callee,
        SemanticModel model,
        Span<ExpressionEffects> effects)
    {
        var offset = 0;
        if (receiverPlan.HasSequencedOperand)
        {
            if (receiverPlan.Form == ReceiverForm.Address && receiverPlan.Expression is { } addrExpr)
            {
                effects[0] = !NeedsConversion(addrExpr, model) &&
                             RefSyntaxHelper.NeedsAddressOf(addrExpr, model)
                    ? ExpressionEffects.OfLocation(addrExpr, model)
                    : ExpressionEffects.Of(addrExpr, model);
            }
            else if (receiverPlan.Expression is { } valueExpr)
            {
                effects[0] = ExpressionEffects.Of(valueExpr, model);
            }
            else
            {
                // A copied implicit this reads memory (this) before evaluating any arguments.
                effects[0] = new ExpressionEffects(new VariableSet { Memory = true }, default);
            }

            offset = 1;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            // A converted rvalue or non-ref property passed to an in parameter is a value, copied when it is evaluated
            var parameter = callee?.FindParameter(arguments, i);
            var argument = IsPassedAsLocation(arguments[i], parameter, model)
                ? ExpressionEffects.OfLocation(arguments[i].Expression, model)
                : ExpressionEffects.Of(arguments[i].Expression, model);

            // The null check of a non-nullable array argument (ArgumentNullCheckEmitter.PlanArgument) is written around the
            // argument in the call, after every argument is evaluated
            effects[i + offset] = argument.WithThrow(
                parameter != null && ArgumentNullCheck.ChecksArgument(arguments[i].Expression, parameter, model));
        }
    }

    private static bool NeedsSequence(
        ReadOnlySpan<ExpressionEffects> effects,
        ExpressionSyntax? instanceReceiver,
        bool spillAll,
        SemanticModel model)
    {
        if (spillAll)
        {
            return true;
        }

        var last = LastSpilledOperand(effects);
        return last >= 0 &&
               (instanceReceiver == null || !InterferesWithReceiver(instanceReceiver, effects, last, model));
    }

    // Writes the operands and the start of the call over them. Every operand is moved, also one after the last that
    // interferes: the temporaries of an operand that stays in the lambda would end with it, before a reference that the
    // call returns is read. Only a value without effects (a constant, a default value, a lambda) and the variable that an
    // out argument declares stay in the call
    private static CallSequence SequenceCall(
        ref TranspileContext context,
        SyntaxNode? call,
        scoped in ReceiverPlan receiverPlan,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol? callee,
        scoped ReadOnlySpan<ExpressionEffects> effects,
        bool isCall)
    {
        var offset = receiverPlan.HasSequencedOperand ? 1 : 0;
        var movesReceiver = offset > 0 && (receiverPlan.Form != ReceiverForm.Value || !effects[0].IsEmpty);
        var parameterCount = callee?.Parameters.Length ?? 0;
        var temps = RentTemps(arguments.Count + parameterCount);

        var operandCount = movesReceiver ? 1 : 0;
        var readsReference = false;
        for (var i = 0; i < arguments.Count; i++)
        {
            var parameter = callee?.FindParameter(arguments, i);
            if (!effects[i + offset].IsEmpty || MayBeReturned(arguments[i], parameter))
            {
                temps[i] = MovedOperand;
                operandCount++;
                readsReference |= !isCall && IsByReference(arguments[i], parameter);
            }
        }

        for (var p = 0; p < parameterCount; p++)
        {
            if (isCall && callee is not null && IsOmittedByReference(callee, p, arguments))
            {
                temps[arguments.Count + p] = MovedOperand;
                operandCount++;
            }
        }

        if (operandCount < 2 && !readsReference)
        {
            // The other arguments, passed in another order than written, are constants: the order shows nowhere. A brace
            // initialization reads an argument passed by reference through its address, which only the sequence writes
            ArrayPool<int>.Shared.Return(temps);
            return default;
        }

        var operands = new SequencedOperands(context.Emitter.Writer, operandCount);
        var receiverTemp = -1;
        if (movesReceiver)
        {
            receiverTemp = operands.Next(ref context);
            AppendReceiverOperand(in receiverPlan, ref context);
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (temps[i] == MovedOperand)
            {
                temps[i] = operands.Next(ref context);
                AppendArgumentOperand(arguments[i], callee?.FindParameter(arguments, i), ref context);
            }
        }

        for (var p = 0; p < parameterCount; p++)
        {
            if (temps[arguments.Count + p] == MovedOperand && callee is not null)
            {
                temps[arguments.Count + p] = operands.Next(ref context);
                OmittedArgument.Plan(callee.Parameters[p], call, context.Query.SemanticModel,
                        isMethodCall: callee.MethodKind != MethodKind.Constructor)
                    .Append(callee.Parameters[p], ref context);
            }
        }

        operands.OpenCall(GetReturnType(callee));
        return new CallSequence(operands, arguments, temps, receiverTemp, isCall);
    }

    // The temporary of an operand that is counted and not written yet
    private const int MovedOperand = -2;

    private static int[] RentTemps(int count)
    {
        var temps = ArrayPool<int>.Shared.Rent(Math.Max(1, count));
        temps.AsSpan().Fill(-1);
        return temps;
    }

    // An in or ref readonly parameter that the call omits: its default value is a temporary that the callee may return
    private static bool IsOmittedByReference(IMethodSymbol callee, int parameterIndex,
        SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        var parameter = callee.Parameters[parameterIndex];
        if (parameter.RefKind is not (RefKind.In or RefKind.RefReadOnlyParameter) || !parameter.IsOptional)
        {
            return false;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (callee.FindParameter(arguments, i)?.Ordinal == parameter.Ordinal)
            {
                return false;
            }
        }

        return true;
    }

    // The receiver as the call writes it: an address, or a value of the parameter type. A stack array is moved as its
    // address, since the array itself would become a pointer to its first element
    private static void AppendReceiverOperand(in ReceiverPlan receiver, ref TranspileContext context)
    {
        if (receiver.Form != ReceiverForm.Value || receiver.Expression is not { } expression)
        {
            AppendReceiverInPlace(in receiver, ref context);
            return;
        }

        if (StackArrayLocals.IsStackArrayReference(expression, context.Query.SemanticModel))
        {
            context.Emitter.Writer.Append('&');
            context.Visitor.Visit(expression);
            return;
        }

        using (ConvertedTo(receiver.ValueType, ref context))
        {
            context.Visitor.Visit(expression);
        }
    }

    private static void AppendReceiverInPlace(in ReceiverPlan receiver, ref TranspileContext context)
    {
        switch (receiver.Form)
        {
            case ReceiverForm.Address:
                if (receiver.Expression != null)
                {
                    RefSyntaxHelper.TranspileAsByRefArgument(ref context, receiver.Expression);
                }

                break;

            case ReceiverForm.Copy:
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempMutableAddress);
                using (context.Emitter.Writer.Parentheses())
                {
                    if (receiver.CopyType is { } copyType)
                    {
                        context.Emitter.Dialect.AppendType(ref context, copyType);
                        using (context.Emitter.Writer.Parentheses())
                        {
                            AppendCopySource(in receiver, ref context);
                        }
                    }
                    else
                    {
                        AppendCopySource(in receiver, ref context);
                    }
                }

                break;

            case ReceiverForm.Temporary:
                if (receiver.ReadOnlyCallee)
                {
                    if (receiver.Expression is { } readOnlyTempExpr)
                    {
                        RefSyntaxHelper.TranspileAsByRefArgument(ref context, readOnlyTempExpr);
                    }

                    break;
                }

                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempMutableAddress);
                using (context.Emitter.Writer.Parentheses())
                {
                    if (receiver.Expression is { } tempExpr)
                    {
                        var needsCopy = receiver.CopyType != null &&
                                        NeedsMutableAddressCopy(tempExpr, context.Query.SemanticModel);
                        if (needsCopy && receiver.CopyType is { } tempCopyType)
                        {
                            context.Emitter.Dialect.AppendType(ref context, tempCopyType);
                            using (context.Emitter.Writer.Parentheses())
                            {
                                context.Visitor.Visit(tempExpr);
                            }
                        }
                        else
                        {
                            context.Visitor.Visit(tempExpr);
                        }
                    }
                }

                break;

            case ReceiverForm.Self:
                switch (receiver.SelfForm)
                {
                    case SelfForm.ReceiverParameter:
                        context.Emitter.Writer.Append(CuriusInternalNames.Lowering.ReceiverParameter);
                        break;
                    case SelfForm.ConstructorSelf:
                        context.Emitter.Writer.Append($"&{CuriusInternalNames.Lowering.ConstructorSelf}");
                        break;
                    default:
                        context.Emitter.Writer.Append("this");
                        break;
                }

                break;

            case ReceiverForm.Value:
            default:
                if (receiver.Expression != null)
                {
                    context.Visitor.Visit(receiver.Expression);
                }

                break;
        }
    }

    // The argument as the call writes it: an address for one passed by reference, otherwise a value of the parameter
    // type (converted when it is evaluated, as in C#), deduced for a pointer or a type without a direct C++ type
    private static void AppendArgumentOperand(ArgumentSyntax argument, IParameterSymbol? parameter,
        ref TranspileContext context)
    {
        if (IsByReference(argument, parameter))
        {
            RefSyntaxHelper.TranspileAsByRefArgument(ref context, argument.Expression);
            return;
        }

        using (ConvertedTo(parameter?.Type, ref context))
        {
            context.Visitor.Visit(argument);
        }
    }

    // static_cast<<type>>( ... ), or nothing for a type that the operand deduces: a CUDA delegate has no name to cast to,
    // and a SharedMemory<T> parameter is the pointer to the memory (T*), whatever the argument spells
    private static SourceWriterInlineScope ConvertedTo(ITypeSymbol? type, ref TranspileContext context)
    {
        if (type is null or IPointerTypeSymbol ||
            !TypeMapping.HasDirectCppType(type) ||
            type.IsSharedMemoryType() ||
            CppTypeWriter.IsSpelledAsAuto(context.Emitter.Dialect, type))
        {
            return default;
        }

        context.Emitter.Writer.Append("static_cast<");
        context.Emitter.Dialect.AppendType(ref context, type);
        context.Emitter.Writer.Append('>');
        return context.Emitter.Writer.Parentheses();
    }

    private static void AppendCopySource(in ReceiverPlan receiverPlan, ref TranspileContext context)
    {
        if (receiverPlan.IsSelf)
        {
            Rules.ExpressionRules.ThisExpressionTranspilerRule.AppendSelf(ref context);
        }
        else if (receiverPlan.Expression != null)
        {
            context.Visitor.Visit(receiverPlan.Expression);
        }
    }

    // __curius_temp_mutable_address(T&&) requires a C++ prvalue: MSVC without /permissive- deduces T=S& for a member
    // access on a prvalue (MakeHolder(10).Rw), and operator[] returns S& for element accesses (MakeBuf(10)[0]).
    // Direct prvalues like Make(7) stay unwrapped so __curius_temp_mutable_address(Make(7)) is preserved.
    private static bool NeedsMutableAddressCopy(ExpressionSyntax expression, SemanticModel model)
    {
        if (RefSyntaxHelper.NeedsTemporaryValueCopy(expression, model))
        {
            return true;
        }

        var current = expression.UnwrapParentheses();
        while (current is CheckedExpressionSyntax checkedExpression)
        {
            current = checkedExpression.Expression.UnwrapParentheses();
        }

        return current is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax;
    }

    // Whether an argument up to last interferes with the location of the receiver, which the lambda would evaluate
    // after it
    private static bool InterferesWithReceiver(ExpressionSyntax receiver, ReadOnlySpan<ExpressionEffects> effects, int last,
        SemanticModel model)
    {
        var receiverEffects = ExpressionEffects.OfLocation(receiver, model);
        for (var i = 0; i <= last && i < effects.Length; i++)
        {
            if (!effects[i].IsEmpty && receiverEffects.InterferesWith(effects[i]))
            {
                return true;
            }
        }

        return false;
    }

    // <P> __curius_seq_<n> = <argument>; where <P> is the parameter type (a value is converted when it is evaluated, as
    // in C#), auto for a pointer or a type parameter, auto&& for the location that an argument passed by reference
    // names. Any other argument passed by reference is a value, which the declaration copies
    private static int DeclareArgument(ref TranspileContext context, ArgumentSyntax argument, IParameterSymbol? parameter)
    {
        var writer = context.Emitter.Writer;
        var model = context.Query.SemanticModel;
        // [WHY] A same-type cast (in (int)x) is a value in C#, but MSVC and nvcc on Windows take static_cast<int>(x) as x
        // itself, which auto&& would bind (RefSyntaxHelper.TranspileAsByRefArgument copies it for the same reason)
        if (IsPassedAsLocation(argument, parameter, model) && RefSyntaxHelper.NamesLocation(argument.Expression, model))
        {
            writer.Append("auto&&");
        }
        // A SharedMemory<T> parameter is the pointer to the memory (T*), which auto keeps whatever the argument spells
        else if (parameter == null || parameter.Type is IPointerTypeSymbol ||
                 !TypeMapping.HasDirectCppType(parameter.Type) || parameter.Type.IsSharedMemoryType())
        {
            writer.Append("auto");
        }
        else
        {
            context.Emitter.Dialect.AppendType(ref context, parameter.Type);
        }

        var temp = AppendDeclaredName(ref context);
        if (IsByReference(argument, parameter))
        {
            // A SharedMemory<T> field is the T* itself, the location that the call takes the address of
            // (RefSyntaxHelper.TranspileAsByRefArgument)
            context.Visitor.Visit(argument.Expression);
        }
        else
        {
            context.Visitor.Visit(argument);
        }

        writer.AppendLine(";");
        return temp;
    }

    // Passed by reference: written with ref / out / in, or to an in / ref readonly parameter, which C# also accepts
    // without a modifier
    private static bool IsByReference(ArgumentSyntax argument, IParameterSymbol? parameter) =>
        argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.OutKeyword, SyntaxKind.InKeyword) ||
        parameter?.RefKind is RefKind.In or RefKind.RefReadOnlyParameter;

    // Passed by reference so that the callee may return the reference: C# does not let it return an out parameter
    private static bool MayBeReturned(ArgumentSyntax argument, IParameterSymbol? parameter) =>
        !argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && IsByReference(argument, parameter);

    private static bool IsPassedAsLocation(ArgumentSyntax argument, IParameterSymbol? parameter, SemanticModel model) =>
        IsByReference(argument, parameter) &&
        !NeedsConversion(argument.Expression, model) &&
        !RefSyntaxHelper.NeedsTemporaryValueCopy(argument.Expression, model);

    private static bool NeedsConversion(ExpressionSyntax expression, SemanticModel model)
    {
        if (!model.TryGetOriginalNode(expression, out var original, out var originalModel))
        {
            return false;
        }

        var typeInfo = originalModel.GetTypeInfo(original);
        return typeInfo.Type != null && typeInfo.ConvertedType != null && !typeInfo.Type.IsEqualTo(typeInfo.ConvertedType);
    }

    /// <summary>The lambda of a sequence: <c>([&amp;]() {</c> ... <c>return &lt;value&gt;; }())</c>.</summary>
    /// <remarks>The default value writes nothing, for a form that may or may not need the sequence.</remarks>
    public readonly ref struct SequenceScope
    {
        private readonly SourceWriter _writer;
        private readonly SourceWriterImmediatelyInvokedLambdaScope _lambda;
        private readonly bool _isOpen;

        public SequenceScope(SourceWriter writer, string? returnType = null)
        {
            _writer = writer;
            _isOpen = true;
            _lambda = writer.ImmediatelyInvokedLambda(returnType);
        }

        /// <summary>Starts the value of the sequence, after its temporaries.</summary>
        public void Return()
        {
            if (_isOpen)
            {
                _writer.Append("return ");
            }
        }

        public void Dispose()
        {
            if (!_isOpen)
            {
                return;
            }

            _writer.AppendLine(";");
            _lambda.Dispose();
        }
    }

    /// <summary>
    /// The arguments of a call started by <see cref="BeginCall"/>: either as written, or the parameters of the lambda
    /// that receives them evaluated. Disposing it closes the lambda.
    /// </summary>
    public readonly ref struct CallSequence
    {
        private readonly SequencedOperands _operands;
        private readonly SeparatedSyntaxList<ArgumentSyntax> _arguments;

        // The parameter of the lambda that holds each written argument, then each omitted parameter of the callee (-1:
        // written in the call), rented from ArrayPool
        private readonly int[]? _temps;

        // The parameter that holds the receiver (-1: written in the call, or no receiver)
        private readonly int _receiverTemp;

        // A brace initialization T{...} rather than a call: an argument passed by reference is read, not passed by
        // address. False in the default value, which emits the arguments of a call as written.
        private readonly bool _isBraces;

        // The temporaries were declared in a lambda that the caller opened and closes (DeclareArguments): the one of an
        // argument passed by reference is its location or its value, not its address
        private readonly bool _isInCallersLambda;

        public CallSequence(SequencedOperands operands, SeparatedSyntaxList<ArgumentSyntax> arguments, int[] temps,
            int receiverTemp, bool isCall)
        {
            _operands = operands;
            _arguments = arguments;
            _temps = temps;
            _receiverTemp = receiverTemp;
            _isBraces = !isCall;
        }

        // The arguments of DeclareArguments: temporaries in the caller's lambda
        internal CallSequence(SeparatedSyntaxList<ArgumentSyntax> arguments, int[] temps)
        {
            _arguments = arguments;
            _temps = temps;
            _receiverTemp = -1;
            _isInCallersLambda = true;
        }

        /// <summary>Whether the operands are evaluated before the call rather than written in it.</summary>
        public bool IsSequenced => _temps != null;

        /// <summary>
        /// Writes <paramref name="receiver"/> as the first argument of the static C++ function for an extension call:
        /// evaluated before the call, or as written (by address when <paramref name="byReference"/> is
        /// <see langword="true"/>).
        /// </summary>
        public void AppendReceiver(ExpressionSyntax receiver, bool byReference, ref TranspileContext context)
        {
            var plan = new ReceiverPlan(
                byReference ? ReceiverForm.Address : ReceiverForm.Value,
                receiver,
                default,
                CopyType: null,
                ReadOnlyCallee: !byReference,
                IsExtensionReceiver: true);
            AppendReceiver(in plan, ref context);
        }

        /// <summary>
        /// Writes the receiver that was evaluated before the call, whose address the sequence holds, as the object of a
        /// C++ member call (<c>(*__curius_seq_0).get_Item(...)</c>); <see langword="false"/>, with nothing written, when
        /// the receiver is evaluated in place.
        /// </summary>
        public bool TryAppendReceiverObject(ref TranspileContext context)
        {
            if (_temps == null || _receiverTemp < 0)
            {
                return false;
            }

            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Writer.Append('*');
                AppendTempName(context.Emitter.Writer, _receiverTemp);
            }

            return true;
        }

        /// <summary>
        /// Writes the receiver described by <paramref name="receiver"/> as the first argument of the static C++
        /// function for a struct instance device call or a reduced extension call.
        /// </summary>
        public void AppendReceiver(in ReceiverPlan receiver, ref TranspileContext context)
        {
            if (_temps != null && _receiverTemp >= 0)
            {
                // A stack array is moved as its address
                context.Emitter.Writer.AppendIf(
                    receiver is { Form: ReceiverForm.Value, Expression: { } expression } &&
                    StackArrayLocals.IsStackArrayReference(expression, context.Query.SemanticModel),
                    "*");
                AppendTempName(context.Emitter.Writer, _receiverTemp);
                return;
            }

            AppendReceiverInPlace(in receiver, ref context);
        }

        /// <summary>
        /// Writes <paramref name="argument"/> as the argument of <paramref name="parameter"/>: evaluated before
        /// the call, or as the call rules write it.
        /// </summary>
        public void AppendArgument(ArgumentSyntax argument, IParameterSymbol? parameter, ref TranspileContext context,
            bool convertToParameter = false)
        {
            var byReference = IsByReference(argument, parameter);
            if (TryGetTemp(argument, out var temp))
            {
                context.Emitter.Writer.AppendIf(_isBraces && byReference, "*");
                context.Emitter.Writer.AppendIf(
                    _isInCallersLambda && byReference &&
                    RefSyntaxHelper.NeedsAddressOf(argument.Expression, context.Query.SemanticModel),
                    "&");
                AppendTempName(context.Emitter.Writer, temp);
                return;
            }

            if (!_isBraces && parameter?.RefKind is RefKind.In or RefKind.RefReadOnlyParameter)
            {
                // [WHY] An in or ref readonly parameter is a pointer in C++, as a ref parameter is, and C# accepts its
                // argument with in, ref or no modifier; the C++ argument is the address whichever was written.
                RefSyntaxHelper.TranspileAsByRefArgument(ref context, argument.Expression);
                return;
            }

            // [WHY] Also in a brace initialization, which rejects a narrowing conversion that C# makes implicitly (#897)
            if (convertToParameter && !byReference && parameter?.Type is { } parameterType)
            {
                ArithmeticConversionsEmitter.AppendArgument(argument, parameterType, ref context);
                return;
            }

            context.Visitor.Visit(argument);
        }

        /// <summary>
        /// Writes <paramref name="omitted"/>, the argument of <paramref name="parameter"/>, which the call omits: its
        /// address when it was evaluated before the call, or the value itself.
        /// </summary>
        public void AppendOmittedArgument(IParameterSymbol parameter, OmittedArgument omitted,
            ref TranspileContext context)
        {
            if (_temps is { } temps && temps[_arguments.Count + parameter.Ordinal] is >= 0 and var temp)
            {
                AppendTempName(context.Emitter.Writer, temp);
                return;
            }

            omitted.Append(parameter, ref context);
        }

        private bool TryGetTemp(ArgumentSyntax argument, out int temp)
        {
            temp = -1;
            if (_temps == null)
            {
                return false;
            }

            var index = _arguments.IndexOf(argument);
            if (index < 0)
            {
                return false;
            }

            temp = _temps[index];
            return temp >= 0;
        }

        public void Dispose()
        {
            if (_temps == null)
            {
                return;
            }

            if (!_isInCallersLambda)
            {
                _operands.Dispose();
            }

            ArrayPool<int>.Shared.Return(_temps);
        }
    }
}
