namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>How the C++ writer spells a <c>return</c>: the kind of callable whose body it writes.</summary>
internal enum IrCppReturnForm
{
    /// <summary>A device function: <c>return;</c> or <c>return &lt;value&gt;;</c>.</summary>
    DeviceFunction,

    /// <summary>A kernel without a result: <c>return;</c>.</summary>
    KernelVoid,

    /// <summary>
    /// A kernel whose result goes to the result buffer: <c>&lt;buffer&gt;[&lt;global thread index&gt;] = &lt;value&gt;;</c>
    /// and then <c>return;</c>.
    /// </summary>
    KernelResultBuffer
}
