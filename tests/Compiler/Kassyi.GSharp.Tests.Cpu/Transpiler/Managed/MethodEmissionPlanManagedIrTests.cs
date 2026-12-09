#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Managed;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Tests.Cpu.Backends.Managed;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

namespace Kassyi.GSharp.Tests.Cpu.Transpiler.Managed;

/// <summary>
/// The managed IR route of the emission plan (<see cref="MethodEmissionPlan.GetManagedIrResult"/>): asked for when the
/// plan is made, lowered once, and apart from the C++ routes.
/// </summary>
[Category(TestCategory.Compiler)]
public class MethodEmissionPlanManagedIrTests
{
    private static MethodEmissionPlan Plan(string name)
    {
        var compilation = IrTestCases.Compile(IrManagedInputs.Cases);
        var method = IrTestCases.FindMethod(compilation, IrManagedInputs.Type, name);
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        return MethodEmissionPlan.Create(declaration, model, isKernel: false);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetManagedIrResult_WithoutTheManagedRequest_IsNull()
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Native | IrRouteRequest.Cuda))
        {
            // A method with a managed version, so only the missing request keeps the result null
            var plan = Plan("ManagedDivideParameters");

            Assert.Null(plan.GetManagedIrResult(IrManagedInputs.Profile()));
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetManagedIrResult_WithTheManagedRequest_IsTheLoweredResult()
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            var plan = Plan("ManagedDivideParameters");
            var profile = IrManagedInputs.Profile();

            var result = plan.GetManagedIrResult(profile);

            Assert.NotNull(result);
            Assert.Equal(IrBodyIneligibility.UnsupportedForm, result.Reason);
            Assert.Contains(result.Unsupported, static key => key.ToString() == "Managed:IrReturn/-");
            Assert.Null(plan.GetManagedIrBody(profile));
        }
    }

    // A device function without a managed version keeps its declaration on the managed path, so nothing is lowered
    [Theory]
    [InlineData("ManagedReturnLiteral")]
    [InlineData("ManagedReturnParameter")]
    [Scenario(TestScenario.Boundary)]
    public void GetManagedIrResult_WithoutAManagedVersion_IsNull(string name)
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            var plan = Plan(name);

            Assert.False(plan.IsInManagedIrPopulation);
            Assert.Null(plan.GetManagedIrResult(IrManagedInputs.Profile()));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetIrBodyFor_WithOnlyTheManagedRequest_IsNull()
    {
        var nativeProfile = CppBodyProfile.For(new StandardCppDialect());
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            Assert.Null(Plan("ManagedReturnParameter").GetIrBodyFor(nativeProfile));
        }

        using (IrRouteSwitch.Request(IrRouteRequest.Native))
        {
            Assert.NotNull(Plan("ManagedReturnParameter").GetIrBodyFor(nativeProfile));
        }
    }

    [Theory]
    [MemberData(nameof(ReturnInputs))]
    [Scenario(TestScenario.HappyPath)]
    public void HasManagedVersion_EveryRouteInput_IsTrue(string name)
    {
        Assert.True(Plan(name).HasManagedVersion);
    }

    [Theory]
    [InlineData("ManagedReturnParameter")]
    [InlineData("ManagedDivideUnsigned")]
    [Scenario(TestScenario.SadPath)]
    public void HasManagedVersion_WithoutAManagedRewrite_IsFalse(string name)
    {
        Assert.False(Plan(name).HasManagedVersion);
    }

    public static TheoryData<string> ReturnInputs() =>
    [
        "ManagedDivideParameters", "ManagedRemainderParameters", "ManagedDivideParenthesized",
        "ManagedDivideVerbatimParameter", "ManagedDivideKeywordParameter", "ManagedDivideExpressionBodied",
        "ManagedDivideLocal"
    ];
}
