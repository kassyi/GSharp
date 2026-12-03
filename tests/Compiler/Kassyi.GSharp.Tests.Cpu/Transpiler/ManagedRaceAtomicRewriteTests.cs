using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// The text of the managed copy of the atomic calls that need a form of their own: a location passed with <c>in</c>, and a
/// call whose location is not the first argument written (<c>ManagedRaceAccessPlanTests</c> checks the plans, the count
/// tests of the race entries the reports of the calls that a native build compiles).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedRaceAtomicRewriteTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Transpiler/ManagedRaceAtomicRewriteCases.cs"));

    // Interlocked.Read(in a[0]) is an atomic read of the location, written with in
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_AtomicReadOfAnInArgument_ReportsTheAtomicRead() =>
        Assert.Contains(
            "Interlocked.Read(in global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_read(in a[0],",
            Normalize(Generate("ReadIn")));

    // The comparand is evaluated first and is the value that the report names as expected
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_LocationInTheMiddle_KeepsTheComparandAndReportsAtTheValue()
    {
        var source = Normalize(Generate("CompareExchangeLocationInTheMiddle"));

        Assert.Contains("comparand: global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_first<int>(1, out var", source);
        Assert.Contains("location1: ref global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_stage(ref a[0], out var", source);
        Assert.Contains("value: global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_compare<int>(", source);
        Assert.Contains(", 9, true, true,", source);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_LocationLast_KeepsTheOperandsAndReportsAtTheLocation()
    {
        var add = Normalize(Generate("AddLocationLast"));
        var compare = Normalize(Generate("CompareExchangeLocationLast"));

        Assert.Contains("value: global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_first<int>(5, out var", add);
        Assert.Contains("location1: ref global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_atomic_at<int>(ref a[0],", add);
        Assert.Contains("__gsharp_race_atomic_first<int>(2, out var", compare);
        Assert.Contains("__gsharp_race_atomic_first<int>(8, out var", compare);
        Assert.Contains("__gsharp_race_atomic_at_compare<int>(ref a[0],", compare);
        // The comparand is written first, so the first operand is the one expected
        Assert.Contains(", true, false,", compare);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_VolatileWithTheLocationNamed_ReportsTheLocation()
    {
        var read = Normalize(Generate("VolatileReadNamed"));
        var write = Normalize(Generate("VolatileWriteNamed"));

        Assert.Contains("location: in global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_read_ref(in a[0],", read);
        Assert.Contains("location: ref global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_race_write_ref(ref a[0],", write);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_NullForgivingOutParameterTarget_IsWrittenWithOut() =>
        Assert.Contains("__gsharp_race_write_out(out a!,", Normalize(Generate("ForgivingOut")));

    // The value of ??= has the type that the right side converts to: byte for a constant, object for the anonymous type
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_CoalesceValue_HasTheConvertedTypeOfTheAssignment()
    {
        var constant = Normalize(Generate("CoalesceConstant"));
        var anonymous = Normalize(Generate("CoalesceAnonymous"));

        Assert.Contains(", byte>(", constant);
        Assert.Contains(", object>(", anonymous);
    }

    private static string Generate(string name)
    {
        var type = s_compilation.GetTypeByMetadataName("ManagedRaceAtomicRewriteCases.Functions") ??
                   throw new InvalidOperationException("Functions not found.");
        var method = type.GetMembers(name).OfType<IMethodSymbol>().Single();
        Assert.True(method.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration));
        var plan = MethodEmissionPlan.Create(declaration, s_compilation.GetSemanticModel(declaration.SyntaxTree),
            isKernel: false);
        Assert.True(plan.HasManagedVersion);
        return ManagedCSharpTranspiler.GenerateManagedVersion(in plan);
    }

    // One line, one space between tokens
    private static string Normalize(string source)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var range in source.AsSpan().SplitAny(" \r\n\t"))
        {
            var token = source.AsSpan(range);
            if (token.IsEmpty)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(token);
        }

        return builder.ToString();
    }
}
