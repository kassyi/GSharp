namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Spells the statements of an IR body as the C++ of a device function or a kernel, from the decisions and the names it is given;
/// it decides nothing.
/// </summary>
internal static class IrCppBodyWriter
{
    /// <summary>
    /// Writes the statements of the sequenced body of <paramref name="context"/> one after the other, each followed
    /// by a line break; the braces of the body are the caller's.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The body or the plan of names was made for another route than the environment writes, or the body holds a form
    /// the writer does not spell.
    /// </exception>
    public static void Write(in IrCppContext context)
    {
        var route = context.Environment.Profile.Route;
        if (context.Body.Profile.Route != route || context.Names.Route != route)
        {
            throw new InvalidOperationException(
                $"The body was made for the route {context.Body.Profile.Route} and the names for the route " +
                $"{context.Names.Route}, but the environment writes the route {route}.");
        }

        IrCppStatementWriter.WriteStatements(context.Body.Sequenced.Body.Statements, in context);
    }
}
