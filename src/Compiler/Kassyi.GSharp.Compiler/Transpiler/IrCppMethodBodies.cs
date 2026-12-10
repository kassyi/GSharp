using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>Chooses whether the body of a method is written from the IR.</summary>
internal static class IrCppMethodBodies
{
    /// <summary>
    /// The IR body of the method of <paramref name="plan"/> for <paramref name="dialect"/>, or <see langword="null"/>
    /// when the syntax route writes it: no IR route was asked for, or the method does not take the route.
    /// </summary>
    public static IrCppMethodBody? Create(in MethodEmissionPlan plan, ITranspilerDialect dialect)
    {
        if (!plan.AsksForIrRoutes)
        {
            return null;
        }

        var profile = CppBodyProfile.For(dialect);
        return plan.GetIrBodyFor(profile) is { } body
            ? new IrCppMethodBody(body, IrCppNames.Create(body, new TranspilerCppNameSource()), ReturnFormOf(in plan))
            : null;
    }

    private static IrCppReturnForm ReturnFormOf(in MethodEmissionPlan plan) =>
        plan.Kind == MethodEmissionKind.Kernel
            ? plan.HasAutoResult ? IrCppReturnForm.KernelResultBuffer : IrCppReturnForm.KernelVoid
            : IrCppReturnForm.DeviceFunction;
}
