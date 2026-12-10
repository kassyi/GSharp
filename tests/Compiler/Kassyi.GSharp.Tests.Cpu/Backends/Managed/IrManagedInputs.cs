#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Managed;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Managed;

/// <summary>The device functions of the managed route input file, as fronts and decided bodies.</summary>
internal static class IrManagedInputs
{
    public const string Cases = "Ir/IrManagedDeviceFunctions.cs";
    public const string Type = "IrManagedCases.IrManagedDeviceFunctions";

    public static ManagedBodyProfile Profile() => ManagedBodyProfile.Create(new StandardCppDialect());

    public static IMethodSymbol Method(string name) =>
        IrTestCases.FindMethod(IrTestCases.Compile(Cases), Type, name);

    public static IrBodyFront Front(string name) =>
        IrBodyFronts.Create(Method(name), IrTestCases.Compile(Cases), CancellationToken.None);

    public static IrDecidedBody Decided(string name)
    {
        var profile = Profile();
        return IrBodyStages.TryDecide(Front(name), profile.Splits, profile.DecisionDialect, IrDecisions.Decide,
                   out _, out _) ??
               throw new InvalidOperationException($"{name} is not decided.");
    }
}
