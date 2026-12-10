#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.LanguageFeatures
{
    /// <summary>A struct with a readonly member, which a copy of an iteration variable can call.</summary>
    public partial struct LambdaCaptureBox
    {
        public int X;

        [GpuDeviceFunction]
        public readonly int Twice() => X * 2;
    }

    /// <summary>
    /// Lambdas that are kept after the scope of a variable they capture. C# keeps the variable as long as the delegate
    /// lives and makes a new one for each iteration; G# copies a variable that cannot differ from the copy into the C++
    /// closure. The delegates stay inside one thread of the CPU paths: CUDA cannot store a delegate yet.
    /// </summary>
    public static partial class LambdaCaptureKernels
    {
        [GpuDeviceFunction]
        private static bool TryNext(ref int i, out int j)
        {
            i++;
            j = i * 10;
            return i < 3;
        }

        [GpuDeviceFunction]
        private static bool TryAt(int q, int t, out int v)
        {
            v = t + q * 10 + 1;
            return true;
        }

        // A foreach variable is a new variable for each iteration: the lambda made in the second one keeps it after the
        // loop
        [GpuDeviceFunction]
        public static int ForeachVariableKeptPastIteration(int t)
        {
            int[] src = [t, t + 1, t + 2];
            Func<int> k = () => -1;
            foreach (int e in src)
            {
                if (e == t + 1)
                {
                    k = () => e * 100 + 20;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void ForeachVariableKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ForeachVariableKeptPastIteration(t);
        }

        [GpuDeviceFunction]
        public static int LoopBodyLocalKeptPastIteration(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                if (i == 1)
                {
                    k = () => j;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void LoopBodyLocalKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LoopBodyLocalKeptPastIteration(t);
        }

        // Every write is before the lambda is made, so the copy is the value C# reads
        [GpuDeviceFunction]
        public static int BlockLocalKeptPastBlock(int t)
        {
            Func<int> k = () => -1;
            {
                int j = 3 * t;
                j += 1;
                k = () => j;
            }

            return k();
        }

        [GpuKernel]
        public static void BlockLocalKeptPastBlockKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = BlockLocalKeptPastBlock(t);
        }

        [GpuDeviceFunction]
        public static int LocalFunctionConvertedKeptPastIteration(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                int F() => j;
                if (i == 1)
                {
                    k = F;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void LocalFunctionConvertedKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LocalFunctionConvertedKeptPastIteration(t);
        }

        // The copy is read through a readonly member, which the closure may call
        [GpuDeviceFunction]
        public static int ForeachStructVariableReadonlyCall(int t)
        {
            LambdaCaptureBox[] src = [new LambdaCaptureBox { X = t }, new LambdaCaptureBox { X = t + 1 }];
            Func<int> k = () => -1;
            foreach (LambdaCaptureBox b in src)
            {
                if (b.X == t + 1)
                {
                    k = () => b.Twice();
                }
            }

            return k();
        }

        [GpuKernel]
        public static void ForeachStructVariableReadonlyCallKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ForeachStructVariableReadonlyCall(t);
        }

        // Two variables of one iteration: both are copied
        [GpuDeviceFunction]
        public static int TwoCapturedLocalsKeptPastIteration(int t)
        {
            Func<int> k = () => -1;
            for (int e = 0; e < 3; e++)
            {
                int a = e + t;
                int b = e * 10;
                if (e == 1)
                {
                    k = () => a + b;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void TwoCapturedLocalsKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = TwoCapturedLocalsKeptPastIteration(t);
        }

        [GpuDeviceFunction]
        public static int DelegateCapturingDelegateKeptPastIteration(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 * (i + 1) + t;
                Func<int> g = () => j;
                if (i == 1)
                {
                    k = () => g() + 1;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void DelegateCapturingDelegateKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = DelegateCapturingDelegateKeptPastIteration(t);
        }

        [GpuDeviceFunction]
        public static int NestedLambdaKeptPastIteration(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 * (i + 1) + t;
                if (i == 1)
                {
                    k = () =>
                    {
                        Func<int> h = () => j;
                        return h();
                    };
                }
            }

            return k();
        }

        [GpuKernel]
        public static void NestedLambdaKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NestedLambdaKeptPastIteration(t);
        }

        // The loop that writes the accumulator ends before the lambda is made
        [GpuDeviceFunction]
        public static int AccumulatorFrozenBeforeLambda(int t)
        {
            Func<int> k = () => -1;
            {
                int acc = 0;
                int[] eSource = [t, 2, 3];
                foreach (int e in eSource)
                {
                    acc += e;
                }

                k = () => acc;
            }

            return k();
        }

        [GpuKernel]
        public static void AccumulatorFrozenBeforeLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = AccumulatorFrozenBeforeLambda(t);
        }

        [GpuDeviceFunction]
        public static int IfElseAssignedBeforeLambda(int t)
        {
            Func<int> k = () => -1;
            {
                int j;
                if (t % 2 == 0)
                {
                    j = 1;
                }
                else
                {
                    j = 2;
                }

                k = () => j;
            }

            return k();
        }

        [GpuKernel]
        public static void IfElseAssignedBeforeLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = IfElseAssignedBeforeLambda(t);
        }

        // j of the loop condition is a new variable for each iteration
        [GpuDeviceFunction]
        public static int WhileConditionOutVariableKeptPastIteration(int t)
        {
            Func<int> k0 = () => -1;
            Func<int> k1 = () => -1;
            int i = 0;
            while (TryNext(ref i, out int j))
            {
                if (i == 1)
                {
                    k0 = () => j;
                }

                if (i == 2)
                {
                    k1 = () => j;
                }
            }

            return k0() + k1() * 100 + t;
        }

        [GpuKernel]
        public static void WhileConditionOutVariableKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = WhileConditionOutVariableKeptPastIteration(t);
        }

        [GpuDeviceFunction]
        public static int ForConditionOutVariableKeptPastIteration(int t)
        {
            Func<int> k0 = () => -1;
            Func<int> k1 = () => -1;
            for (int q = 0; q < 3 && TryAt(q, t, out int v); q++)
            {
                if (q == 0)
                {
                    k0 = () => v;
                }

                if (q == 1)
                {
                    k1 = () => v;
                }
            }

            return k0() * 1000 + k1();
        }

        [GpuKernel]
        public static void ForConditionOutVariableKeptPastIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ForConditionOutVariableKeptPastIteration(t);
        }

        // The local function captures nothing, so its object is all that the lambda needs
        [GpuDeviceFunction]
        public static int LocalFunctionCalledFromKeptLambdaNoCapture(int t)
        {
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int F() => 7;
                if (i == 1)
                {
                    k = () => F() + t;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void LocalFunctionCalledFromKeptLambdaNoCaptureKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LocalFunctionCalledFromKeptLambdaNoCapture(t);
        }

        // The delegate stays in its iteration, where C# and C++ agree: nothing is copied
        [GpuDeviceFunction]
        public static int LambdaInLoopHolderInsideScope(int t)
        {
            int sum = 0;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                Func<int> k = () => j;
                j += 1;
                sum += k();
            }

            return sum;
        }

        [GpuKernel]
        public static void LambdaInLoopHolderInsideScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaInLoopHolderInsideScope(t);
        }

        // A delegate stored in a variable cannot be written twice on CUDA, so the form is a CPU test
        [GpuDeviceFunction]
        private static bool Try(int t, out int v)
        {
            v = 7 + t;
            return true;
        }

        [GpuDeviceFunction]
        public static int IfConditionOutVariableWrittenAfterIf(int t)
        {
            Func<int> k = () => -1;
            if (Try(t, out int v))
            {
                k = () => v;
            }

            v += 1;
            return k();
        }

        [GpuKernel]
        public static void IfConditionOutVariableWrittenAfterIfKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = IfConditionOutVariableWrittenAfterIf(t);
        }

        // A goto that enters the block again makes a new variable that nothing writes: the lambda keeps the first one
        [GpuDeviceFunction]
        public static int BlockReenteredByGoto(int t)
        {
            Func<int> k = () => 0;
            int n = 0;
        Again:
            {
                int j = n++ + t;
                if (j == t)
                {
                    k = () => j;
                }

                if (n < 2)
                {
                    goto Again;
                }
            }

            return k();
        }

        [GpuKernel]
        public static void BlockReenteredByGotoKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = BlockReenteredByGoto(t);
        }

        // Another lambda calls the delegate that keeps the closure: the closure holds the variable of the last
        // iteration
        [GpuDeviceFunction]
        public static int CapturedHolderOfLambda(int t)
        {
            Func<int> k = () => 0;
            Func<int> show = () => k();
            int[] eSource = [t, 1];
            foreach (int e in eSource)
            {
                int j = e;
                j += 1;
                k = () => j;
            }

            return show();
        }

        [GpuKernel]
        public static void CapturedHolderOfLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = CapturedHolderOfLambda(t);
        }

        [GpuDeviceFunction]
        private static void Touch(ref Func<int> f)
        {
        }

        [GpuDeviceFunction]
        private static int Apply(Func<int> f) => f();

        // The variable and the holder both live as long as the member: another lambda that calls the holder reads the
        // last delegate made, which reads the variable itself, so the write after the lambda is seen
        [GpuDeviceFunction]
        public static int HolderCapturedAtMethodScope(int t)
        {
            int acc = t;
            Func<int> k = () => 0;
            Func<int> show = () => k();
            k = () => acc;
            acc = 5;
            return show();
        }

        [GpuKernel]
        public static void HolderCapturedAtMethodScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HolderCapturedAtMethodScope(t);
        }

        // The same with the reference of the holder taken by a call
        [GpuDeviceFunction]
        public static int HolderReferenceTakenAtMethodScope(int t)
        {
            int acc = t;
            Func<int> k = () => 0;
            k = () => acc;
            Touch(ref k);
            acc = 5;
            return k();
        }

        [GpuKernel]
        public static void HolderReferenceTakenAtMethodScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = HolderReferenceTakenAtMethodScope(t);
        }

        // A delegate that is passed to a call is used while the stack array it captures lives
        [GpuDeviceFunction]
        public static int StackArrayLambdaPassedAsArgument(int t)
        {
            int[] arr = [t];
            return Apply(() => arr[0]);
        }

        [GpuKernel]
        public static void StackArrayLambdaPassedAsArgumentKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = StackArrayLambdaPassedAsArgument(t);
        }

