namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The memories that <see cref="MemoryUniformity"/> follows, each a value of the analysis, and what a barrier and the
/// exit of the method read from them.
/// </summary>
/// <param name="recorder">The recorder whose value indices the memories continue.</param>
internal sealed class MemoryValues(UniformityRecorder recorder)
{
    // The memories, each a value of the analysis: a parameter, field or property of array, span or SharedMemory<T>
    // type, a SharedMemory<T> local that is not a copy of another, and a ref or out parameter; and the method itself
    // for "a barrier on every path from the start" (OnStart)
    private readonly Dictionary<ISymbol, int> _memory = new(SymbolEqualityComparer.Default);

    // The value indices of the memories named by a field or property, which a struct argument of a call may reach
    private readonly HashSet<int> _fieldMemory = [];

    // The value indices of SharedMemory<T> memories, which are never the same across blocks
    private readonly HashSet<int> _sharedMemory = [];

    private ImmutableArray<int> _allMemory;

    // The value index of "a barrier on every path from the start"
    private int _barrierOnEveryPath = -1;

    // The key of "memory reached by a write the analysis does not follow" (a ref local bound to a pointer, or a callee
    // that writes such memory): the type that holds the method, a symbol no other memory is named by
    private ISymbol? _unfollowedKey;

    // The value index of that memory, or -1 while nothing writes it
    private int _unfollowed = -1;

    /// <summary>The number of values the memory takes.</summary>
    public int Count => _memory.Count;

    /// <summary>
    /// Defines the value that says whether a barrier lies on every path from the start of <paramref name="method"/>.
    /// </summary>
    public int DefineBarrierOnEveryPath(IMethodSymbol method)
    {
        _unfollowedKey = method.ContainingType;
        _barrierOnEveryPath = MemoryOf(method);
        return _barrierOnEveryPath;
    }

    /// <summary>
    /// Defines the memory that a write the analysis does not follow may reach: any memory, also the fields of a struct
    /// argument the method does not name. It is one of all the memory: such a write writes it, barriers lower it, and
    /// its value where the method returns is what the method leaves in those fields.
    /// </summary>
    public void DefineUnfollowed()
    {
        if (_unfollowed < 0)
        {
            _unfollowed = MemoryOf(_unfollowedKey ??
                throw new InvalidOperationException("The start of the method defines the key of its memory."));
        }
    }

    /// <summary>The value index of the memory that a write the analysis does not follow reaches, or -1.</summary>
    public int Unfollowed => _unfollowed;

    /// <summary>The value index of the memory <paramref name="symbol"/> names, given one on first use.</summary>
    public int MemoryOf(ISymbol symbol)
    {
        if (!_memory.TryGetValue(symbol, out var index))
        {
            index = recorder.ValueCount;
            _memory.Add(symbol, index);
            _allMemory = default;
            if (symbol is IFieldSymbol or IPropertySymbol)
            {
                _fieldMemory.Add(index);
            }

            if (MemoryOperations.GetMemoryType(symbol).IsSharedMemoryType())
            {
                _sharedMemory.Add(index);
            }
        }

        return index;
    }

    /// <summary>The value index of the memory <paramref name="symbol"/> names, when it has one.</summary>
    public bool TryGetIndex(ISymbol symbol, out int index) => _memory.TryGetValue(symbol, out index);

    /// <summary>The memories of the fields whose summary key is <paramref name="key"/>.</summary>
    public void AddFieldMemories(ISymbol key, HashSet<int> memories)
    {
        foreach (var pair in _memory)
        {
            if (_fieldMemory.Contains(pair.Value) && TryGetFieldKey(pair.Key, out var named) &&
                SymbolEqualityComparer.Default.Equals(named, key))
            {
                memories.Add(pair.Value);
            }
        }
    }

    /// <summary>The summary key of the field memory <paramref name="index"/>, when it is one that has a key.</summary>
    public bool TryGetFieldKeyOf(int index, [NotNullWhen(true)] out ISymbol? key)
    {
        foreach (var pair in _memory)
        {
            if (pair.Value == index && _fieldMemory.Contains(index))
            {
                return TryGetFieldKey(pair.Key, out key);
            }
        }

        key = null;
        return false;
    }

    /// <summary>
    /// Whether the memory <paramref name="index"/> is a <c>SharedMemory&lt;T&gt;</c>, never the same across blocks.
    /// </summary>
    public bool IsShared(int index) => _sharedMemory.Contains(index);

    /// <summary>Every memory but the barrier value.</summary>
    public ImmutableArray<int> GetAllMemory()
    {
        if (_allMemory.IsDefault)
        {
            var all = ImmutableArray.CreateBuilder<int>(_memory.Count);
            foreach (var index in _memory.Values)
            {
                if (index != _barrierOnEveryPath)
                {
                    all.Add(index);
                }
            }

            _allMemory = all.ToImmutable();
        }

        return _allMemory;
    }

