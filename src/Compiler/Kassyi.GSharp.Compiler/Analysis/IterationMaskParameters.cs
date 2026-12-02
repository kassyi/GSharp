namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Which callables take the hidden iteration mask parameter of the CUDA dialect: the device functions and the local
/// functions that reach <c>Warp.ActiveMask()</c>.
/// </summary>
/// <remarks>
/// [WHY] Inside a loop, <c>Warp.ActiveMask()</c> holds only the lanes that are in the same iteration (the specification,
/// section 6.5). A callee cannot see the loop keys of its caller, so the caller passes the lanes of its own iteration
/// as an argument and the callee narrows <c>__activemask()</c> to them. A kernel has no caller: its mask is every lane.
/// <para>
/// The answer for a device function of another assembly is the <c>ReachesActiveMask</c> trait of its export record, the
/// same answer that decided whether its text takes the parameter; a record written by another G# is not imported at
/// all (<see cref="ImportedDeviceRecord.IsCompatible"/>), so a caller and a callee never disagree on the arity.
/// </para>
/// </remarks>
internal static class IterationMaskParameters
{
    /// <summary>
    /// Whether <paramref name="method"/> is emitted for <paramref name="dialect"/> with the hidden iteration mask as its
    /// last parameter: a CUDA device function or local function that reaches <c>Warp.ActiveMask()</c>.
    /// </summary>
    public static bool Takes(IMethodSymbol method, ITranspilerDialect dialect, Compilation compilation)
    {
        if (!dialect.IsCuda)
        {
            return false;
        }

        var function = method.ReducedFrom ?? method;
        if (function.MethodKind == MethodKind.LocalFunction)
        {
            return SuspensionAnalysis.LocalFunctionReachesActiveMask(function, compilation);
        }

        return DeviceFunctionTargets.IsEmittedDeviceFunction(function, dialect) &&
               !SyncIntrinsicClassifier.IsWarpActiveMask(function) &&
               SuspensionAnalysis.ReachesActiveMaskOnStack(function, compilation);
    }
}
