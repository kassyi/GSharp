using Kassyi.Curius.Compiler.Transpiler.Rules.InvocationRules.StackLinq;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The managed-only semantic rewrites: the constructs whose meaning on the managed path comes from code that Curius writes,
/// not from the C# the user wrote. <see cref="ManagedExecutionRewriter"/> rewrites a node only after this class says it
/// is one, and <c>ManagedVersionAnalysis</c> gives a device function a managed version exactly when its body (or a
/// function it calls) holds one, so the two cannot disagree (#711).
/// </summary>
/// <remarks>
/// <para>
/// The list has seven cases today:
/// <list type="bullet">
/// <item><description>an operator macro assignment (<c>c = a + b;</c> with a <c>[GpuOperatorMacro]</c> operator), whose
/// operator body throws <c>GpuOnlyException</c> and has no run-time stand-in;</description></item>
/// <item><description>a <c>StackLinqExtensions.Sum</c> call on <c>StackEnumerable&lt;TEnumerator, T&gt;</c> whose result
/// is <see cref="float"/> or <see cref="double"/> (#730), which the host <c>Sum</c> vectorized with SIMD in a different
/// addition order from the GPU loop;</description></item>
/// <item><description>a <c>Gpu.InlinePtx</c> statement (#581), which the managed path replaces with a
/// <see cref="NotSupportedException"/> throw instead of the stub's <c>GpuOnlyException</c>;</description></item>
/// <item><description>an int or long <c>/</c>, <c>%</c>, <c>/=</c> or <c>%=</c> that may divide the minimum by -1
/// (<see cref="ManagedDivision"/>, #718), where .NET throws <see cref="OverflowException"/> and Curius gives the GPU
/// result;</description></item>
/// <item><description><c>Math.DivRem</c> named as a method group, which the managed path replaces with the
/// <c>ManagedGpuContext</c> function of the same signature (<see cref="ManagedDivision.PlanDivRemMethodGroup"/>), so
/// that a delegate call gives the GPU result too;</description></item>
/// <item><description>a use of a property or an indexer of a generic struct that declares
/// <c>SharedMemory&lt;T&gt;</c> (<see cref="ManagedTypeKeyedMembers"/>, #543), which runs inside the type-key scope of
/// the closed struct so that each closed type gets its own buffer, as on CUDA;</description></item>
/// <item><description>a user-defined conversion or <c>operator true</c> of such a struct, which C# runs on the value of
/// an expression (<see cref="ManagedTypeKeyedMembers.FindOperatorScopes"/>) and runs in the same scope.</description></item>
/// </list>
/// </para>
/// <para>
/// Not on the list, because the user's C# already gives the GPU result: the respellings of <c>ManagedNameQualifier</c>,
/// the site key of a <c>SharedMemory&lt;T&gt;</c> (its caller-info constructor computes the same key), the body macros
/// (<c>Gpu.ForUnroll</c>, <c>Gpu.GridStrideLoop</c>, <c>Gpu.SingleThread</c>, which Kassyi.Curius.Core runs), intrinsics
/// whose stub forwards through the <c>managed:</c> key of the native API YAML, and barriers and warp exchanges, which
/// make a function suspend and give it a state machine. A new managed-only rewrite of the rewriter must be added here;
/// <c>ManagedRewriteConsistencyTests</c> fails otherwise.
/// </para>
/// </remarks>
internal static class ManagedRewriteClassifier
{
    /// <summary>Whether the managed path rewrites <paramref name="node"/> into code that Curius writes.</summary>
    public static bool IsSemanticRewrite(SyntaxNode node, SemanticModel semanticModel) =>
        Describe(node, semanticModel) is not null;

    /// <summary>
    /// How much the managed path needs the rewrite of <paramref name="node"/> to run what the user wrote:
    /// <see cref="ManagedCopyNeed.None"/> when it rewrites nothing there, <see cref="ManagedCopyNeed.Improves"/> for an
    /// integer division or <c>Math.DivRem</c> named as a method group, which the user's C# also runs (.NET throws
    /// <see cref="OverflowException"/> for the minimum divided by -1, and the result is not wrong otherwise), and
    /// <see cref="ManagedCopyNeed.Required"/> for every other rewrite.
    /// </summary>
    /// <remarks>
    /// [WHY] The default is <see cref="ManagedCopyNeed.Required"/>: a rewrite that a later change adds to
    /// <see cref="Describe"/> fails closed, so that the kernel that reaches it warns (CURI0134) instead of running
    /// the user's member with a wrong value.
    /// </remarks>
    public static ManagedCopyNeed NeedOf(SyntaxNode node, SemanticModel semanticModel)
    {
        if (!IsSemanticRewrite(node, semanticModel))
        {
            return ManagedCopyNeed.None;
        }

        return ManagedDivision.Plan(node, semanticModel) != null ||
               ManagedDivision.PlanDivRemMethodGroup(node, semanticModel) != null
            ? ManagedCopyNeed.Improves
            : ManagedCopyNeed.Required;
    }

