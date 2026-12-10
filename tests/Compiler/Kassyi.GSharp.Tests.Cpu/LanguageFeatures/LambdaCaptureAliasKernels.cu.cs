#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.LanguageFeatures
{
    /// <summary>
    /// Lambdas that are kept after the scope of a variable they capture, where a ref local writes the variable, a local
    /// function is used above its declaration, or the delegate is kept in a local outside the loop. The delegates stay
    /// in one thread of the CPU paths: CUDA cannot store a delegate yet.
    /// </summary>
    public static partial class LambdaCaptureAliasKernels
    {
        // The ref local writes the variable before the lambda is made: the copy holds the written value
        [GpuDeviceFunction]
        public static int RefLocalWrittenBeforeLambda(int t)
        {
            Func<int> k = () => -1;
            {
                int x = t;
                ref int r = ref x;
                r = 100 + t;
                k = () => x;
            }

            return k();
        }

        [GpuKernel]
        public static void RefLocalWrittenBeforeLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = RefLocalWrittenBeforeLambda(t);
        }

        // The same through a ref to a field of a struct variable
        [GpuDeviceFunction]
        public static int RefFieldWrittenBeforeLambda(int t)
        {
            Func<int> k = () => -1;
            {
                LambdaCaptureBox s = default;
                s.X = t;
                ref int f = ref s.X;
                f = 200 + t;
                k = () => s.X;
            }

            return k();
        }

        [GpuKernel]
        public static void RefFieldWrittenBeforeLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = RefFieldWrittenBeforeLambda(t);
        }

        // The local function is written in front of its first use, and nothing writes j after that point
        [GpuDeviceFunction]
        public static int LocalFunctionConvertedBeforeDeclaration(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                j += 100;
                if (i == 1)
                {
                    k = F;
                }

                int F() => j;
            }

            return k();
        }

        [GpuKernel]
        public static void LocalFunctionConvertedBeforeDeclarationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LocalFunctionConvertedBeforeDeclaration(t);
        }

        // A call above the declaration writes the local function there, and nothing writes j after it
        [GpuDeviceFunction]
        public static int LocalFunctionCalledBeforeDeclaration(int t)
        {
            Func<int> k = () => -1;
            int sink = 0;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                j += 100;
                sink += F();
                if (i == 1)
                {
                    k = F;
                }

                int F() => j;
            }

            return k() + sink * 0;
        }

        [GpuKernel]
        public static void LocalFunctionCalledBeforeDeclarationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LocalFunctionCalledBeforeDeclaration(t);
        }

        // The delegate is outside the loop and is called only after it is stored in the iteration: the closure sees j
        // += 1
        [GpuDeviceFunction]
        public static int HolderOutsideCalledInIteration(int t)
        {
            Func<int> k = () => -1;
            int sum = 0;
            for (int i = 0; i < 3; i++)
            {
                int j = t + i;
                k = () => j;
                j += 1;
                sum += k();
            }

            return sum;
        }

        [GpuKernel]
        public static void HolderOutsideCalledInIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HolderOutsideCalledInIteration(t);
        }

        // The calls are in a loop of the iteration, with writes between them: a copy would miss them
        [GpuDeviceFunction]
        public static int HolderOutsideCalledInInnerLoop(int t)
        {
            Func<int> k = () => -1;
            int sum = 0;
            for (int i = 0; i < 3; i++)
            {
                int j = t + i;
                k = () => j;
                for (int n = 0; n < 2; n++)
                {
                    j += 1;
                    sum += k();
                }
            }

            return sum;
        }

        [GpuKernel]
        public static void HolderOutsideCalledInInnerLoopKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HolderOutsideCalledInInnerLoop(t);
        }
    }
}
