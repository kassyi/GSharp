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
    /// <param name="members">The members of the cycle: the nodes from which a jump back is reached.</param>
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
        ImmutableHashSet<FlowNode> members,
        FlowNode headerNode,
        FlowNode backTarget,
        Func<StatementSyntax, bool> isInRange)
    {
        var canReturn = CanReturnToStart(flow, members, headerNode, backTarget, isInRange);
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

    // The members, and the nodes of the range that reach the start of the loop through its start node. The members come
    // from a walk back from the jumps, which stops at the start node: when that node is an inner loop (a labeled while or
    // for loop), the body of the inner loop comes back to it too, and it is not a place where lanes leave.
    private static ImmutableHashSet<FlowNode> CanReturnToStart(
        StatementFlow flow,
        ImmutableHashSet<FlowNode> members,
        FlowNode headerNode,
        FlowNode backTarget,
        Func<StatementSyntax, bool> isInRange)
    {
        var reaching = members.ToBuilder();
        var queue = new Queue<FlowNode>();
        reaching.Add(headerNode);
        queue.Enqueue(headerNode);
        if (reaching.Add(backTarget))
        {
            queue.Enqueue(backTarget);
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

    // The flow graph has a node for a block of its own; the gate is where the lanes arrive, its first statement, through
    // nested blocks (null for an empty one). The back-only branch gates of CyclePlan are matched against these by identity.
    internal static StatementSyntax? FirstStatementOf(StatementSyntax destination)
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
