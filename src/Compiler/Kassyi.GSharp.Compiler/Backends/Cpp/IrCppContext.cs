namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// What the C++ writer is given to spell a body: the environment that writes, the plan of names, the tables it adds
/// to, the body and the form of its <c>return</c>. It holds neither the source model nor its syntax.
/// </summary>
/// <param name="environment">The environment that writes types and counts; its writer is the one written to.</param>
/// <param name="names">The C++ names of the variables of <paramref name="body"/>.</param>
/// <param name="outputs">The tables of the method that the writer adds to.</param>
/// <param name="body">The IR body to spell.</param>
/// <param name="returnForm">How a <c>return</c> is spelled.</param>
internal readonly struct IrCppContext(IIrCppEnvironment environment, IrCppNames names, IrEmissionOutputs outputs,
    IrBody body, IrCppReturnForm returnForm)
{
    /// <summary>The environment that writes types and counts; its writer is the one written to.</summary>
    public IIrCppEnvironment Environment { get; } = environment;

    /// <summary>The C++ names of the variables of <see cref="Body"/>.</summary>
    public IrCppNames Names { get; } = names;

    /// <summary>The tables of the method that the writer adds to.</summary>
    public IrEmissionOutputs Outputs { get; } = outputs;

    /// <summary>The IR body to spell.</summary>
    public IrBody Body { get; } = body;

    /// <summary>How a <c>return</c> is spelled.</summary>
    public IrCppReturnForm ReturnForm { get; } = returnForm;
}
