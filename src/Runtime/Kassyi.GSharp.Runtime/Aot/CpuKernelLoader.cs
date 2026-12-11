using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Aot;

/// <summary>
/// Loads compiled native CPU kernel libraries and manages delegate bindings.
/// </summary>
public static class CpuKernelLoader
{
    // Module cache: normalized DLL path -> Lazy<IntPtr> module handle
    private static readonly ConcurrentDictionary<string, Lazy<IntPtr>> s_moduleCache = new(StringComparer.OrdinalIgnoreCase);

    // Export symbol cache: (normalized DLL path, kernel name) -> native function pointer
    private static readonly ConcurrentDictionary<(string DllPath, string KernelName), IntPtr> s_exportCache = new();

    // Typed delegate cache: (normalized DLL path, kernel name, delegate type) -> marshaled Delegate
    private static readonly ConcurrentDictionary<(string DllPath, string KernelName, Type DelegateType), Delegate> s_delegateCache = new();

    /// <summary>
    /// Determines whether the managed execution fallback should be used: under <see cref="KernelExecution.Managed"/>
    /// (<see cref="GpuExecution.Use"/>), or when the native library is not there.
    /// </summary>
    /// <param name="dllPath">The path to the native DLL to check.</param>
    /// <returns><see langword="true"/> if managed execution should be used; otherwise, <see langword="false"/>.</returns>
    public static bool ShouldUseManagedExecution(string dllPath) =>
        GpuExecution.Current == KernelExecution.Managed || !File.Exists(dllPath);

    /// <summary>
    /// The path of the native CPU library of a module for this process architecture: the file
    /// <c>{stem}_x64.dll</c> (<c>{stem}_arm64.dll</c> on Arm64) in <see cref="AppContext.BaseDirectory"/>. For
    /// generated code only: the generated module context class of the assembly reads it once into a static field.
    /// </summary>
    /// <param name="stem">The file name of the module without architecture and extension.</param>
    /// <returns>The path of the native library.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static string ModulePath(string stem)
    {
        var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "_arm64" : "_x64";
        return Path.Combine(AppContext.BaseDirectory, $"{stem}{architecture}.dll");
    }

    /// <summary>
    /// Throws <see cref="NotSupportedException"/> when the managed CPU path is in use
    /// (<see cref="ShouldUseManagedExecution"/>), which does not run a <c>Launch{Kernel}Ptr</c> launcher yet. For
    /// generated code only: the pointer launcher calls it before it loads the native library.
    /// </summary>
    /// <param name="dllPath">The path to the native DLL.</param>
    /// <param name="pointerLauncherName">The pointer launcher that the caller called, for the message.</param>
    /// <param name="launcherName">The launcher that runs on both paths, for the message.</param>
    /// <exception cref="NotSupportedException">The managed CPU path is in use.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ThrowIfManagedForPointer(string dllPath, string pointerLauncherName, string launcherName)
    {
        if (ShouldUseManagedExecution(dllPath))
        {
            throw new NotSupportedException(
                $"{pointerLauncherName} runs only on the native CPU path: the managed CPU path " +
                "(KernelExecution.Managed, or a build without the native library) does not run pointer launchers " +
                "yet. " +
                $"Build the native library, or call {launcherName}, which runs on both paths.");
        }
    }

    /// <summary>
    /// Unloads all cached CPU modules and clears the in-memory cache to reclaim memory.
    /// </summary>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static void Shutdown()
    {
        s_delegateCache.Clear();
        s_exportCache.Clear();

        foreach (var pair in s_moduleCache)
        {
            if (!pair.Value.IsValueCreated)
            {
                continue;
            }

            try
            {
                NativeLibrary.Free(pair.Value.Value);
            }
            // smell-scan: ignore swallowed-exception -- the failure is reported through Logger.Warning; shutdown frees
            // every other library instead of stopping at the first failure
            catch (Exception ex)
            {
                Logger.Warning(nameof(CpuKernelLoader), $"Failed to free native library '{pair.Key}' during shutdown: {ex.Message}");
            }
        }

        s_moduleCache.Clear();
    }

