using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Ir.Splitting;

/// <summary>
/// The parts of a location that <see cref="IrSpillPlanner"/> evaluates before a split: a location is not copied, so
/// what selects it is (Roslyn's <c>SpillSequenceSpiller</c> spills the same parts of an assignment target).
/// </summary>
/// <remarks>
/// An element C# selects before the split is also evaluated once for its checks there (<see cref="IrSpillCheck"/>), so
/// that an index out of range or a null array throws before the split, as Roslyn evaluates the receiver of
/// <c>a[i].F = await x</c> and <c>a[i].M(await x)</c> once for its exceptions. Only an array element that is the target
/// of a simple assignment, which C# checks when it stores the value, and the target of a compound assignment, which
/// its read checks, get none (<see cref="IrLocationCheck"/>).
/// <para>
/// A location that cannot be rebuilt from parts (a reference returned by a call, a property or an indexer, an inline
/// array element) is selected once into a reference on a stack (<see cref="IrSpillReference"/>), as Roslyn's
/// <c>SpillSequenceSpiller</c> spills such a location by reference; the frame of the state machine holds no reference,
/// so it leaves the statement to the syntax passes (<see cref="IrSpillFallback.LocationNotRebuildable"/>).
/// </para>
/// </remarks>
internal static class IrLocationSpills
{
    /// <summary>
    /// Plans the parts of <paramref name="location"/>, evaluated before a split: the array (unless it is a stack array)
    /// and the index of an element, the receiver of a field, the receiver and the indices of a span element; a variable
    /// has none. An element is then checked where <paramref name="check"/> says. A location that a call, a property or
    /// an inline array element selects is kept as a reference on a stack; any other location falls back
    /// (<see cref="IrSpillFallback.LocationNotRebuildable"/>).
    /// </summary>
    public static void PlanParts(IrSpillPlanner planner, IrExpression location, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps, IrLocationCheck check = IrLocationCheck.WhereSelected)
    {
        // A receiver is selected where its member is, whatever the member's own check
        var receiverCheck = check == IrLocationCheck.ByRead ? IrLocationCheck.ByRead : IrLocationCheck.WhereSelected;
        switch (location)
        {
            case IrVariableReference or IrDiscard or IrFieldReference { Receiver: null }:
                return;
            case IrElementReference element:
                if (!IrStayInPlace.IsStackArray(element.Receiver))
                {
                    // [WHY] The index runs after the array and before the split: a write of the index to the array
                    // must not move the array the element is of
                    var index = IrStayInPlace.EffectsOf(element.Index, planner.Compilation);
                    planner.PlanValueBefore(element.Receiver, context.BeforeLaterParts(index), steps);
                }

                PlanIndex(planner, element.Index, context, steps);
                AddCheck(element, check == IrLocationCheck.WhereSelected, steps);
                return;
            case IrFieldReference { Receiver: { } receiver }:
                if (IsStructValue(receiver))
                {
                    planner.Fail(IrSpillFallback.StructValueReceiverTarget);
                    return;
                }

                planner.PlanBefore(receiver, context, steps, receiverCheck);
                return;
            case IrPropertyReference { Property.IsIndexer: true, Receiver: { Type.IsRefLikeType: true } receiver }
                property:
                // [WHY] The indices run after the span and before the split: a write of the index to the span
                // variable must not move the span the element is of
                planner.PlanBefore(receiver, context.BeforeLaterParts(IndexEffects(property, planner.Compilation)),
                    steps, receiverCheck);
                foreach (var index in IrOperandLists.Of(null, property.Arguments))
                {
                    PlanIndex(planner, index, context, steps);
                }

                AddCheck(property, check != IrLocationCheck.ByRead, steps);
                return;
            case var reference when planner.Form == IrSpillForm.Stack && IsReferenceToKeep(reference) &&
                                    !planner.Holds(reference):
                // [WHY] A stack keeps a reference across the split (Roslyn's SpillSequenceSpiller spills such a location
                // by reference): the location is selected once, where C# selects it, and read or written after the split.
                // The three kinds read no field of the enclosing method, so the read-only test needs none
                steps.Add(new IrSpillReference(reference, context.Role,
                    IrReadOnlyReceivers.IsReadOnlyVariable(reference, enclosing: null), context.ForcedByConditional));
                return;
            default:
                planner.Fail(IrSpillFallback.LocationNotRebuildable);
                return;
        }
    }

    /// <summary>A location whose parts hold a split: its parts are operands like any other.</summary>
    public static void PlanHoldingSplit(IrSpillPlanner planner, IrExpression location,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        switch (location)
        {
            case IrElementReference element:
                planner.PlanOperands([element.Receiver, element.Index], IrSpillRole.TargetPart, steps);
                return;
            case IrFieldReference { Receiver: { } receiver } when IsStructValue(receiver):
                planner.Fail(IrSpillFallback.StructValueReceiverTarget);
                return;
            case IrFieldReference { Receiver: { } receiver }:
                planner.PlanOperands([receiver], IrSpillRole.TargetPart, steps);
                return;
            case IrPropertyReference { Property.IsIndexer: true, Receiver.Type.IsRefLikeType: true } property:
                planner.PlanOperands(IrOperandLists.Of(property.Receiver, property.Arguments), IrSpillRole.TargetPart,
                    steps);
                return;
            default:
                planner.Fail(IrSpillFallback.LocationNotRebuildable);
                return;
        }
    }

    // A reference that no part of a location rebuilds: what a call, a property or an indexer returns by reference, and an
    // element of an inline array
    private static bool IsReferenceToKeep(IrExpression location) => location switch
    {
        IrCall { Method: { ReturnsByRef: true } or { ReturnsByRefReadonly: true } } => true,
        IrPropertyReference { Property: { ReturnsByRef: true } or { ReturnsByRefReadonly: true } } => true,
        IrOpaqueExpression { Operation: IInlineArrayAccessOperation } => true,
        _ => false
    };

    // What the indices of a span element read and write: they run after the span, before the split
    private static ExpressionEffects IndexEffects(IrPropertyReference property, Compilation compilation)
    {
        var effects = IrOperandLists.EffectsOf(IrOperandLists.Of(null, property.Arguments), compilation);
        return IrOperandLists.Union(effects, 0, effects.Length);
    }

    // The element is checked before the split, after its parts, unless an operation after the split checks it
    private static void AddCheck(IrExpression element, bool beforeSplit, ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (beforeSplit)
        {
            steps.Add(new IrSpillCheck(element));
        }
    }

    // [WHY] A field of a struct value is not a variable in C#: the IR never makes it a location (the builder's
    // invariants), and spilling its receiver would write a copy, so such a node is not planned
    private static bool IsStructValue(IrExpression receiver) =>
        receiver is { Type.IsValueType: true, Category: IrCategory.Value };

    // [WHY] The index of a target that is not an argument of a call that splits is read once, before the split, and
    // never again: one that cannot throw and reads only what stays in place (IrStayInPlace.StaysAsIndex) gives the
    // same value after the split. The arguments of a call that splits keep the narrower rule of the syntax passes
    // until the plan replaces them.
    private static void PlanIndex(IrSpillPlanner planner, IrExpression index, in IrSpillContext context,
        ImmutableArray<IrSpillStep>.Builder steps)
    {
        if (context.Role == IrSpillRole.TargetPart && !planner.Holds(index) &&
            IrStayInPlace.StaysAsIndex(index, context.Others, context.Later, planner.Compilation))
        {
            return;
        }

        planner.PlanValueBefore(index, context, steps);
    }
}
