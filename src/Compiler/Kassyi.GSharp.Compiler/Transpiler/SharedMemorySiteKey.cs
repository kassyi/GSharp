using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Computes the compile-time key that identifies a <c>SharedMemory&lt;T&gt;</c> declaration in the CPU and managed
/// dialects.
/// </summary>
/// <remarks>
/// [WHY] On the GPU a <c>__shared__</c> variable has static storage: one buffer per declaration per block, shared by every
/// call of the function that declares it, from any call site. The CPU and managed dialects allocate shared memory at run
/// time, so they look the buffer up by this key. A key per call site, or a counter of allocations in execution order,
/// would give a callee called from two places two buffers, or give a caller and a callee the same one, and the results
/// would differ from the GPU.
/// <para>
/// The key is the FNV-1a 64-bit hash of <c>"&lt;documentation comment id of the member body&gt;#&lt;ordinal&gt;"</c>, where
/// the ordinal counts the <c>SharedMemory&lt;T&gt;</c> creations of that body in source order. The body is a method, an
/// operator, a constructor or an accessor (its ID is the one of its property or indexer plus <c>#get</c>, <c>#set</c>
/// or <c>#init</c>); the expression body of a property is its getter. The ordinal, unlike a source position, does not
/// change when unrelated lines of the file are edited.
/// </para>
/// </remarks>
internal static class SharedMemorySiteKey
{
    /// <summary>Computes the key of a <c>SharedMemory&lt;T&gt;</c> creation, which may be a node of a lowered body.</summary>
    public static ulong Compute(SemanticModel semanticModel, BaseObjectCreationExpressionSyntax creation,
        INamedTypeSymbol? constructedStructType = null)
    {
        if (!semanticModel.TryGetOriginalNode(creation, out var originalNode, out var model) ||
            originalNode is not BaseObjectCreationExpressionSyntax original)
        {
            throw new InvalidOperationException("A shared memory creation is not mapped to its source declaration.");
        }

        var body = FindBodyOwner(original)
                   ?? throw new InvalidOperationException("A shared memory creation is not inside a member body.");
        var ownerId = GetOwnerId(body, model)
                       ?? throw new InvalidOperationException("The member that creates shared memory has no symbol.");

        var ordinal = 0;
        foreach (var node in body.DescendantNodes())
        {
            if (node == original)
            {
                // IsGenericType is also true for Outer<byte>.Inner: a member of a type inside a generic type is emitted
                // once per closed type as well
                return constructedStructType is { IsGenericType: true }
                    ? HashHelper.ComputeFnv1A64(
                        $"{ownerId}@{constructedStructType.GetFullyQualifiedCsharpName()}#{ordinal}")
                    : HashHelper.ComputeFnv1A64($"{ownerId}#{ordinal}");
            }

            if (node is BaseObjectCreationExpressionSyntax other && model.GetTypeInfo(other).Type.IsSharedMemoryType())
            {
                ordinal++;
            }
        }

        throw new InvalidOperationException("A shared memory creation was not found in its member.");
    }

    // The code that holds the creations a key counts: a method, an operator or a constructor, an accessor, and the
    // expression body of a property or an indexer
    private static SyntaxNode? FindBodyOwner(SyntaxNode creation)
    {
        for (var node = creation.Parent; node != null; node = node.Parent)
        {
            if (node is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or
                ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax or IndexerDeclarationSyntax })
            {
                return node;
            }
        }