    /// <summary>
    /// Loads an AOT-compiled native CPU library and returns a raw function pointer.
    /// </summary>
    /// <param name="kernelName">The name of the exported kernel function.</param>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <returns>A native function pointer (<see cref="IntPtr"/>) to the exported kernel.</returns>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static IntPtr LoadAotKernelPtr(string kernelName, string dllPath)
    {
        var fullPath = Path.GetFullPath(dllPath);
        var exportKey = (fullPath, kernelName);
        if (s_exportCache.TryGetValue(exportKey, out var cachedPtr))
        {
            return cachedPtr;
        }

        var module = GetOrLoadModule(fullPath);
        if (!NativeLibrary.TryGetExport(module, kernelName, out var hfunc))
        {
            throw new InvalidOperationException(
                $"Failed to find exported function '{kernelName}' in {dllPath}. Did you forget extern \"C\" __declspec(dllexport)?");
        }

        return s_exportCache.GetOrAdd(exportKey, hfunc);
    }

    /// <summary>
    /// Loads an AOT-compiled native CPU library and returns a strongly-typed delegate.
    /// </summary>
    /// <typeparam name="TDelegate">The delegate type matching the native kernel signature.</typeparam>
    /// <param name="kernelName">The name of the exported kernel function.</param>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <returns>A strongly-typed delegate of type <typeparamref name="TDelegate"/> wrapping the native kernel function.</returns>
    // ReSharper disable once UnusedMember.Global -- Public API exposed for runtime consumers
    public static TDelegate LoadAotKernel<TDelegate>(string kernelName, string dllPath)
        where TDelegate : Delegate
    {
        var fullPath = Path.GetFullPath(dllPath);
        var delegateKey = (fullPath, kernelName, typeof(TDelegate));
        if (s_delegateCache.TryGetValue(delegateKey, out var cachedDelegate))
        {
            return (TDelegate)cachedDelegate;
        }

        var fnPtr = LoadAotKernelPtr(kernelName, fullPath);
        var typedDelegate = Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
        return (TDelegate)s_delegateCache.GetOrAdd(delegateKey, typedDelegate);
    }

