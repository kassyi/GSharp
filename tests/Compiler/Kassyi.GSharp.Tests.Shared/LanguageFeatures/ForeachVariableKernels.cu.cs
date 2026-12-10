#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    /// <summary>A struct whose method writes its own field, called on an iteration variable or a using
    /// variable.</summary>
    public partial struct ForeachCounter
    {
        public int X;

        [GpuDeviceFunction]
        public void Add(int n) => X += n;
    }

    /// <summary>A disposable struct: its using variable is read-only in C#, but not one of the cases that get a
    /// defensive copy.</summary>
    public partial struct UsingCounter : IDisposable
    {
        public int X;

        [GpuDeviceFunction]
        public void Add(int n) => X += n;

        [GpuDeviceFunction]
        public void Dispose()
        {
        }
    }

    /// <summary>
    /// A method called on a <c>foreach</c> or <c>using</c> variable changes the variable. C# makes a defensive copy
    /// only for an <c>in</c> argument, a <c>readonly</c> field and a <c>ref readonly</c> variable, so the array and the
    /// span that the loop reads stay as they were.
    /// </summary>
    public static partial class ForeachVariableKernels
    {
        // The encoded result: the sum of the iteration variables after the call, and the first element of the source
        [GpuDeviceFunction]
        public static int MutatingCallStructArray(int t)
        {
            ForeachCounter[] items = [new ForeachCounter { X = 1 + t }, new ForeachCounter { X = 2 + t }];
            int sum = 0;
            foreach (ForeachCounter c in items)
            {
                c.Add(5);
                sum += c.X;
            }

            return sum * 1000 + items[0].X;
        }

        [GpuKernel]
        public static void MutatingCallStructArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MutatingCallStructArray(t);
        }

        // The same loop with a barrier in the body, which the CPU state machine lowers differently. The array is a
        // kernel argument: a local array kept across a barrier reads a dead stack array on the native state machine
        [GpuDeviceFunction]
        public static int MutatingCallBarrierInBody(ForeachCounter[] items)
        {
            int sum = 0;
            foreach (ForeachCounter c in items)
            {
                c.Add(5);
                Gpu.SyncThreads();
                sum += c.X;
            }

            return sum * 1000 + items[0].X;
        }

        [GpuKernel]
        public static void MutatingCallBarrierInBodyKernel(ForeachCounter[] items, int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MutatingCallBarrierInBody(items);
        }

        [GpuDeviceFunction]
        public static int MutatingCallSpan(int t)
        {
            ForeachCounter[] items = [new ForeachCounter { X = 1 + t }, new ForeachCounter { X = 2 + t }];
            Span<ForeachCounter> view = items;
            int sum = 0;
            foreach (ForeachCounter c in view)
            {
                c.Add(5);
                sum += c.X;
            }

            return sum * 1000 + items[0].X;
        }

        [GpuKernel]
        public static void MutatingCallSpanKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MutatingCallSpan(t);
        }

        // A ref iteration variable is the element itself: the call changes the source
        [GpuDeviceFunction]
        public static int MutatingCallRefSpan(int t)
        {
            ForeachCounter[] items = [new ForeachCounter { X = 1 + t }, new ForeachCounter { X = 2 + t }];
            Span<ForeachCounter> view = items;
            int sum = 0;
            foreach (ref ForeachCounter c in view)
            {
                c.Add(5);
                sum += c.X;
            }

            return sum * 1000 + items[0].X;
        }

        [GpuKernel]
        public static void MutatingCallRefSpanKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MutatingCallRefSpan(t);
        }

        [GpuDeviceFunction]
        public static int MutatingCallUsingVariable(int t)
        {
            using var counter = new UsingCounter { X = t };
            counter.Add(5);
            return counter.X;
        }

        [GpuKernel]
        public static void MutatingCallUsingVariableKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = MutatingCallUsingVariable(t);
        }
    }
}