    /// <summary>
    /// A barrier: every memory written since the last one is left at most <paramref name="left"/>. A block barrier
    /// leaves at most the difference between blocks (the other blocks may still be writing); a grid barrier none.
    /// </summary>
    public void Sync(ThreadVariance left, ThreadVariance[] current)
    {
        foreach (var memory in _memory.Values)
        {
            if (current[memory] != ThreadVariance.Uniform)
            {
                current[memory] = left;
            }
        }
    }

    /// <summary>
    /// How far the memory of each parameter of <paramref name="method"/>, and of each field it names, may differ where
    /// it returns, and the barrier that every path to its return passes, from the state <paramref name="exit"/> at its
    /// exit. Each field is listed by the field a caller's struct argument reaches it by (the property of a backing
    /// field). A field it does not name gets what a write the analysis does not follow left (Unfollowed, which may
    /// reach any memory: DefineUnfollowed) and the memory of a property without a backing field, which a caller reaches
    /// by the field behind it. When a field may refer to the memory of another (<paramref name="repointsFields"/>,
    /// FieldAttachment), every field gets the memory of all of them.
    /// </summary>
    public (ImmutableArray<ThreadVariance> Parameters, ImmutableArray<FieldVariance> Fields, ThreadVariance OtherFields,
        ThreadVariance Unfollowed, ThreadVariance BarrierOnEveryPath) Summarize(IMethodSymbol method,
        ThreadVariance[] exit, bool repointsFields)
    {
        var parameters = ImmutableArray.CreateBuilder<ThreadVariance>(method.Parameters.Length);
        foreach (var parameter in method.Parameters)
        {
            parameters.Add(_memory.TryGetValue(parameter, out var index) ? exit[index] : ThreadVariance.Uniform);
        }

        // Only the fields that may differ: a field the summary does not list is read as OtherFields
        ImmutableArray<FieldVariance>.Builder? fields = null;
        var unfollowed = _unfollowed >= 0 ? exit[_unfollowed] : ThreadVariance.Uniform;
        var otherFields = unfollowed;
        foreach (var pair in _memory)
        {
            if (!_fieldMemory.Contains(pair.Value) || exit[pair.Value] == ThreadVariance.Uniform)
            {
                continue;
            }

            if (TryGetFieldKey(pair.Key, out var key))
            {
                fields ??= ImmutableArray.CreateBuilder<FieldVariance>();
                fields.Add(new FieldVariance(key, exit[pair.Value]));
            }

            if (key is null || repointsFields)
            {
                otherFields |= exit[pair.Value];
            }
        }

        var barrier = _barrierOnEveryPath >= 0 ? exit[_barrierOnEveryPath] : ThreadVariance.Block;
        return (parameters.MoveToImmutable(), fields?.ToImmutable() ?? ImmutableArray<FieldVariance>.Empty,
            otherFields, unfollowed, barrier);
    }

    /// <summary>
    /// The key a caller's struct argument reaches the memory of <paramref name="member"/> by
    /// (<see cref="MemoryCallTarget.Field"/>): the field as declared, or the property of a backing field whose getter
    /// returns that field (an auto-property, or <c>get =&gt; field</c>). A property whose getter computes the array
    /// (<c>int[] View =&gt; Values</c>, or <c>get =&gt; Other</c> with <c>set =&gt; field = value</c>) has no key: it
    /// may reach the memory of any field.
    /// </summary>
    public static bool TryGetFieldKey(ISymbol member, [NotNullWhen(true)] out ISymbol? key)
    {
        switch (member)
        {
            case IFieldSymbol field:
                key = StructAbiMembers.TryGetBackingFieldProperty(field, out var backed)
                    ? backed.OriginalDefinition
                    : field.OriginalDefinition;
                return true;
            case IPropertySymbol property when StructAbiMembers.IsAutoProperty(property) ||
                                               (StructAbiMembers.IsFieldBackedProperty(property) &&
                                                GetterReturnsField(property)):
                key = property.OriginalDefinition;
                return true;
            default:
                key = null;
                return false;
        }
    }

    // Whether the getter of a property declared in source returns its backing field: get;, get => field, or
    // get { return field; }, the field also in parentheses (on the implementing part of a partial property). From
    // metadata the getter is not seen
    private static bool GetterReturnsField(IPropertySymbol property) =>
        (property.PartialImplementationPart ?? property).DeclaringSyntaxReferences is [var reference] &&
        reference.GetSyntax() switch
        {
            PropertyDeclarationSyntax { ExpressionBody.Expression: var body } => IsFieldKeyword(body),
            PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } => accessors
                .AsStackEnumerable()
                .Any(static accessor => accessor.Keyword.IsKind(SyntaxKind.GetKeyword) && accessor switch
                {
                    { Body: null, ExpressionBody: null } => true,
                    { ExpressionBody.Expression: var expression } => IsFieldKeyword(expression),
                    { Body.Statements: [ReturnStatementSyntax { Expression: { } returned }] } =>
                        IsFieldKeyword(returned),
                    _ => false
                }),
            _ => false
        };

    // The field keyword, also in parentheses (get => (field);)
    private static bool IsFieldKeyword(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return FieldKeywordExpression.IsKeyword(expression);
    }
}
