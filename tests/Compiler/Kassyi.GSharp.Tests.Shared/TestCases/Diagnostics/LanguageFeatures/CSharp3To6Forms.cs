#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public class InitializedClass
    {
        public int A;
    }

    public partial struct InstanceAddBag : System.Collections.IEnumerable
    {
        public int Sum;

        [GpuDeviceFunction]
        public void Add(int v)
        {
            Sum += v;
        }

        public System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public static partial class CSharp3To6Forms
    {
        [GpuKernel]
        public static void AnonymousTypeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var p = new { X = t, Y = t * 2 };
            o[t] = p.X + p.Y;
        }

        [GpuKernel]
        public static void ImplicitJaggedArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var j = new[] { new[] { 1, t }, new[] { 2, 3, 4 } };
            o[t] = j[0][1] + j[1].Length;
        }

        [GpuKernel]
        public static void ForeachOverNewArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int r = 0;
            foreach (var v in new[] { t, -2, 3 }) { r += v; }
            o[t] = r;
        }

        [GpuKernel]
        public static void ObjectInitializerClassKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var p = new InitializedClass { A = t };
            o[t] = p.A;
        }

        [GpuKernel]
        public static void ListInitializerKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var l = new List<int> { t, 2 };
            o[t] = l.Count + l[0];
        }

        [GpuKernel]
        public static void InstanceAddInitializerKernel(int[] o)
        {
            int t = ThreadIndex.X;
            var b = new InstanceAddBag { t, 2, -3 };
            o[t] = b.Sum;
        }

        [GpuKernel]
        public static void NullableMethodKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int? x = t % 3 == 0 ? null : t;
            o[t] = (x?.GetHashCode() ?? 9) + (x.HasValue ? 100 : 0);
        }

        [GpuKernel]
        public static void DelegateInvokeKernel(int[] o)
        {
            int t = ThreadIndex.X;
            Func<int, int>? f = null;
            if (t % 2 == 0) { f = x => x + 1; }
            o[t] = f?.Invoke(t) ?? -1;
        }

        [GpuKernel]
        public static void InterpolationKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = $"v{t}".Length;
        }

        [GpuKernel]
        public static void ExceptionFilterKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int r;
            try
            {
                if (t % 2 == 0) { throw new InvalidOperationException(); }
                r = 1;
            }
            catch (InvalidOperationException) when (t > 10)
            {
                r = 2;
            }

            o[t] = r;
        }

        [GpuKernel]
        public static async Task AsyncKernel(int[] o)
        {
            int t = ThreadIndex.X;
            await Task.CompletedTask;
            o[t] = t;
        }
    }
}
