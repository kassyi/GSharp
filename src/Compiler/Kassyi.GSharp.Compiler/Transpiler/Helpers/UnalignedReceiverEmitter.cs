namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes a call on an aligned copy of an unaligned receiver (<see cref="UnalignedReceiver"/>), inside a lambda the
/// caller opens:
/// <code>
/// auto&amp;&amp; __gsharp_seq_0 = &lt;aligned struct&gt;;   // Bind
/// &lt;the arguments or the value, into temporaries&gt;
/// auto __gsharp_seq_2 = __gsharp_unaligned_store_back&lt;std::remove_reference_t&lt;decltype(__gsharp_seq_0.Inner)&gt;&gt;(
///     static_cast&lt;void*&gt;(&amp;__gsharp_seq_0.Inner));                        // BeginCall
/// auto&amp;&amp; __gsharp_seq_3 = __gsharp_seq_2.__gsharp_value();             // the copy, which the receiver now writes
/// &lt;the call on __gsharp_seq_3&gt;;
/// __gsharp_seq_2.__gsharp_store();                                        // EndCall
/// </code>
/// A call that cannot change the copy is made on
/// <c>auto __gsharp_seq_2 = __gsharp_unaligned_copy&lt;...&gt;(static_cast&lt;const void*&gt;(&amp;&lt;location&gt;));</c>
/// instead, without a guard. Nothing but the call runs between
/// the copy and the store back, so the copy is taken after everything C# evaluates before the call and is seen by
/// everything C# evaluates after it. The store writes only the bytes the call changed: C# writes only the fields a call
/// assigns, so a field of the same struct that another thread writes during the call keeps that thread's value. The
/// guard stores at the latest when it is destroyed, so a failed check that throws on a CPU path keeps the changes made
/// before it, as C# does.
/// </summary>
internal static class UnalignedReceiverEmitter
{
    /// <summary>
    /// Plans a struct instance device function call (or a reduced <c>ref this</c> / <c>in this</c> extension call)
    /// whose receiver is a variable passed by address, or a readonly variable that C# copies for a callee that is not
    /// <c>readonly</c>.
    /// </summary>
    public static bool TryPlanCall(InvocationExpressionSyntax node, IMethodSymbol callee, in ReceiverPlan receiver,
        ref TranspileContext context, out UnalignedReceiver plan)
    {
        plan = default;
        return receiver.Form is ReceiverForm.Address or ReceiverForm.Copy &&
               receiver.Expression is { } expression &&
               UnalignedReceiver.TryPlanCall(expression, callee, node.ArgumentList.Arguments,
                   isDefensiveCopy: receiver.Form == ReceiverForm.Copy, readOnlyCallee: receiver.ReadOnlyCallee,
                   context.Query.SemanticModel, context.Emitter.Dialect, HasSelf(ref context), out plan);
    }

    /// <summary>
    /// Plans a read of <paramref name="property"/> through its getter on <paramref name="receiver"/>, a readonly variable
    /// that C# copies when <paramref name="isDefensiveCopy"/>.
    /// </summary>
    public static bool TryPlanGetter(ExpressionSyntax receiver, IPropertySymbol property, bool isDefensiveCopy,
        ref TranspileContext context, out UnalignedReceiver plan) =>
        UnalignedReceiver.TryPlanGetter(receiver, property, isDefensiveCopy, context.Query.SemanticModel,
            context.Emitter.Dialect, HasSelf(ref context), out plan);

    /// <summary>
    /// Plans a setter call (or, when <paramref name="readsFirst"/>, the getter and setter calls of a compound assignment
    /// or step) of the property that <paramref name="target"/> names, on its receiver.
    /// </summary>
    public static bool TryPlanSetter(ExpressionSyntax target, bool readsFirst, ref TranspileContext context,
        out UnalignedReceiver plan)
    {
        plan = default;
        return target.UnwrapParentheses() is MemberAccessExpressionSyntax { Expression: var receiver } &&
               PropertyAccessorCall.GetTargetProperty(target, context.Query.SemanticModel) is { } property &&
               UnalignedReceiver.TryPlanSetter(receiver, property, readsFirst, context.Query.SemanticModel,
                   context.Emitter.Dialect, HasSelf(ref context), out plan);
    }

