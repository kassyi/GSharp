#nullable enable
using System.Reflection;

namespace Kassyi.GSharp.Tests.Infrastructure.Tests;

/// <summary>
/// Pins which budget profile a test asks for, from its categories on the method or the class.
/// </summary>
public class MemoryBudgetProfileTests
{
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void ProfileOf_MethodCategories_PicksTheWidestProfile()
    {
        var samples = new Samples();

        Assert.Equal(MemoryBudgetProfile.Default, ProfileOf(samples.Plain));
        Assert.Equal(MemoryBudgetProfile.Stress, ProfileOf(samples.Stressed));
        Assert.Equal(MemoryBudgetProfile.Stress, ProfileOf(samples.Benchmarked));
        Assert.Equal(MemoryBudgetProfile.Large, ProfileOf(samples.Large));
        Assert.Equal(MemoryBudgetProfile.Large, ProfileOf(samples.LargeAndStressed));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void ProfileOf_ClassCategory_AppliesToItsMethods()
    {
        Assert.Equal(MemoryBudgetProfile.Large, ProfileOf(new LargeClass().Run));
        Assert.Equal(MemoryBudgetProfile.Stress, ProfileOf(new StressClass().Run));
    }

    private static MemoryBudgetProfile ProfileOf(Action test) => MemoryBudgetTrackingAttribute.ProfileOf(test.Method);

    public sealed class Samples
    {
        public void Plain()
        {
        }

        [Category(TestCategory.Stress)]
        public void Stressed()
        {
        }

        [Category(TestCategory.Benchmark)]
        public void Benchmarked()
        {
        }

        [Category(TestCategory.LargeMemory)]
        public void Large()
        {
        }

        [Category(TestCategory.Stress)]
        [Category(TestCategory.LargeMemory)]
        public void LargeAndStressed()
        {
        }
    }

    [Category(TestCategory.LargeMemory)]
    public sealed class LargeClass
    {
        public void Run()
        {
        }
    }

    [Category(TestCategory.Stress)]
    public sealed class StressClass
    {
        public void Run()
        {
        }
    }
}
