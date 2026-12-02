#nullable enable
using System.Reflection;

namespace Kassyi.GSharp.Tests.Infrastructure;

/// <summary>
/// Reports each test to the memory budget watchdog (<see cref="MemoryBudget"/>) and fails the tests that were running
/// when the test host exceeded its budget. <c>tests/Directory.Build.props</c> applies it to every test assembly.
/// </summary>
/// <remarks>
/// xUnit v2 runs the <see cref="BeforeAfterTestAttribute"/>s of the assembly, the class and the method around each test
/// method invocation; an exception from <see cref="After"/> fails the test.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class MemoryBudgetTrackingAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc/>
    public override void Before(MethodInfo methodUnderTest)
    {
        switch (ProfileOf(methodUnderTest))
        {
            case MemoryBudgetProfile.Large:
                MemoryBudget.EnterLargeProfile();
                break;
            case MemoryBudgetProfile.Stress:
                MemoryBudget.EnterStressProfile();
                break;
        }

        MemoryBudget.Current?.TestStarting(TestName(methodUnderTest));
    }

    /// <inheritdoc/>
    public override void After(MethodInfo methodUnderTest)
    {
        if (MemoryBudget.Current?.TestFinished(TestName(methodUnderTest)) is { } failure)
        {
            throw new MemoryBudgetExceededException(failure);
        }
    }

    /// <summary>
    /// Gets the budget profile a test asks for: <see cref="MemoryBudgetProfile.Large"/> for a LargeMemory test (which
    /// wins over stress), <see cref="MemoryBudgetProfile.Stress"/> for a Stress or Benchmark test, both through a
    /// <c>[Category]</c> on the method or its class.
    /// </summary>
    /// <param name="method">The test method.</param>
    /// <returns>The profile the test enters.</returns>
    public static MemoryBudgetProfile ProfileOf(MethodInfo method)
    {
        if (HasCategory(method, static c => c is TestCategory.LargeMemory))
        {
            return MemoryBudgetProfile.Large;
        }

        return HasCategory(method, static c => c is TestCategory.Stress or TestCategory.Benchmark)
            ? MemoryBudgetProfile.Stress
            : MemoryBudgetProfile.Default;
    }

    // A [Category] that matches on the method or its class
    private static bool HasCategory(MethodInfo method, Func<TestCategory, bool> matches)
    {
        foreach (CategoryAttribute category in method.GetCustomAttributes<CategoryAttribute>())
        {
            if (matches(category.Category))
            {
                return true;
            }
        }

        if ((method.ReflectedType ?? method.DeclaringType) is not { } type)
        {
            return false;
        }

        foreach (CategoryAttribute category in type.GetCustomAttributes<CategoryAttribute>())
        {
            if (matches(category.Category))
            {
                return true;
            }
        }

        return false;
    }

    private static string TestName(MethodInfo method) =>
        (method.ReflectedType ?? method.DeclaringType) is { } type ? type.FullName + "." + method.Name : method.Name;
}

/// <summary>
/// The test host exceeded its memory budget while the failing test was running.
/// </summary>
/// <param name="message">The peak, the budget and the tests that were running.</param>
public sealed class MemoryBudgetExceededException(string message) : Exception(message);

/// <summary>
/// The budget profile a test asks for, from its categories.
/// </summary>
public enum MemoryBudgetProfile
{
    /// <summary>No Stress, Benchmark or LargeMemory category.</summary>
    Default,

    /// <summary>A Stress or Benchmark category.</summary>
    Stress,

    /// <summary>A LargeMemory category.</summary>
    Large,
}
