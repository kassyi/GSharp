using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The body of a method that the C++ IR writer spells in place of the syntax route: the IR body and the plan of its
/// names.
/// </summary>
/// <param name="body">The IR body, lowered for the route that is written.</param>
/// <param name="names">The C++ names of its variables.</param>
/// <param name="returnForm">How a <c>return</c> of the body is spelled: the kind of callable it belongs to.</param>
internal sealed class IrCppMethodBody(IrBody body, IrCppNames names, IrCppReturnForm returnForm)
{
    /// <summary>
    /// Writes the statements of the body into the writer of <paramref name="context"/>, inside the braces the caller
    /// has opened.
    /// </summary>
    /// <exception cref="InvalidOperationException">The body holds a form the writer does not spell.</exception>
    public void WriteBody(ref TranspileContext context)
    {
        var environment = new TranspilationCppEnvironment(context.Visitor, body.Profile);
        var outputs = new IrEmissionOutputs(context.Query.SemanticModel.Compilation, body.Sequenced.Symbol.Name,
            context.Emitter.ErrorSites, context.Emitter.RequiredIncludes, context.Emitter.DisposedStructs,
            context.Emitter.SortComparisons);
        var writerContext = new IrCppContext(environment, names, outputs, body, returnForm);
        using (IrBodyProbe.Measure(IrBodyStage.Write))
        {
            IrCppBodyWriter.Write(in writerContext);
        }
    }
}
