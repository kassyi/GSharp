namespace Kassyi.GSharp.Runtime.Aot;

using System;
using System.ComponentModel;
using System.Threading;
using Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The kernel that last launched through a generated CUDA launcher and reaches a device function that can call itself,
/// kept to explain the fault of a thread that ran out of stack.
/// </summary>
/// <remarks>
/// A CUDA thread has a stack of the size <c>CU_LIMIT_STACK_SIZE</c> of its context (1 KiB unless the program raised it).
/// A recursion that needs more writes below it and faults with <c>CUDA_ERROR_ILLEGAL_ADDRESS</c>, which comes with no
/// error record of G# and ends every launch of the context. The release build has no instruction for the check (the
/// CPU paths and the checked build report the place of the function), so the exception of that fault names the kernel
/// that may have caused it. A kernel that does not recurse does not note itself: the note names the last kernel that
/// does, whichever kernel faulted, and the message says so.
/// </remarks>
public static class RecursiveLaunchNote
{
    private static volatile Note? s_last;

    /// <summary>
    /// Notes that <paramref name="kernel"/> was launched and reaches the recursion of <paramref name="recursion"/>.
    /// For generated code only.
    /// </summary>
    /// <param name="kernel">The name of the kernel.</param>
    /// <param name="recursion">
    /// The device functions of the kernel that can call themselves, with their places in the user's source.
    /// </param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Launched(string kernel, string recursion) => s_last = new Note(kernel, recursion);

    /// <summary>
    /// The message of the exception for the kernel fault <paramref name="result"/> that comes with no error record of
    /// G#, or <see langword="null"/> when the fault is not one a recursion causes or no kernel with recursion was
    /// launched.
    /// </summary>
    internal static string? DescribeFault(CUresult result, string? fallbackMessage)
    {
        // Only an illegal address (700) is what a thread that runs past its stack faults with
        if ((int)result != 700 || Volatile.Read(ref s_last) is not { } note)
        {
            return null;
        }

        return $"{fallbackMessage ?? $"CUDA Error: {result}"}. The last kernel launched that reaches recursion is " +
               $"'{note.Kernel}' ({note.Recursion}). A thread whose recursion needs more stack than the stack limit of " +
               "the context (CU_LIMIT_STACK_SIZE, 1 KiB unless the program raised it with cuCtxSetLimit) faults " +
               "with this error, which may be the cause here. The context cannot be used after this error.";
    }

    /// <summary>Forgets the kernel noted last; for tests.</summary>
    internal static void Reset() => s_last = null;

    private sealed record Note(string Kernel, string Recursion);
}