    /// <summary>
    /// Loads a native CPU kernel as <see cref="LoadAotKernel{TDelegate}(string, string)"/> does, then registers the
    /// error site table of its library (<see cref="RegisterErrorSites"/>). For generated code only.
    /// </summary>
    /// <typeparam name="TDelegate">The delegate type matching the native kernel signature.</typeparam>
    /// <param name="kernelName">The name of the exported kernel function.</param>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <param name="errorSites">The 1-based error site table.</param>
    /// <returns>A strongly-typed delegate of type <typeparamref name="TDelegate"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TDelegate LoadAotKernel<TDelegate>(string kernelName, string dllPath,
        ReadOnlySpan<GSharpErrorSite> errorSites)
        where TDelegate : Delegate
    {
        var kernel = LoadAotKernel<TDelegate>(kernelName, dllPath);
        RegisterErrorSites(dllPath, errorSites);
        return kernel;
    }

    /// <summary>
    /// Loads a native CPU kernel as <see cref="LoadAotKernelPtr(string, string)"/> does, then registers the error site
    /// table of its library (<see cref="RegisterErrorSites"/>). For generated code only.
    /// </summary>
    /// <param name="kernelName">The name of the exported kernel function.</param>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <param name="errorSites">The 1-based error site table.</param>
    /// <returns>A native function pointer to the exported kernel.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IntPtr LoadAotKernelPtr(string kernelName, string dllPath, ReadOnlySpan<GSharpErrorSite> errorSites)
    {
        var kernel = LoadAotKernelPtr(kernelName, dllPath);
        RegisterErrorSites(dllPath, errorSites);
        return kernel;
    }

    /// <summary>
    /// Registers an error site table for the specified native CPU DLL.
    /// </summary>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <param name="sites">The 1-based error site table.</param>
    public static void RegisterErrorSites(string dllPath, ReadOnlySpan<GSharpErrorSite> sites)
    {
        var fullPath = Path.GetFullPath(dllPath);
        _ = GSharpErrorMapper.RegisterErrorSites(fullPath, sites);
    }

    private static IntPtr GetOrLoadModule(string fullPath)
    {
        var lazyModule = s_moduleCache.GetOrAdd(
            fullPath,
            static path => new Lazy<IntPtr>(() => LoadVerifiedModule(path), LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return lazyModule.Value;
        }
        catch
        {
            s_moduleCache.TryRemove(fullPath, out _);
            throw;
        }
    }

    private static IntPtr LoadVerifiedModule(string fullPath)
    {
        var fileData = File.ReadAllBytes(fullPath);

        // Validate embedded signature. Throws InvalidOperationException on mismatch.
        _ = AotSignatureValidator.ExtractAndVerify(fileData);

        return NativeLibrary.Load(fullPath);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetLastErrorDelegate(out IntPtr outMessage);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetLastErrorDetailsDelegate(
        out IntPtr outMessage,
        out uint outSiteId,
        out uint outThreadLinear,
        out uint outBlockX,
        out uint outBlockYZ);

    /// <summary>
    /// Checks the native runtime error slot in the specified CPU AOT library and throws the corresponding managed exception if an error occurred.
    /// </summary>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    public static void ThrowIfNativeError(string dllPath)
    {
        if (TakeNativeError(dllPath) is { } error)
        {
            throw error;
        }
    }

    /// <summary>
    /// Checks the native runtime error slot like <see cref="ThrowIfNativeError"/> and returns the exception instead of
    /// throwing it, so that a launcher can give the caller the <c>ref</c> / <c>out</c> arrays the kernel assigned before
    /// it failed (C# assigns through the alias at once) and then throw it.
    /// </summary>
    /// <param name="dllPath">The file path to the native dynamic library.</param>
    /// <returns>The exception of the recorded error, or <see langword="null"/> when there is none.</returns>
    public static Exception? TakeNativeError(string dllPath)
    {
        var fullPath = Path.GetFullPath(dllPath);
        var module = GetOrLoadModule(fullPath);

        if (NativeLibrary.TryGetExport(module, "__gsharp_consume_last_error_details", out _))
        {
            var consumeDetails = LoadAotKernel<GetLastErrorDetailsDelegate>("__gsharp_consume_last_error_details", fullPath);
            var detailedCode = consumeDetails(
                out var detailedMsgPtr,
                out var siteId,
                out var threadLinear,
                out var blockX,
                out var blockYZ);
            if (detailedCode == 0)
            {
                return null;
            }

            var detailedMessage = detailedMsgPtr != IntPtr.Zero
                ? Marshal.PtrToStringUTF8(detailedMsgPtr)
                : null;

            var (bx, by, bz) = GSharpErrorMapper.UnpackBlockIndex(blockX, blockYZ);

            return GSharpErrorMapper.CreateException(
                (GSharpErrorCode)detailedCode,
                siteId,
                moduleId: 0u,
                threadLinear,
                (bx, by, bz),
                innerException: null,
                explicitMessage: detailedMessage,
                preserveRawMessageWhenNoSite: true);
        }

        var consumeLastError = LoadAotKernel<GetLastErrorDelegate>("__gsharp_consume_last_error", fullPath);
        var errorCode = consumeLastError(out var msgPtr);
        if (errorCode == 0)
        {
            return null;
        }

        // The native error slot holds UTF-8 text (a message may name a source file with non-ASCII characters)
        var message = msgPtr != IntPtr.Zero
            ? Marshal.PtrToStringUTF8(msgPtr) ?? "Unknown G# CPU runtime error."
            : "Unknown G# CPU runtime error.";

        return GSharpErrorMapper.CreateException(
            (GSharpErrorCode)errorCode,
            siteId: 0u,
            moduleId: 0u,
            threadLinear: 0u,
            (0, 0, 0),
            innerException: null,
            explicitMessage: message,
            preserveRawMessageWhenNoSite: true);
    }
}
