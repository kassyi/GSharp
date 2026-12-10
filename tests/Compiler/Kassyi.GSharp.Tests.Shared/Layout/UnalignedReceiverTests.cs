using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// A member function, a property accessor or a mutating method called on a struct at an offset its alignment does not
/// divide (inside a <c>Pack</c> struct) gives the values C# gives, on the build's own path (native CPU or CUDA). The
/// managed fallback runs the same scenarios in <c>UnalignedReceiverManagedTests</c>.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class UnalignedReceiverTests
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(UnalignedReceiverScenarios.Names), MemberType = typeof(UnalignedReceiverScenarios))]
    public void UnalignedReceiver_EachCallForm_GivesTheCSharpValues(string scenario) =>
        UnalignedReceiverScenarios.Run(scenario, UnalignedReceiverScenarios.RunDirect);
}
