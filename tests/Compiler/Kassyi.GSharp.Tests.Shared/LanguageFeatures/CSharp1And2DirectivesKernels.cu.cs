#define PROBE_A
#define PROBE_B
#undef PROBE_B
#nullable enable
using Kassyi.GSharp.Core;
#pragma checksum "Pragma.cs" "{406EA660-64CF-4C82-B6F0-42D48172A799}" "AB007F1C0A1B0C"
[module: System.Diagnostics.CodeAnalysis.SuppressMessage("Category", "Id")]

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // PreprocessorConditional
    public static partial class PreprocessorConditionalKernels
    {

        [GpuDeviceFunction]
        public static int PreprocessorConditional(int t, int[] a)
        {
            int r = 0;

    #if PROBE_A
            r += 1;
    #else
            r += 100;
    #endif
    #if PROBE_B
            r += 10;
    #elif !PROBE_A
            r += 1000;
    #else
            r += 20;
    #endif
            #region body
            r += t;
            #endregion
            return r;
        }

        [GpuKernel]
        public static void PreprocessorConditionalKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

    #if PROBE_A
            r += 1;
    #else
            r += 100;
    #endif
    #if PROBE_B
            r += 10;
    #elif !PROBE_A
            r += 1000;
    #else
            r += 20;
    #endif
            #region body
            r += t;
            #endregion
            o[t] = r;
        }

        [GpuKernel]
        public static void PreprocessorConditionalCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PreprocessorConditional(t, a);
        }
    }

    // PragmaLineWarning
    public static partial class PragmaLineWarningKernels
    {

        [GpuDeviceFunction]
        public static int PragmaLineWarning(int t, int[] a)
        {
            #pragma warning disable CS0219
            int unused = 5;
    #pragma warning restore CS0219
            int r = t;

    #line 5000 "line-directive.cs"
            r += 1;
    #line default
    #line hidden
            r += 2;
    #line default
    #pragma warning disable CS1030
    #warning feature warning
    #pragma warning restore CS1030
            r += 3;
            return r;
        }

        [GpuKernel]
        public static void PragmaLineWarningKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            #pragma warning disable CS0219
            int unused = 5;
    #pragma warning restore CS0219
            int r = t;

    #line 5000 "line-directive.cs"
            r += 1;
    #line default
    #line hidden
            r += 2;
    #line default
    #pragma warning disable CS1030
    #warning feature warning
    #pragma warning restore CS1030
            r += 3;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PragmaLineWarningAfterBarrier(int t, int[] a)
        {
            #pragma warning disable CS0219
            int unused = 5;
    #pragma warning restore CS0219
            int r = t;
            Gpu.SyncThreads();
    #line 5000 "line-directive.cs"
            r += 1;
    #line default
    #line hidden
            r += 2;
    #line default
    #pragma warning disable CS1030
    #warning feature warning
    #pragma warning restore CS1030
            r += 3;
            return r;
        }

        [GpuKernel]
        public static void PragmaLineWarningAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PragmaLineWarningAfterBarrier(t, a);
        }
    }

    // PragmaChecksum
    public static partial class PragmaChecksumKernels
    {

        [GpuDeviceFunction]
        public static int PragmaChecksum(int t, int[] a)
        {

            int r = t;
            return r;
        }

        [GpuKernel]
        public static void PragmaChecksumKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PragmaChecksumAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = t;
            return r;
        }

        [GpuKernel]
        public static void PragmaChecksumAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PragmaChecksumAfterBarrier(t, a);
        }
    }

    // ModuleAttribute
    public static partial class ModuleAttributeKernels
    {

        [GpuDeviceFunction]
        public static int ModuleAttribute(int t, int[] a)
        {

            int r = t;
            return r;
        }

        [GpuKernel]
        public static void ModuleAttributeKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ModuleAttributeAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = t;
            return r;
        }

        [GpuKernel]
        public static void ModuleAttributeAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ModuleAttributeAfterBarrier(t, a);
        }
    }
}
