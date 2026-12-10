#nullable enable
using Kassyi.GSharp.Compiler.Semantics;
using Microsoft.CodeAnalysis;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// The calls that a rule of <c>TranspilerRuleRegistry.InvocationRules</c> writes (the <c>out</c> overloads of
/// <c>Math.DivRem</c>, <c>Sign</c> of a <c>float</c> or <c>double</c>) are claimed as a rule's, so that the intermediate
/// representation does not write them as the name of the dialect table without the error site (#2124 (Math.DivRem,
/// BigMul, MaxMagnitude, MinMagnitude, CopySign, ILogB and Math.Sign of float and double have no device mapping)). The
/// tuple overloads of <c>DivRem</c> and the integer overloads of <c>Sign</c> are not claimed.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class MathCallClaimsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation("");

    // mutant: ClaimsMathDivRem answering false (the call is a BclIntrinsic without a site)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("System.Math", "DivRem", SpecialType.System_Int32, SpecialType.System_Int32, SpecialType.System_Int32)]
    [InlineData("System.Math", "DivRem", SpecialType.System_Int64, SpecialType.System_Int64, SpecialType.System_Int64)]
    [InlineData("System.Math", "Sign", SpecialType.System_Double, SpecialType.None, SpecialType.None)]
    [InlineData("System.Math", "Sign", SpecialType.System_Single, SpecialType.None, SpecialType.None)]
    [InlineData("System.MathF", "Sign", SpecialType.System_Single, SpecialType.None, SpecialType.None)]
    [InlineData("System.Single", "Sign", SpecialType.System_Single, SpecialType.None, SpecialType.None)]
    [InlineData("System.Double", "Sign", SpecialType.System_Double, SpecialType.None, SpecialType.None)]
    public void ClaimOf_CallOfARuleOfTheRegistry_IsOther(string type, string name, SpecialType first,
        SpecialType second, SpecialType third)
    {
        var method = GetMethod(type, name, first, second, third);

        Assert.Equal(InvocationRuleClaim.Other, CallTargetClassifier.ClaimOf(method, false, s_compilation));
    }

    // DivRem without the out parameter returns a tuple, which needs tuple expressions in device code
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("System.Math", "DivRem", SpecialType.System_Int32, SpecialType.System_Int32, SpecialType.None)]
    [InlineData("System.Math", "DivRem", SpecialType.System_Int64, SpecialType.System_Int64, SpecialType.None)]
    [InlineData("System.Math", "Sign", SpecialType.System_Int32, SpecialType.None, SpecialType.None)]
    [InlineData("System.Math", "Sign", SpecialType.System_Decimal, SpecialType.None, SpecialType.None)]
    [InlineData("System.Math", "CopySign", SpecialType.System_Double, SpecialType.System_Double, SpecialType.None)]
    [InlineData("System.Math", "BigMul", SpecialType.System_Int32, SpecialType.System_Int32, SpecialType.None)]
    public void ClaimOf_CallThatNoRuleWrites_IsNotOther(string type, string name, SpecialType first,
        SpecialType second, SpecialType third)
    {
        var method = GetMethod(type, name, first, second, third);

        Assert.NotEqual(InvocationRuleClaim.Other, CallTargetClassifier.ClaimOf(method, false, s_compilation));
    }

    private static IMethodSymbol GetMethod(string type, string name, params SpecialType[] parameters)
    {
        var symbol = s_compilation.GetTypeByMetadataName(type) ??
                     throw new InvalidOperationException($"Type '{type}' not found.");
        var expected = parameters.Where(static p => p != SpecialType.None).ToArray();
        foreach (var candidate in symbol.GetMembers(name).OfType<IMethodSymbol>())
        {
            if (candidate.Parameters.Select(static p => p.Type.SpecialType).SequenceEqual(expected))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Method '{type}.{name}' with {expected.Length} parameters not found.");
    }
}
