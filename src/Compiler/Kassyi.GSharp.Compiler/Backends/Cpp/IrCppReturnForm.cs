namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>How the C++ writer spells a <c>return</c>: the kind of callable whose body it writes.</summary>
internal enum IrCppReturnForm
{
    /// <summary>A device function: <c>return;</c> or <c>return &lt;value&gt;;</c>.</summary>
    DeviceFunction
}