    /// <summary>
    /// What the managed path rewrites <paramref name="node"/> for, as a noun phrase for a message, or
    /// <see langword="null"/> when it does not (<see cref="IsSemanticRewrite"/>).
    /// </summary>
    public static string? Describe(SyntaxNode node, SemanticModel semanticModel) => node switch
    {
        AssignmentExpressionSyntax assignment when TryGetOperatorMacro(assignment, semanticModel, out _) =>
            "an operator macro",
        InvocationExpressionSyntax invocation when IsSequentialSum(invocation, semanticModel) =>
            "a float or double StackLinq Sum",
        InvocationExpressionSyntax invocation when IsInlinePtx(invocation, semanticModel) => "Gpu.InlinePtx",
        _ when ManagedDivision.Plan(node, semanticModel) != null =>
            "an integer division or remainder, or Math.DivRem (int.MinValue / -1 is int.MinValue on the GPU and throws in C#)",
        _ when ManagedDivision.PlanDivRemMethodGroup(node, semanticModel) != null =>
            "Math.DivRem named as a method group (int.MinValue / -1 is int.MinValue on the GPU and throws in C#)",
        ExpressionSyntax use when ManagedTypeKeyedMembers.FindScopeStruct(use, semanticModel) != null =>
            "a use of a member of a generic struct that declares SharedMemory<T> (one buffer per closed type)",
        ExpressionSyntax use when ManagedTypeKeyedMembers.HasOperatorScope(use, semanticModel) =>
            "a conversion or a truth test of a generic struct that declares SharedMemory<T> (one buffer per closed type)",
        _ => null
    };

    /// <summary>
    /// The operator macro that the managed path expands at <paramref name="assignment"/>: a simple assignment statement
    /// whose right side is an operator macro with a target (<see cref="OperatorMacroResolver.TryResolve"/>). A macro
    /// that cannot be expanded (CURI0003) is left as written.
    /// </summary>
    public static bool TryGetOperatorMacro(AssignmentExpressionSyntax assignment, SemanticModel semanticModel,
        out OperatorMacroResolver.OperatorMacro macro)
    {
        macro = default;
        return assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
               assignment.Parent is ExpressionStatementSyntax &&
               OperatorMacroResolver.TryResolve(assignment, semanticModel, out macro) &&
               macro.TargetMethod != null;
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a <c>StackLinqExtensions.Sum</c> method on a
    /// <c>StackEnumerable&lt;TEnumerator, T&gt;</c> whose result is <see cref="float"/> or <see cref="double"/> (#730).
    /// </summary>
    public static bool IsSequentialSum(IMethodSymbol method) =>
        method is
        {
            Name: "Sum",
            ReturnType.SpecialType: SpecialType.System_Single or SpecialType.System_Double,
            ContainingType.Name: "StackLinqExtensions"
        } &&
        StackLinqHelper.IsStackLinqMethod(method) &&
        (method.ReducedFrom ?? method).Parameters is [{ Type.Name: "StackEnumerable" }, ..];

    /// <summary>
    /// Whether <paramref name="invocation"/> is a <c>StackLinqExtensions.Sum</c> call on a
    /// <c>StackEnumerable&lt;TEnumerator, T&gt;</c> whose result is <see cref="float"/> or <see cref="double"/> (#730).
    /// The managed path rewrites it to <c>SumSequential</c> so elements are added from start to end without SIMD
    /// reassociation, matching the GPU and native CPU loop order.
    /// </summary>
    public static bool IsSequentialSum(InvocationExpressionSyntax invocation, SemanticModel semanticModel) =>
        semanticModel.GetSymbol(invocation) is IMethodSymbol method && IsSequentialSum(method);

    /// <summary>
    /// Whether <paramref name="method"/>, called as an expression statement, is inline PTX that the CPU dialect
    /// does not support.
    /// </summary>
    public static bool IsInlinePtxStatement(IMethodSymbol method, bool isExpressionStatement) =>
        isExpressionStatement && DialectCallSupport.IsUnsupportedInlinePtx(method, HostDialects.Cpu);

    /// <summary>
    /// Whether <paramref name="invocation"/> is a <c>Gpu.InlinePtx</c> statement that the managed path replaces with a
    /// <see cref="NotSupportedException"/> throw (#581).
    /// </summary>
    public static bool IsInlinePtx(InvocationExpressionSyntax invocation, SemanticModel semanticModel) =>
        invocation.Parent is ExpressionStatementSyntax &&
        DialectCallSupport.IsUnsupportedInlinePtxCall(invocation, semanticModel, HostDialects.Cpu);
}
