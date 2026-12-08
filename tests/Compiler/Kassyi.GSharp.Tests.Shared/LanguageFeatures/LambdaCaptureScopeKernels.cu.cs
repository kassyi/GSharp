#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public delegate int CaptureThunk();

    public delegate CaptureThunk CaptureThunkMaker(int x);

    public delegate CaptureThunk CaptureThunkSource();

    /// <summary>
    /// Lambdas that stay where C# and the C++ closure agree: the delegate does not outlive a variable it captures, so the
    /// closure refers to the variable and sees every write, as in C#. A lambda that returns a lambda makes a closure that
    /// leaves the frame of the outer one on every dialect.
    /// </summary>
    public static partial class LambdaCaptureScopeKernels
    {
        [GpuDeviceFunction]
        public static int WrittenAfterLambdaCalledInScope(int t)
        {
            int j = t;
            Func<int> k = () => j;
            j += 5;
            return k();
        }

        [GpuKernel]
        public static void WrittenAfterLambdaCalledInScopeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = WrittenAfterLambdaCalledInScope(t);
        }

        [GpuDeviceFunction]
        public static int LambdaWritesCapturedLocal(int t)
        {
            int j = t;
            Action inc = () => j += 2;
            inc();
            return j;
        }

        [GpuKernel]
        public static void LambdaWritesCapturedLocalKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaWritesCapturedLocal(t);
        }

        [GpuDeviceFunction]
        public static int ForeachVariableCalledInIteration(int t)
        {
            int sum = 0;
            int[] eSource = [t, 50];
            foreach (int e in eSource)
            {
                Func<int> g = () => e;
                sum = g();
            }

            return sum;
        }

        [GpuKernel]
        public static void ForeachVariableCalledInIterationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = ForeachVariableCalledInIteration(t);
        }

        [GpuDeviceFunction]
        public static int LambdaReturningLambda(int t)
        {
            CaptureThunkMaker mk = x => () => x;
            CaptureThunk a = mk(3 + t);
            CaptureThunk b = mk(5);
            return a() * 10 + b();
        }

        [GpuKernel]
        public static void LambdaReturningLambdaKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaReturningLambda(t);
        }

        [GpuDeviceFunction]
        public static int LambdaReturningLambdaWrittenLater(int t)
        {
            int acc = 0;
            CaptureThunkSource mk = () => () => acc;
            acc = 5 + t;
            return mk()();
        }

        [GpuKernel]
        public static void LambdaReturningLambdaWrittenLaterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = LambdaReturningLambdaWrittenLater(t);
        }

        // The lambda that the outer lambda returns is used while the stack array of the method lives
        [GpuDeviceFunction]
        public static int NestedReturnedLambdaOfStackArray(int t)
        {
            int[] arr = [t];
            CaptureThunkSource make = () => () => arr[0];
            return make()();
        }

        [GpuKernel]
        public static void NestedReturnedLambdaOfStackArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NestedReturnedLambdaOfStackArray(t);
        }
    }
}
