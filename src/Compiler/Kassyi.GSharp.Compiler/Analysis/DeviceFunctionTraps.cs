using Kassyi.GSharp.Compiler.Analysis.Checks;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Whether a call of a <c>[GpuDeviceFunction]</c>, a struct constructor or member, or an intrinsic may raise a run-time
/// error that C# defines (an exception), so that <see cref="ExpressionTraps"/> counts the call as a check only when its
/// callee may throw.
/// </summary>
/// <remarks>
/// <para>
/// A function with a body is classified by walking its operations: it may throw when it holds a <c>throw</c>, an
/// operation that <see cref="ExpressionTraps"/> counts as a trap (an array element, a member read through a reference
/// that may be null, an integer division by a divisor that may be zero, a checked operation ...), the miss of a switch
/// expression, a <c>foreach</c> over an array that may be null or over anything else (its enumerator is not followed),
/// a call of a function that may throw, a read of a property whose getter may throw, or an operation this class does
/// not know (the default is that it may throw). A statement alone raises nothing; the expressions in it are counted.
/// The body of a lambda or local function counts as part of the function around it, as
/// <see cref="DeviceFunctionEffects"/> does. A function in a call cycle may throw.
/// </para>
/// <para>
/// A function without a body is classified by its declaration (<see cref="ImportedDeviceFunctionTraps"/>): by the
/// record of its assembly, or by the declaration.
/// </para>
/// <para>
/// [WHY] Every result is cached, also those found while another function is being classified: a function only gets a
/// result that depends on the walk when it is in a cycle, and every function in a cycle may throw whichever is queried
/// first, so the cache does not depend on the order of the queries.
/// </para>
/// </remarks>
internal static class DeviceFunctionTraps
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_mayThrow = new();

    // The functions whose body this thread is walking, to find a call cycle: the walk goes through ExpressionTraps,
    // which has no place to carry the set
    [ThreadStatic]
    private static HashSet<IMethodSymbol>? t_visiting;

    /// <summary>
    /// Whether a call of <paramref name="callee"/> may raise an exception: the callee may throw
    /// (<see cref="MayThrow"/>), or the call checks an argument that the callee reads without a check
    /// (<see cref="ArgumentNullCheck"/>, G#'s one check that is earlier than C#'s).
    /// </summary>
    public static bool CallMayThrow(IMethodSymbol callee, Compilation compilation)
    {
        // The method as the caller names it: the static method of a reduced extension call, type arguments kept
        var called = callee.ReducedFrom ?? callee;
        return NonNullProof.ChecksArguments(called) || MayThrow(called, compilation);
    }

    /// <summary>Whether running the body of <paramref name="method"/> may raise an exception.</summary>
    public static bool MayThrow(IMethodSymbol method, Compilation compilation)
    {
        var definition = DeviceFunctionEffects.GetDefinition(method);
        var cache = s_mayThrow.For(compilation);
        if (cache.TryGetValue(definition, out var cached))
        {
            return cached;
        }

        var visiting = t_visiting ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        if (!visiting.Add(definition))
        {
            return true;
        }

        try
        {
            var mayThrow = DeviceFunctionBodies.TryGet(definition, compilation, out var bodies)
                ? BodiesMayThrow(bodies, compilation)
                : ImportedDeviceFunctionTraps.MayThrow(definition, compilation);
            return cache.GetOrAdd(definition, mayThrow);
        }
        finally
        {
            visiting.Remove(definition);
        }
    }

    private static bool BodiesMayThrow(ImmutableArray<SyntaxNode> bodies, Compilation compilation)
    {
        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            if (GetOperation(body, model) is not { } operation || OperationMayThrow(operation))
            {
                return true;
            }
        }

        return false;
    }

    // The operation that runs. The clause itself, not its expression: Roslyn hangs the implicit conversion to the return
    // or member type (a user-defined operator among them) above the expression, so the expression alone misses it
    private static IOperation? GetOperation(SyntaxNode body, SemanticModel model) => model.GetOperation(body);

    private static bool OperationMayThrow(IOperation operation)
    {
        if (MayThrowItself(operation))
        {
            return true;
        }

        foreach (var child in operation.ChildOperations)
        {
            if (OperationMayThrow(child))
            {
                return true;
            }
        }

        return false;
    }

    // The operation itself, not its operands
    private static bool MayThrowItself(IOperation operation) => operation switch
    {
        IThrowOperation => true,
        // ?? converts the value of its left operand with a conversion that is not a child operation
        ICoalesceOperation { ValueConversion.MethodSymbol: not null } => true,
        _ when IsStructural(operation) => false,
        IForEachLoopOperation loop => ForEachMayThrow(loop),
        ISwitchExpressionOperation expression => !HasIrrefutableArm(expression),
        // A property with a getter of its own runs the getter: it may throw when the getter may (a computed property
        // of a struct, or a static one with a body; the getter of Nullable<T>.Value, which has no record, may), or
        // when the receiver is a null reference
        IPropertyReferenceOperation { Property: { GetMethod: { } getter } property } reference
            when ExpressionTraps.IsComputedProperty(property) && !ExpressionTraps.IsTrapFreeProperty(property) &&
                 IsPlainRead(reference) =>
            ExpressionTraps.MayRaiseOnNullReceiver(reference.Instance) ||
            reference.SemanticModel?.Compilation is not { } compilation ||
            MayThrow(getter, compilation),
        _ => !ExpressionTraps.IsTrapFree(operation)
    };

    // Whether the operation only reads its value: a write runs the setter, which the getter does not tell; a ref, out or
    // in argument may be written (an in argument is read, and counted as a write here, which only errs to may-throw)
    // (a deconstruction is an assignment whose target is a tuple of the written operations)
    private static bool IsPlainRead(IOperation operation) => operation.Parent switch
    {
        IAssignmentOperation assignment => assignment.Target != operation,
        IIncrementOrDecrementOperation => false,
        IArgumentOperation argument => argument.Parameter?.RefKind is RefKind.None,
        ITupleOperation tuple => IsPlainRead(tuple),
        _ => true
    };

    // A statement, a declaration, a pattern or an expression that only chooses among its operands raises nothing; a
    // lambda and a local function raise nothing where they are written (their bodies are children, which are counted)
    private static bool IsStructural(IOperation operation) => operation is
        IBlockOperation or IExpressionStatementOperation or IVariableDeclarationGroupOperation or
        IVariableDeclarationOperation or IVariableDeclaratorOperation or IVariableInitializerOperation or
        IReturnOperation or IBranchOperation or ILabeledOperation or IEmptyOperation or IForLoopOperation or
        IWhileLoopOperation or ISwitchOperation or ISwitchCaseOperation or ISingleValueCaseClauseOperation or
        IDefaultCaseClauseOperation or IPatternCaseClauseOperation or IRelationalCaseClauseOperation or
        IRangeCaseClauseOperation or ISwitchExpressionArmOperation or IIsPatternOperation or
        IConstantPatternOperation or IDiscardPatternOperation or IDeclarationPatternOperation or
        IRelationalPatternOperation or IBinaryPatternOperation or INegatedPatternOperation or
        ITypePatternOperation or ICoalesceOperation or IConditionalAccessOperation or
        IConditionalAccessInstanceOperation or IIsTypeOperation or ITypeOfOperation or ISizeOfOperation or
        ITupleOperation or IAnonymousFunctionOperation or ILocalFunctionOperation or IDelegateCreationOperation or
        IFieldInitializerOperation or IPropertyInitializerOperation;

    // foreach over an array raises when the array is null (the check G# places, ArrayNullCheck); any other source runs
    // a GetEnumerator and MoveNext that this class does not follow. Roslyn gives the collection of a foreach over an
    // array as a conversion to IEnumerable, so the array is the operand under the implicit conversions
    private static bool ForEachMayThrow(IForEachLoopOperation loop)
    {
        var collection = loop.Collection;
        while (collection is IConversionOperation { Conversion.IsImplicit: true } conversion)
        {
            collection = conversion.Operand;
        }

        return collection is not { Type: IArrayTypeSymbol, Syntax: ExpressionSyntax source, SemanticModel: { } model } ||
               ArrayNullCheck.NeedsCheck(source, model) ||
               ElementConversionMayThrow(loop, model);
    }

    // Each element is converted to the type of the loop variable by a conversion that is no child operation: an
    // explicit one (a checked narrowing, the value of a Nullable<T>) or a user-defined one may throw
    private static bool ElementConversionMayThrow(IForEachLoopOperation loop, SemanticModel model) =>
        loop.Syntax is not CommonForEachStatementSyntax statement ||
        (model.GetForEachStatementInfo(statement).ElementConversion is { IsIdentity: false } conversion &&
         (!conversion.IsImplicit || conversion.IsUserDefined));

    // A switch expression raises when no arm matches (the trap after its last arm); an arm without a guard that
    // matches everything (_ , var x) leaves nothing to miss
    private static bool HasIrrefutableArm(ISwitchExpressionOperation expression)
    {
        foreach (var arm in expression.Arms)
        {
            if (arm.Guard is null &&
                arm.Pattern is IDiscardPatternOperation or IDeclarationPatternOperation { MatchesNull: true })
            {
                return true;
            }
        }

        return false;
    }
}
