#nullable enable
using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// An environment for the unit tests of the C++ writer: it writes the metadata name of a type, writes into a writer of
/// its own and records which types were registered, so that a test sees what the writer asked of it.
/// </summary>
internal sealed class RecordingCppEnvironment(CppBodyProfile profile) : IIrCppEnvironment, IDisposable
{
    private readonly SourceWriter _writer = new();

    /// <inheritdoc/>
    public CppBodyProfile Profile { get; } = profile;

    /// <inheritdoc/>
    public SourceWriter Writer => _writer;

    /// <summary>The types written through <see cref="AppendType"/>, in order.</summary>
    public List<ITypeSymbol?> AppendedTypes { get; } = [];

    /// <summary>The types registered through <see cref="RegisterUsedType"/>, in order.</summary>
    public List<ITypeSymbol?> RegisteredTypes { get; } = [];

    /// <summary>The text written so far, with <c>\n</c> line breaks.</summary>
    public string Text => _writer.ToString().ReplaceLineEndings("\n");

    /// <inheritdoc/>
    public void AppendType(ITypeSymbol? type)
    {
        AppendedTypes.Add(type);
        _writer.Append(type?.Name ?? "");
    }

    /// <inheritdoc/>
    public void RegisterUsedType(ITypeSymbol? type) => RegisteredTypes.Add(type);

    /// <inheritdoc/>
    public int Advance(IrCppCounter counter, int count = 1) => count;

    /// <inheritdoc/>
    public void Dispose() => _writer.Dispose();
}
