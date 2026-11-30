namespace Kassyi.GSharp.Compiler.Lowering;

/// <summary>
/// The statements where lanes leave a loop: a lane leaves at the first statement it reaches that cannot come back to the
/// start of the loop, so every flow edge from a statement that can come back to a statement of the loop's range that
/// cannot ends in one.
/// </summary>
internal static class LoopExitGates
{
    /// <summary>
    /// Collects the destinations of the flow edges from a statement that can come back to the start of the loop to one
    /// that cannot, inside the loop's range.
    /// </summary>
    /// <param name="flow">The flow graph of the method body.</param>
    /// <param name="headerNode">The start of the loop.</param>
    /// <param name="backTarget">
    /// The node the jumps back lead to: the start of the loop, or the test of a <c>do</c> loop.
    /// </param>
    /// <param name="isInRange">Whether a statement belongs to the loop's range (its statement run or its body).</param>
    /// <returns>
    /// The statements to gate. A destination that is a block is replaced by the first statement of the block (the lanes
    /// arrive there); an empty block has none.
    /// </returns>
    public static ImmutableHashSet<StatementSyntax> Find(
        StatementFlow flow,
        FlowNode headerNode,
        FlowNode backTarget,
        Func<StatementSyntax, bool> isInRange)
    {
        var canReturn = CanReturnToStart(flow, headerNode, backTarget, isInRange);
        var gates = ImmutableHashSet.CreateBuilder<StatementSyntax>();
        foreach (var member in canReturn)
        {
            foreach (var successor in flow.GetSuccessors(member))
            {
                if (successor.Kind != FlowNodeKind.Statement ||
                    successor.Syntax is not StatementSyntax destination ||
                    canReturn.Contains(successor) ||
                    !isInRange(destination))
                {
                    continue;
                }

                if (FirstStatementOf(destination) is { } gate)
                {
                    gates.Add(gate);
                }
            }
        }

        return gates.ToImmutable();
    }

    // The nodes of the range that are reached from the start of the loop and reach the node the jumps back lead to. This
    // includes the body of an inner loop that shares the start node (a labeled while loop), which a walk back from the
    // jumps alone does not reach.
    private static ImmutableHashSet<FlowNode> CanReturnToStart(
        StatementFlow flow,
        FlowNode headerNode,
        FlowNode backTarget,
        Func<StatementSyntax, bool> isInRange)
    {
        var reaching = ImmutableHashSet.CreateBuilder<FlowNode>();
        var queue = new Queue<FlowNode>();
        reaching.Add(headerNode);
        if (reaching.Add(backTarget))
        {
            queue.Enqueue(backTarget);
        }
        else
        {
            queue.Enqueue(headerNode);
        }

        while (queue.Count > 0)
        {
            foreach (var predecessor in flow.GetPredecessors(queue.Dequeue()))
            {
                if (predecessor.Syntax is StatementSyntax statement &&
                    isInRange(statement) &&
                    reaching.Add(predecessor))
                {
                    queue.Enqueue(predecessor);
                }
            }
        }

        return CyclePlanner.RestrictToReachableFromHeader(flow, headerNode, reaching.ToImmutable());
    }

    // The flow graph has a node for a block of its own; the gate is where the lanes arrive, its first statement
    private static StatementSyntax? FirstStatementOf(StatementSyntax destination)
    {
        var current = destination;
        while (current is BlockSyntax block)
        {
            if (block.Statements.Count == 0)
            {
                return null;
            }

            current = block.Statements[0];
        }

        return current;
    }
}