    /// <summary>Binds the aligned struct around the receiver: <c>auto&amp;&amp; __gsharp_seq_&lt;n&gt; = &lt;struct&gt;;</c>.</summary>
    public static EvaluationOrder.LocationTemp Bind(ref TranspileContext context, in UnalignedReceiver plan)
    {
        var location = EvaluationOrder.DeclareLocation(ref context, plan.Receiver, bindsMemberFunctionSelf: true);
        if (location.Path is null)
        {
            throw new InvalidOperationException(
                "G#: internal error: an unaligned receiver was bound itself (please report this G# bug).");
        }

        return location;
    }

    /// <summary>
    /// Copies the receiver out of <paramref name="location"/>
    /// (<c>auto __gsharp_seq_&lt;n&gt; = __gsharp_unaligned_copy&lt;...&gt;(static_cast&lt;const void*&gt;(&amp;&lt;location&gt;));</c>) and
    /// makes the receiver write the copy until <see cref="EndCall"/>. When the call may change the copy, the copy is held by the guard of the store
    /// back, which also keeps the bytes as they were.
    /// </summary>
    /// <remarks>
    /// [WHY] Not <c>auto __gsharp_seq_&lt;n&gt; = &lt;location&gt;;</c>: nvcc (13.4) copy-constructs a struct member of a
    /// packed struct with loads of the struct's own alignment when the packed struct is <c>const</c> (an <c>in</c>
    /// parameter, <c>this</c> of a <c>const</c> member function), which is CUDA error 716 at an odd offset.
    /// </remarks>
    public static CallCopy BeginCall(ref TranspileContext context, in UnalignedReceiver plan,
        in EvaluationOrder.LocationTemp location)
    {
        var writer = context.Emitter.Writer;
        if (!plan.WritesBack)
        {
            var copy = EvaluationOrder.BeginDeclaration(ref context);
            writer.Append(GSharpInternalNames.Prelude.UnalignedCopy);
            AppendTypeAndAddress(ref context, in location, "const void*");

            writer.AppendLine(";");
            context.Emitter.SpilledExpressions[plan.Receiver] = copy;
            return new CallCopy(copy, Guard: -1);
        }

        // [WHY] The guard holds the bytes as they were and the copy, both filled by memcpy: a copy of a T may leave the
        // padding bytes undetermined, and the store back compares every byte
        var guard = EvaluationOrder.BeginDeclaration(ref context);
        writer.Append(GSharpInternalNames.Prelude.UnalignedStoreBack);
        AppendTypeAndAddress(ref context, in location, "void*");

        writer.AppendLine(";");
        var value = EvaluationOrder.BeginDeclaration(ref context, reference: true);
        EvaluationOrder.AppendTempName(writer, guard);
        writer.Append($".{GSharpInternalNames.Prelude.UnalignedValue}()");
        writer.AppendLine(";");
        context.Emitter.SpilledExpressions[plan.Receiver] = value;
        return new CallCopy(value, guard);
    }

    /// <summary>
    /// Writes <c>&lt;std::remove_reference_t&lt;decltype(&lt;location&gt;)&gt;&gt;(static_cast&lt;&lt;addressType&gt;&gt;(&amp;&lt;location&gt;))</c>:
    /// the struct type and the address of the location, passed on as a <c>void*</c> (a <c>const void*</c> for a read).
    /// </summary>
    /// <remarks>
    /// [WHY] Not a <c>T*</c> or a <c>T&amp;</c> parameter: a pointer or reference to a <c>T</c> at an address that the
    /// alignment of <c>T</c> does not divide is undefined behavior in C++, and a compiler may assume that alignment for
    /// the <c>memcpy</c> that reads it.
    /// [WHY] <c>static_cast</c>, not a C-style cast: it cannot remove <c>const</c>, so a store back planned on a
    /// <c>const</c> location is a C++ compile error instead of a write into a <c>const</c> object.
    /// The location is always an unparenthesized member access (<see cref="Bind"/>), so the unevaluated
    /// <c>decltype</c> names the member's declared type without the cv-qualifiers of the object. Writing the location
    /// twice only writes text: <see cref="EvaluationOrder.AppendLocation"/> declares no temporary.
    /// </remarks>
    private static void AppendTypeAndAddress(ref TranspileContext context, in EvaluationOrder.LocationTemp location,
        string addressType)
    {
        var writer = context.Emitter.Writer;
        writer.Append("<std::remove_reference_t<decltype(");
        EvaluationOrder.AppendLocation(ref context, in location);
        writer.Append(")>>");
        using (writer.Parentheses())
        {
            writer.Append("static_cast<").Append(addressType).Append(">(&");
            EvaluationOrder.AppendLocation(ref context, in location);
            writer.Append(')');
        }
    }

