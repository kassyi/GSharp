using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Kassyi.GSharp.Cryptography;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

[TestTarget(ExecutionTarget.CpuExecution)]
public class CpuKernelLoaderTests
{
    private delegate void EmptyDelegate();

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void CpuLoader_ShortBuffer_ThrowsInvalidOperationException()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(tempFile, new byte[63]); // Less than 64 bytes
            
            var ex = Assert.Throws<InvalidOperationException>(() =>
            {
                CpuKernelLoader.LoadAotKernelPtr("dummy_kernel", tempFile);
            });
            Assert.Contains("too small", ex.Message);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void CpuLoader_HashMismatch_ThrowsInvalidOperationException()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            byte[] dummyBinary = "INVALID_DLL_CONTENT"u8.ToArray();
            byte[] invalidSignature = new byte[64]; // all zeros, incorrect
            byte[] fileContent = [..dummyBinary, ..invalidSignature];
            File.WriteAllBytes(tempFile, fileContent);

            var ex = Assert.Throws<InvalidOperationException>(() =>
            {
                CpuKernelLoader.LoadAotKernel<EmptyDelegate>("dummy_kernel", tempFile);
            });
            Assert.Contains("signature", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void CpuLoader_ValidSignatureWithMissingNativeDll_FailsAtNativeLibraryLoad()
    {
        var tempFile = Path.GetTempFileName();
        var dllFile = tempFile + ".dll";
        try
        {
            byte[] dummyBinary = "INVALID_DLL_CONTENT"u8.ToArray();
            byte[] validSignature = Ed25519.Sign(dummyBinary, Ed25519.DefaultDevKeySeed);
            byte[] fileContent = [..dummyBinary, ..validSignature];
            File.WriteAllBytes(dllFile, fileContent);

            Assert.ThrowsAny<Exception>(() =>
            {
                CpuKernelLoader.LoadAotKernelPtr("dummy_kernel", dllFile);
            });
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
            if (File.Exists(dllFile)) File.Delete(dllFile);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ConsumeLastErrorDelegate(out IntPtr outMessage);

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void CpuLoader_LoadPtrAndDelegateForSameExport_DoesNotCollide()
    {
        var ext = OperatingSystem.IsWindows() ? "*.dll" : "*.so";
        var candidates = Directory.GetFiles(AppContext.BaseDirectory, $"Kassyi.GSharp.Kernels_*{ext}");
        if (candidates.Length == 0)
        {
            return;
        }

        var aotDll = candidates[0];

        var ptr = CpuKernelLoader.LoadAotKernelPtr("__gsharp_consume_last_error", aotDll);
        Assert.NotEqual(IntPtr.Zero, ptr);

        var del = CpuKernelLoader.LoadAotKernel<ConsumeLastErrorDelegate>("__gsharp_consume_last_error", aotDll);
        Assert.NotNull(del);
        _ = del(out _);

        var ptrAgain = CpuKernelLoader.LoadAotKernelPtr("__gsharp_consume_last_error", aotDll);
        Assert.Equal(ptr, ptrAgain);
    }

    // The path the generated classes hold: the library of the module next to the app, for this architecture
    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void ModulePath_AppendsTheArchitectureAndTheExtensionToTheStemInTheBaseDirectory()
    {
        var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "_arm64" : "_x64";

        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "Kassyi.GSharp.Kernels_My_x00002eLib" + architecture + ".dll"),
            CpuKernelLoader.ModulePath("Kassyi.GSharp.Kernels_My_x00002eLib"));
    }

    // The managed CPU path does not run a pointer launcher yet: the launcher throws before it loads the library
    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfManagedForPointer_ManagedScope_ThrowsNamingBothLaunchers()
    {
        var existing = typeof(CpuKernelLoaderTests).Assembly.Location;

        using (GpuExecution.Use(KernelExecution.Managed))
        {
            var error = Assert.Throws<NotSupportedException>(() =>
                CpuKernelLoader.ThrowIfManagedForPointer(existing, "LaunchAddKernelPtr", "LaunchAddKernel"));
            Assert.Equal(
                "LaunchAddKernelPtr runs only on the native CPU path: the managed CPU path (KernelExecution.Managed, " +
                "or a build without the native library) does not run pointer launchers yet. Build the native " +
                "library, or call LaunchAddKernel, which runs on both paths.",
                error.Message);
        }
    }

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfManagedForPointer_LibraryMissing_Throws()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dll");

        Assert.Throws<NotSupportedException>(() =>
            CpuKernelLoader.ThrowIfManagedForPointer(missing, "LaunchAddKernelPtr", "LaunchAddKernel"));
    }

    [Fact]
    [Category(TestCategory.Runtime)]
    [Scenario(TestScenario.HappyPath)]
    public void ThrowIfManagedForPointer_ExistingLibraryOnTheDefaultPath_DoesNotThrow()
    {
        var existing = typeof(CpuKernelLoaderTests).Assembly.Location;

        Assert.Null(Record.Exception(() =>
            CpuKernelLoader.ThrowIfManagedForPointer(existing, "LaunchAddKernelPtr", "LaunchAddKernel")));
    }
}
