#nullable enable
using System;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public static partial class CSharp7Forms
    {
        [GpuKernel]
        public static void ConstantPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int v = o[t];
            o[t] = v is 0 ? 1 : 2;
            o[t] += v is -16 ? 1 : 0;
        }

        [GpuKernel]
        public static void VarPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = o[t] is var w ? w + 1 : 0;
        }

        [GpuKernel]
        public static void SwitchPatternLabelsKernel(int[] o)
        {
            int t = ThreadIndex.X;
            switch (o[t])
            {
                case int i when i > 10:
                    o[t] = 1;
                    break;
                case 1 when t > 0:
                    o[t] = 2;
                    break;
                default:
                    o[t] = 3;
                    break;
            }
        }

        [GpuKernel]
        public static void SwitchOnNullableKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int? n = t % 2 == 0 ? t : null;
            switch (n)
            {
                case null:
                    o[t] = -1;
                    break;
                default:
                    o[t] = 1;
                    break;
            }
        }

        [GpuKernel]
        public static void LocalFunctionBarrierKernel(int[] o)
        {
            int t = ThreadIndex.X;

            void Step()
            {
                Gpu.SyncThreads();
            }

            Step();
            o[t] = t;
        }

        [GpuKernel]
        public static void LocalFunctionParamsKernel(int[] o)
        {
            int t = ThreadIndex.X;

            int Count(params int[] values) => values.Length;

            o[t] = Count(1, 2, t);
        }

        [GpuDeviceFunction]
        public static async ValueTask<int> AsyncDeviceFunction(int v)
        {
            await Task.Yield();
            return v;
        }
    }
}
