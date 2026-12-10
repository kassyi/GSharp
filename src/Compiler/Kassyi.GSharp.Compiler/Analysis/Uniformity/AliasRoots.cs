using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Where a struct is, through fields of structs, for an alias that assigns one of its fields or a call that takes it
/// by ref (<see cref="FieldAttachment"/>); the flow captures in <c>madeHere</c> hold a struct the method made.
/// </summary>
internal static class AliasRoots
{
    // A plain assignment to a field (or an auto-property, a key of the summary) of a struct, and where that struct is
    public static AliasRoot GetAliasRoot(IAssignmentOperation assignment, HashSet<CaptureId> madeHere)
    {
        var target = Unwrap(assignment.Target);
        return assignment is ISimpleAssignmentOperation { IsRef: false } &&
            target is IFieldReferenceOperation or IPropertyReferenceOperation { Property.IsIndexer: false } &&
            GetName(target) is { } name && MemoryValues.TryGetFieldKey(name, out _) &&
            target is IMemberReferenceOperation { Instance: { } instance }
                ? GetRoot(instance, madeHere)
                : AliasRoot.None;
    }

    // Where a struct is, through fields of structs: a local, a by-value parameter or a struct made here (Held), a ref
    // or out parameter (RefParameter), or somewhere else (None)
    public static AliasRoot GetRoot(IOperation reference, HashSet<CaptureId> madeHere)
    {
        var root = Unwrap(reference);
        while (true)
        {
            if (root.Type is not { IsValueType: true })
            {
                return AliasRoot.None;
            }

            if (root is not IFieldReferenceOperation { Instance: { } instance })
            {
                break;
            }

            root = Unwrap(instance);
        }

        return root switch
        {
            ILocalReferenceOperation { Local.IsRef: false } => AliasRoot.Held,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } => AliasRoot.Held,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => AliasRoot.RefParameter,
            IFlowCaptureReferenceOperation capture when madeHere.Contains(capture.Id) => AliasRoot.Held,
            _ => AliasRoot.None
        };
    }
}

/// <summary>Where a struct whose field an alias assigns is (<see cref="FieldAttachment"/>).</summary>
internal enum AliasRoot
{
    None,
    Held,
    RefParameter
}
