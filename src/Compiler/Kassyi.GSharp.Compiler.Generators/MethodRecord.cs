#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>A method with a body, as <see cref="MethodCatalog"/> reads it from one file.</summary>
/// <param name="Path">The path of the file, as given to the catalog.</param>
/// <param name="Name">The simple name of the method.</param>
/// <param name="Line">The 1-based line where the signature starts (the first modifier or the return type, after any attributes).</param>
/// <param name="Body">The normalized body (see <see cref="BodyNormalizer"/>): equal shapes mean the same code up to the names of parameters and locals.</param>
/// <param name="CalledNames">The simple names of the methods the body calls, so that a forwarder or a use is told from a copy.</param>
/// <param name="Text">The source of the method from the start of its signature line to the end of its body.</param>
/// <param name="Signature">The return type, the name, the type parameters and the parameters as tokens, so that an edit of a parameter name shows.</param>
/// <param name="ParameterTypes">The parameters with their modifiers and types but without their names, comma separated.</param>
internal sealed record MethodRecord(
    string Path,
    string Name,
    int Line,
    NormalizedBody Body,
    ImmutableHashSet<string> CalledNames,
    string Text,
    string Signature = "",
    string ParameterTypes = "");
