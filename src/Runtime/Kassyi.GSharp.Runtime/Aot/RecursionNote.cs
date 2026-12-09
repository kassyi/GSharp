namespace Kassyi.GSharp.Runtime.Aot;

using System.ComponentModel;

/// <summary>
/// A kernel and the device functions it reaches that can call themselves, made once by the generated launcher of the
/// kernel and handed to <see cref="RecursiveLaunchNote.Launched"/> at every launch. For generated code only.
/// </summary>
/// <param name="kernel">The name of the kernel.</param>
/// <param name="recursion">
/// The device functions of the kernel that can call themselves, with their places in the user's source.
/// </param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class RecursionNote(string kernel, string recursion)
{
    internal string Kernel { get; } = kernel;

    internal string Recursion { get; } = recursion;
}