#if GSHARP_BOTH_STACKS
        // The kernels below keep a delegate across a barrier. On the CPU state machine the delegate and the variable it
        // captures live in the frame and G# reports GSH0127 (LambdaCaptureDiagnosticsTests); with both barrier models
        // set to Stack they are real locals and the copy of the variable is all the closure needs.
        [GpuKernel]
        public static void ForeachVariableBarrierInLoopKernel(int[] src, int[] o)
        {
            int t = ThreadIndex.X;
            Func<int> k = () => -1;
            foreach (int e in src)
            {
                int j = e * 100 + t;
                if (e == 2)
                {
                    k = () => j;
                }

                Gpu.SyncThreads();
            }

            o[t] = k();
        }

        [GpuKernel]
        public static void LoopBodyLocalBarrierInLoopKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Func<int> k = () => -1;
            for (int i = 0; i < 3; i++)
            {
                int j = 10 + t + i;
                if (i == 1)
                {
                    k = () => j;
                }

                Gpu.SyncThreads();
            }

            o[t] = k();
        }

        [GpuKernel]
        public static void BlockLocalBarrierAfterBlockKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Func<int> k = () => -1;
            {
                int j = 3 * t;
                j += 1;
                k = () => j;
            }

            Gpu.SyncThreads();
            o[t] = k();
        }
#endif
    }
}