    /// <summary>
    /// Ends the call that <see cref="BeginCall"/> began: stores back the bytes the call changed
    /// (<c>__gsharp_seq_&lt;guard&gt;.__gsharp_store();</c>) when the plan writes back, with the <c>;</c> only when
    /// <paramref name="terminate"/> (the lambda that ends after it writes the last one).
    /// </summary>
    public static void EndCall(ref TranspileContext context, in UnalignedReceiver plan, in CallCopy call,
        bool terminate = true)
    {
        context.Emitter.SpilledExpressions.Remove(plan.Receiver);
        if (call.Guard < 0)
        {
            return;
        }

        EvaluationOrder.AppendTempName(context.Emitter.Writer, call.Guard);
        context.Emitter.Writer.Append($".{GSharpInternalNames.Prelude.UnalignedStore}()");
        context.Emitter.Writer.AppendLineIf(terminate, ";");
    }

    /// <summary>The temporaries of a call that <see cref="BeginCall"/> began.</summary>
    /// <param name="Copy">The copy the call is made on.</param>
    /// <param name="Guard">The guard of the store back, or -1 when the call does not write back.</param>
    public readonly record struct CallCopy(int Copy, int Guard);

    /// <summary>
    /// Starts a read of a property through its getter on the copy, inside the lambda <paramref name="lambda"/> it
    /// opens: <c>([&amp;]() { &lt;bind&gt; &lt;copy&gt; return </c>, or <c>auto __gsharp_seq_&lt;r&gt; = </c> when the getter may
    /// change its receiver. The caller writes the read, in which the receiver writes the copy, and calls
    /// <see cref="EndGetter"/>.
    /// </summary>
    public static GetterCall BeginGetter(ref TranspileContext context, in UnalignedReceiver plan,
        out SourceWriterImmediatelyInvokedLambdaScope lambda)
    {
        var writer = context.Emitter.Writer;
        lambda = writer.ImmediatelyInvokedLambda();
        var location = Bind(ref context, in plan);
        var copy = BeginCall(ref context, in plan, in location);
        var result = -1;
        if (plan.WritesBack)
        {
            result = EvaluationOrder.BeginDeclaration(ref context);
        }
        else
        {
            writer.Append("return ");
        }

        return new GetterCall(location, copy, result);
    }

    /// <summary>
    /// Ends the read that <see cref="BeginGetter"/> started: <c>;</c>, the store back and <c>return</c> of the value
    /// when the getter may change its receiver, and the end of the lambda.
    /// </summary>
    public static void EndGetter(ref TranspileContext context, in UnalignedReceiver plan, in GetterCall call,
        SourceWriterImmediatelyInvokedLambdaScope lambda)
    {
        var writer = context.Emitter.Writer;
        writer.AppendLine(";");
        var copy = call.Copy;
        EndCall(ref context, in plan, in copy);
        if (call.Result >= 0)
        {
            writer.Append("return ");
            EvaluationOrder.AppendTempName(writer, call.Result);
            writer.AppendLine(";");
        }

        lambda.Dispose();
    }

    /// <summary>The temporaries of a getter call started by <see cref="BeginGetter"/>.</summary>
    /// <param name="Location">The bound struct around the receiver.</param>
    /// <param name="Copy">The copy of the receiver.</param>
    /// <param name="Result">The value read, or -1 when it is returned as it is read.</param>
    public readonly record struct GetterCall(EvaluationOrder.LocationTemp Location, CallCopy Copy, int Result);

    // this of a struct body can be bound: __gsharp_self, (*__gsharp_this), or (*this) in a member function of the struct
    // being written
    private static bool HasSelf(ref TranspileContext context) =>
        context.Emitter.StructSelf.Type is not null || context.Emitter.CurrentStructType is not null;
}
