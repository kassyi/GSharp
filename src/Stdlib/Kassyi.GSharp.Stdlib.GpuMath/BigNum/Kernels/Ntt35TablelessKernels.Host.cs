namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

public static partial class Ntt35TablelessKernels
{
    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="MultiplyNttTablelessSharedRowResiduesKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveMultiplyNttTablelessSharedRowResiduesKernel()
    {
        WarmupFunctionPointerMultiplyNttTablelessSharedRowResiduesKernel();
        return __gsharp_host.__gsharp_functions.__gsharp_hfunc_MultiplyNttTablelessSharedRowResiduesKernel.Resolve();
    }

    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="MultiplyNttFusedMiddleSquareRowResiduesKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveMultiplyNttFusedMiddleSquareRowResiduesKernel()
    {
        WarmupFunctionPointerMultiplyNttFusedMiddleSquareRowResiduesKernel();
        return __gsharp_host.__gsharp_functions.__gsharp_hfunc_MultiplyNttFusedMiddleSquareRowResiduesKernel.Resolve();
    }

    /// <summary>
    /// Warms up the module error sites and resolves the <c>CUfunction</c> handle for
    /// <see cref="MultiplyNttFusedMiddleMultiplyRowResiduesKernel"/> in the active CUDA context.
    /// </summary>
    internal static IntPtr ResolveMultiplyNttFusedMiddleMultiplyRowResiduesKernel()
    {
        WarmupFunctionPointerMultiplyNttFusedMiddleMultiplyRowResiduesKernel();
        return __gsharp_host.__gsharp_functions.__gsharp_hfunc_MultiplyNttFusedMiddleMultiplyRowResiduesKernel.Resolve();
    }
}
