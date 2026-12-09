#nullable enable

using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Extensions;

/// <summary>
/// Whether a method carries <c>[GpuDeviceFunction]</c> when only one part of a partial method is marked, asked from
/// either part.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceFunctionAttributeTests
{
    private static readonly Compilation s_compilation =
        RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase("Extensions/DeviceFunctionPartialCases.cs"));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("OnDefinition")]
    [InlineData("OnImplementation")]
    public void HasDeviceFunctionAttribute_OnePartMarked_TrueFromEitherPart(string methodName)
    {
        var (definition, implementation) = Parts(methodName);

        Assert.True(definition.HasDeviceFunctionAttribute());
        Assert.True(implementation.HasDeviceFunctionAttribute());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HasDeviceFunctionAttribute_NoPartMarked_FalseFromEitherPart()
    {
        var (definition, implementation) = Parts("OnNeither");

        Assert.False(definition.HasDeviceFunctionAttribute());
        Assert.False(implementation.HasDeviceFunctionAttribute());
    }

    private static (IMethodSymbol Definition, IMethodSymbol Implementation) Parts(string methodName)
    {
        var type = s_compilation.GetTypeByMetadataName("DeviceFunctionPartials.Functions")
            ?? throw new InvalidOperationException("Type 'Functions' was not found.");
        var definition = type.GetMembers(methodName).OfType<IMethodSymbol>().Single();
        var implementation = definition.PartialImplementationPart
            ?? throw new InvalidOperationException($"Expected PartialImplementationPart for '{methodName}'.");
        Assert.NotSame(definition, implementation);
        return (definition, implementation);
    }
}
