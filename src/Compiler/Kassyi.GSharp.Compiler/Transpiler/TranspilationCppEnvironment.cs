using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The environment of the C++ IR writer over a running transpilation: it spells types through
/// <see cref="CppTypeWriter"/> with the services of the transpilation, registers the structs they use and advances the
/// counters of the method.
/// </summary>
/// <remarks>
/// It keeps the visitor, not the context: the context is read on every call, so the writer and the tables that the
/// method swaps while it writes (the body, the <c>Dispose</c> and the structs) are always the current ones.
/// </remarks>
/// <param name="visitor">The visitor whose context the transpilation runs in.</param>
/// <param name="profile">The route that is being written.</param>
internal sealed class TranspilationCppEnvironment(RoslynToCudaVisitor visitor, CppBodyProfile profile)
    : IIrCppEnvironment
{
    private int _failures;

    /// <inheritdoc/>
    public CppBodyProfile Profile { get; } = profile;

    /// <inheritdoc/>
    public SourceWriter Writer => visitor.Context.Emitter.Writer;

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">
    /// Spelling the type reported a failure: the support rows let a type through that the type writer rejects.
    /// </exception>
    public void AppendType(ITypeSymbol? type)
    {
        var failuresBefore = _failures;
        var reporter = visitor.Context.Reporter;
        visitor.Context.Reporter = reporter.Intercept(CountFailure, forward: true);
        try
        {
            var typeContext = DialectTranspilerExtensions.CreateTypeContext(ref visitor.Context);
            CppTypeWriter.AppendType(in typeContext, type);
        }
        finally
        {
            visitor.Context.Reporter = reporter;
        }

        if (_failures != failuresBefore)
        {
            throw new InvalidOperationException(
                "The support check let through a type that the C++ type writer cannot spell.");
        }
    }

    /// <inheritdoc/>
    public void RegisterUsedType(ITypeSymbol? type) =>
        StructOrdering.RegisterUsedStructIfApplicable(type, ref visitor.Context);

    /// <inheritdoc/>
    public int Advance(IrCppCounter counter, int count = 1)
    {
        switch (counter)
        {
            case IrCppCounter.SequenceTemp:
                visitor.Context.Emitter.SequenceTempCounter += count;
                return visitor.Context.Emitter.SequenceTempCounter;
            default:
                throw new InvalidOperationException($"The method has no counter {counter}.");
        }
    }

    private void CountFailure() => _failures++;
}
