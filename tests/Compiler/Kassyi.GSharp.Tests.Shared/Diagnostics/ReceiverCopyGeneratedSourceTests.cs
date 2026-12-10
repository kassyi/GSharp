#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A <c>ref</c> getter marked <c>[UnscopedRef]</c> that is called on the copy of a readonly receiver returns a
/// reference into the copy. The generated C++ keeps the copy in a variable of the block, as C# keeps it for the method,
/// because a temporary would be gone when the reference is used.
/// </summary>
[Category(TestCategory.Compiler)]
public class ReceiverCopyGeneratedSourceTests
{
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task UnscopedRefGetter_OnAnInReceiver_KeepsEachCopyInAVariableOfTheBlock(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Generators/UnscopedRefInReceiver.cs"));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);

        var input = run.Input.SyntaxTrees.ToHashSet();
        var generated = string.Concat(run.Output.SyntaxTrees
            .Where(tree => !input.Contains(tree))
            .Select(static tree => tree.ToString()));
        Assert.Empty(KernelDiagnostics.FindStatedFailures(run));
        // pair.P += 5, ref pair.P and ref pair.Q: one copy each, declared before the statement that uses it
        foreach (var number in new[] { 0, 1, 2 })
        {
            var declaration = generated.IndexOf($" __gsharp_receiver_copy_{number}{{}};", StringComparison.Ordinal);
            var use = generated.IndexOf($"(__gsharp_receiver_copy_{number} = ", StringComparison.Ordinal);
            Assert.True(declaration >= 0, $"copy {number} is not declared");
            Assert.True(use > declaration, $"copy {number} is not used after its declaration");
        }

        Assert.DoesNotContain("(__gsharp_receiver_copy_3 = ", generated, StringComparison.Ordinal);
    }
}
