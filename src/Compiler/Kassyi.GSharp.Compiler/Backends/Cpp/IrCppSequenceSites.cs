using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Plans the error sites of a sequence in the order the syntax route plans them, before its temporaries are written.
/// </summary>
/// <remarks>
/// The syntax route plans the site of an operator when it enters it, then writes the temporaries of its operands, so
/// the sites come in the order of the operators and of the initializers they read. The temporaries of a sequence are
/// written in the order they are declared, which puts the operator over them last. A site is planned once (the same
/// site gives the same id), so planning them here in the order of the value, which reads the temporaries in operand
/// order, keeps the order of the table of the method. Without a table the place is part of the text and no order
/// shows.
/// </remarks>
internal static class IrCppSequenceSites
{
    /// <summary>Plans the sites of <paramref name="sequence"/>, and of the sequences inside it, in the order of the syntax route.</summary>
    public static void Plan(IrSequence sequence, in IrCppContext context)
    {
        if (!context.Outputs.HasErrorSiteTable)
        {
            return;
        }

        PlanSequence(sequence, [], in context);
    }

    // The value reads the temporaries and the loop walks their initializers again, so a sequence inside an initializer
    // is reached twice; planned is what keeps sequences nested n deep from being planned 2^n times
    private static void PlanSequence(IrSequence sequence, HashSet<IrSequence> planned, in IrCppContext context)
    {
        if (!planned.Add(sequence))
        {
            return;
        }

        PlanNode(sequence, sequence.Value, planned, in context);
        foreach (var statement in sequence.SideEffects)
        {
            PlanNode(sequence, statement, planned, in context);
        }
    }

    // The node, then what it holds, with a read of a temporary of the sequence replaced by its initializer
    private static void PlanNode(IrSequence owner, IrNode node, HashSet<IrSequence> planned, in IrCppContext context)
    {
        switch (node)
        {
            case IrVariableReference reference when InitializerOf(owner, reference.Variable) is { } initializer:
                PlanNode(owner, initializer, planned, in context);
                return;
            case IrSequence nested:
                PlanSequence(nested, planned, in context);
                return;
            case IrBinary { Decided.Site: { } site } binary when IrCppBinaryShapes.Of(binary) == IrCppBinaryShape.Helper:
                context.Outputs.PlanSite(site);
                break;
        }

        if (IrCppSupport.Of(node, null, context.Environment.Profile).WritesNoOperands)
        {
            return;
        }

        foreach (var child in IrNodeChildren.Of(node))
        {
            PlanNode(owner, child, planned, in context);
        }
    }

    private static IrExpression? InitializerOf(IrSequence sequence, IrVariable variable)
    {
        foreach (var statement in sequence.SideEffects)
        {
            if (statement is IrLocalDeclaration declaration && declaration.Variable == variable)
            {
                return declaration.Initializer;
            }
        }

        return null;
    }
}