        return null;
    }

    // The documentation comment ID of the member; an accessor has none, so it takes the ID of its property or indexer
    // and its kind (get, set, init), and the expression body of a property is its getter
    private static string? GetOwnerId(SyntaxNode body, SemanticModel model) => body switch
    {
        BaseMethodDeclarationSyntax method => model.GetDeclaredSymbol(method)?.GetDocumentationCommentId(),
        AccessorDeclarationSyntax accessor => GetMemberId(model.GetDeclaredSymbol(accessor)?.AssociatedSymbol) is { } id
            ? $"{id}#{accessor.Keyword.ValueText}"
            : null,
        ArrowExpressionClauseSyntax { Parent: MemberDeclarationSyntax member } =>
            GetMemberId(model.GetDeclaredSymbol(member)) is { } id ? $"{id}#get" : null,
        _ => null
    };

    private static string? GetMemberId(ISymbol? member) => member?.GetDocumentationCommentId();

    /// <summary>Formats a key as a C++ <c>unsigned long long</c> literal.</summary>
    public static string ToCppLiteral(ulong key) => $"0x{key:x16}ull";

    /// <summary>Formats a key as a C# <see cref="ulong"/> literal.</summary>
    public static string ToCSharpLiteral(ulong key) => $"0x{key:x16}UL";

    /// <summary>
    /// Appends the CPU allocation of a <c>SharedMemory&lt;T&gt;</c> creation (#544). A constant count (or none) is a
    /// static declaration, as on CUDA (<c>__shared__</c>, not counted in <c>sharedMemBytes</c>):
    /// <c>(&lt;T&gt;*)__gsharp_allocate_smem_static(&lt;siteKey&gt;, (&lt;n&gt;) * sizeof(&lt;T&gt;), alignof(&lt;T&gt;))</c>.
    /// Any other count is a dynamic declaration, placed in the launch's <c>sharedMemBytes</c>; its count is passed
    /// alone, so that a negative one is reported with its value:
    /// <c>(&lt;T&gt;*)__gsharp_allocate_smem_dynamic(&lt;siteKey&gt;, (long long)(&lt;n&gt;), sizeof(&lt;T&gt;), alignof(&lt;T&gt;), "&lt;place&gt;")</c>.
    /// The decision is <see cref="DynamicSharedMemoryAnalysis.TryGetCount(BaseObjectCreationExpressionSyntax, SemanticModel, out ExpressionSyntax?, out int?)"/>,
    /// the one that chooses between <c>__shared__</c> and the dynamic placement on CUDA.
    /// </summary>
    public static void AppendCpuAllocation(
        BaseObjectCreationExpressionSyntax creation,
        ITypeSymbol elementType,
        ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var isDynamic = DynamicSharedMemoryAnalysis.TryGetCount(creation, model, out var count, out var constantCount) &&
                        constantCount == null;

        // The struct whose member is being emitted (a constructor, an accessor, an operator): a generic struct is
        // monomorphized on CUDA, so each closed type has its own __shared__ buffer there and gets its own key here
        // (#543). A device function that is not a member of a struct is emitted once, with no struct. A dynamic
        // declaration in an accessor is placed by the key of its declaration alone on CUDA (the slot table), so its key
        // has no struct either; a constructor keeps its struct for a dynamic declaration too, as it always did.
        var isConstructor = context.Emitter.StructSelf.Form == SelfForm.ConstructorSelf;
        var memberStruct = isDynamic && !isConstructor
            ? null
            : context.Emitter.CurrentStructType ?? context.Emitter.StructSelf.Type;
        var siteKey = ToCppLiteral(Compute(model, creation, memberStruct));

        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Dialect.AppendType(ref context, elementType);
            context.Emitter.Writer.Append('*');
        }

        context.Emitter.Writer.Append(isDynamic
            ? GSharpInternalNames.Prelude.AllocateDynamicSharedMemory
            : GSharpInternalNames.Prelude.AllocateStaticSharedMemory);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.Append($"{siteKey}, ");
            context.Emitter.Writer.AppendIf(isDynamic, "(long long)");
            using (context.Emitter.Writer.Parentheses())
            {
                if (count != null)
                {
                    context.Visitor.Visit(count);
                }
                else
                {
                    context.Emitter.Writer.Append("1");
                }
            }

            context.Emitter.Writer.Append(isDynamic ? ", sizeof" : " * sizeof");
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, elementType);
            }

            context.Emitter.Writer.Append(", alignof");
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, elementType);
            }

            // The place of the declaration names it in the error of a launch whose sharedMemBytes is too small
            if (isDynamic)
            {
                context.Emitter.Writer.Append(", ");
                CppStringLiteral.Append(context.Emitter.Writer, SourcePlace.Format(model, creation));
            }
        }
    }
}
