namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Decides the CPU <c>Launch{Kernel}Ptr</c> launcher of a kernel: the native arguments that it passes to the native
/// launcher export through an unmanaged function pointer, and what it does on the managed CPU path.
/// <see cref="CpuPointerLaunchEmitter"/> writes it.
/// </summary>
internal readonly struct CpuPointerLaunchPlan
{
    private CpuPointerLaunchPlan(CpuNativeArgumentPlan arguments, string pointerLauncherName, string launcherName)
    {
        Arguments = arguments;
        PointerLauncherName = pointerLauncherName;
        LauncherName = launcherName;
    }

    /// <summary>
    /// The parameters of the native launcher and the form of each argument
    /// (<see cref="CpuNativeArgumentPlan.CreateForPointerLauncher"/>).
    /// </summary>
    public CpuNativeArgumentPlan Arguments { get; }

    /// <summary>
    /// The pointer launcher that the caller called, which the <c>NotSupportedException</c> of the managed CPU path
    /// (<c>CpuKernelLoader.ThrowIfManagedForPointer</c>) names: the managed path does not run a pointer launcher yet.
    /// </summary>
    // [WHY] The managed path runs the user's C# kernel, whose parameters are the declared types (T[], Span<T>, ...);
    // binding the caller's addresses to them is not written yet, so the launcher names the two ways that run
    public string PointerLauncherName { get; }

    /// <summary>The launcher that runs on both paths, which the same exception names.</summary>
    public string LauncherName { get; }

    /// <summary>Plans the CPU pointer launcher of <paramref name="kernel"/>.</summary>
    public static CpuPointerLaunchPlan Create(in KernelHostModel kernel) =>
        new(
            CpuNativeArgumentPlan.CreateForPointerLauncher(kernel),
            KernelHostNames.GetTypedPointerLaunchName(kernel),
            KernelHostNames.GetLaunchName(kernel));
}
