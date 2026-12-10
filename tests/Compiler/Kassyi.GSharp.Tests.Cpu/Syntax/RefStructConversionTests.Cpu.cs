using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Differential;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

public partial class RefStructConversionTests
{
    static partial void RunManagedPathIfSupported(Action check)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            check();
        }
    }

    static partial void RequireNativePathIfCpu() =>
        DiffPaths.EnsureNativeLibrary(DiffPaths.NativeLibraryPath(typeof(RefStructConversionTests).Assembly));
}
