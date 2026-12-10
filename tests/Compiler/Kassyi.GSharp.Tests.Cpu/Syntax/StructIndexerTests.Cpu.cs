using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

public partial class StructIndexerTests
{
    static partial void RunManagedPathIfSupported(Action check)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            check();
        }
    }

    static partial void RunCSharpPathIfSupported(Action check)
    {
        using (GpuExecution.Use(KernelExecution.CSharp))
        {
            check();
        }
    }
}
