namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Decides the indexer of a <c>System.Numerics</c> vector (<c>Vector2</c>, <c>Vector3</c>, <c>Vector4</c>) read or
/// assigned in device code (<c>v[1]</c>, <c>w[2] = 5f</c>): the vector is a C++ struct of components (<c>float3</c>)
/// that has no subscript, so the access is GSH0109, as the operators and the methods of the same types are.
/// </summary>
/// <remarks>
/// [WHY] A property accessor is never a call the classifier looks at (<see cref="CallTargetClassifier.ClassifyMethod"/>
/// leaves every method that is not <see cref="MethodKind.Ordinary"/>), and the element access is written as a C++
/// subscript, which the dialect does not define for the vector; the build of the generated C++ failed without a G#
/// diagnostic. Only the three vectors whose component arrays the dialect maps to <c>float2</c>, <c>float3</c> and
/// <c>float4</c> are decided here; <c>Vector&lt;T&gt;</c>, <c>Quaternion</c> and <c>Matrix4x4</c> are not. The
/// transpiler (<c>ElementAccessExpressionTranspilerRule</c>) and the analyzer (<c>CallTargetRule</c>) ask this class,
/// so the decision exists once.
/// </remarks>
internal static class UnmappedVectorIndexer
{
    /// <summary>
    /// The GSH0109 plan of the element access <paramref name="node"/> when it is the indexer of a
    /// <c>System.Numerics</c> vector; otherwise <see langword="null"/>. The message names the accessor that C# calls: the
    /// setter when <paramref name="node"/> is assigned, the getter otherwise.
    /// </summary>
    public static CallTargetPlan? Classify(ElementAccessExpressionSyntax node, SemanticModel model,
        ITranspilerDialect dialect)
    {
        if (model.GetSymbol(node) is not IPropertySymbol { IsIndexer: true, IsStatic: false } indexer ||
            indexer.ContainingType is not { } vector ||
            !vector.IsSystemNumericsVector() ||
            // The G# vectors (Kassyi.GSharp.Core: Float3, Int2, ...) are vectors of this check too, and define
            // their own device members
            vector.ContainingNamespace.IsCoreNamespace())
        {
            return null;
        }

        using var text = new SourceWriter();
        text.Append(vector.Name).Append(".this[");
        for (var i = 0; i < indexer.Parameters.Length; i++)
        {
            text.AppendIf(i > 0, ", ");
            text.Append(IteratorTypeResolver.FormatType(indexer.Parameters[i].Type));
        }

        text.Append("].").Append(PropertyAccessorCall.IsAssignmentTarget(node) ? "set" : "get");
        return new CallTargetPlan(CallTargetKind.Unmapped, text.ToString(), Dialect: dialect.Name);
    }
}
