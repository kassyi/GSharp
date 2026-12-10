#nullable enable
using Kassyi.GSharp.Compiler.Backends.Managed;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Managed;

/// <summary>The cache of the managed route result.</summary>
[Category(TestCategory.Compiler)]
public class IrManagedBodyCacheTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void For_SecondRequest_ReturnsTheSameResult()
    {
        var front = IrManagedInputs.Front("ManagedReturnParameter");
        var profile = IrManagedInputs.Profile();
        var cache = new IrManagedBodyCache();

        var first = cache.For(profile, front);
        var second = cache.For(profile, front);

        Assert.Same(first, second);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void For_AnotherDialectType_Throws()
    {
        var front = IrManagedInputs.Front("ManagedReturnParameter");
        var cache = new IrManagedBodyCache();
        cache.For(IrManagedInputs.Profile(), front);

        Assert.Throws<InvalidOperationException>(() =>
            cache.For(ManagedBodyProfile.Create(new GSharpCudaDialect()), front));
    }
}
