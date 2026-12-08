namespace Kassyi.GSharp.Compiler.Analysis;

// One function of a walk over the call graph and the step that called it: the path from the walk's start, read back
// through Caller
internal sealed class CallPathStep(IMethodSymbol function, CallPathStep? caller)
{
    public IMethodSymbol Function { get; } = function;

    public CallPathStep? Caller { get; } = caller;

    // Whether a walk stops at function, called from caller: the edge from the caller lies on a cycle of the type
    // parameters that makes a new construction at every turn (GenericExpansion), and a function on the path to it is a
    // construction of the same definition, so each definition is walked at least once
    public static bool StopsPolymorphicRecursion(IMethodSymbol function, CallPathStep? caller, Compilation compilation)
    {
        if (caller is null)
        {
            return false;
        }

        var definition = GenericExpansion.GetCanonicalDefinition(function);
        if (!GenericExpansion.GetExpandingCallees(GenericExpansion.GetCanonicalDefinition(caller.Function), compilation)
                .AsStackEnumerable()
                .Any(definition, static (callee, own) => callee.IsEqualTo(own)))
        {
            return false;
        }

        for (var enclosing = caller; enclosing != null; enclosing = enclosing.Caller)
        {
            if (GenericExpansion.GetCanonicalDefinition(enclosing.Function).IsEqualTo(definition))
            {
                return true;
            }
        }

        return false;
    }
}
