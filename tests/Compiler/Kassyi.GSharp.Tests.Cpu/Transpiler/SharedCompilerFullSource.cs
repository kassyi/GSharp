#nullable enable
namespace Kassyi.GSharp.Tests.Cpu.Transpiler;

/// <summary>
/// The full-source compilation of the compiler, shared by the corpus gates that read it one after the other
/// (<see cref="CompilerLayerArchitectureTests"/> and <see cref="CompilerClonesTests"/>), so that the sources are parsed
/// once for both. It is held weakly: the compilation is hundreds of MB, and a gate that keeps only a summary must let
/// it go. The gates run one after the other (<c>CorpusScan</c>), so the second one usually finds it alive; if a
/// collection ran in between, it is built again.
/// </summary>
internal static class SharedCompilerFullSource
{
    private static readonly Lock s_gate = new();
    private static WeakReference<CSharpCompilation>? s_compilation;

    public static CSharpCompilation Get()
    {
        lock (s_gate)
        {
            if (s_compilation is not null && s_compilation.TryGetTarget(out var alive))
            {
                return alive;
            }

            var built = RoslynTestUtility.CreateCompilerFullSourceCompilation();
            s_compilation = new WeakReference<CSharpCompilation>(built);
            return built;
        }
    }
}
