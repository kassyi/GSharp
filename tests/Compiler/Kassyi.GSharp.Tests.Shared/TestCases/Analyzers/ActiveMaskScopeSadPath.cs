using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Analyzers;

// The scope of Warp.ActiveMask(ActiveMaskScope) has no value on the GPU: an argument that is not a constant (GSH0012) would
// run its side effects on the CPU paths only; the constant spellings are accepted
public static partial class ActiveMaskScopeSadPath
{
    private const ActiveMaskScope ConstantScope = ActiveMaskScope.AnyIteration;

    [GpuKernel]
    public static void ScopeKernel(uint[] data, ActiveMaskScope scope)
    {
        int i = 0;
        data[0] = Warp.ActiveMask(scope);
        data[1] = Warp.ActiveMask((ActiveMaskScope)(i++ * 0));
        data[2] = Warp.ActiveMask(ScopeOf(data));
        data[3] = Warp.ActiveMask(ActiveMaskScope.AnyIteration);
        data[4] = Warp.ActiveMask(ConstantScope);
        data[5] = Warp.ActiveMask(scope: ConstantScope);
        data[6] = Warp.ActiveMask();
    }

    private static ActiveMaskScope ScopeOf(uint[] data) => (ActiveMaskScope)data.Length;
}
