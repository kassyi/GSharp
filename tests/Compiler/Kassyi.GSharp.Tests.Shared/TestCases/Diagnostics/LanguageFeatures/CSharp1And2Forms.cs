#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public delegate int Transform(int x);

    [Flags]
    public enum Permission
    {
        Read = 1,
        Write = 2,
    }

    public struct Cell
    {
        public int A, B;
    }

    public struct Counter
    {
        public int V;

        public Counter GetEnumerator() => this;

        public int Current => V;

        public bool MoveNext() => V-- > 0;
    }

    public static unsafe partial class CSharp1And2Forms
    {
        [GpuDeviceFunction]
        public static int Square(int x) => x * x;

        [GpuDeviceFunction]
        public static int ArrayShape(int[] a)
        {
            int r = a.GetLength(0);
            r += (int)a.LongLength;
            r += a.Rank;
            return r;
        }

        [GpuDeviceFunction]
        public static int RectangularArray()
        {
            int[,] grid = new int[2, 3];
            int r = 0;
            foreach (int v in grid)
            {
                r += v;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int DelegateCreation(int t)
        {
            Transform f = new Transform(Square);
            return f(t);
        }

        [GpuDeviceFunction]
        public static int ObjectMethodsOnInt(int a, int b, Permission p)
        {
            int r = a.Equals(b) ? 1 : 0;
            r += a.GetHashCode();
            r += a.CompareTo(b);
            r += p.HasFlag(Permission.Read) ? 1 : 0;
            return r;
        }

        [GpuDeviceFunction]
        public static int SwitchOnString(string s)
        {
            switch (s)
            {
                case "a": return 1;
                case "b": return 2;
                default: return 0;
            }
        }

        [GpuDeviceFunction]
        public static int SizeOfStruct() => sizeof(Cell);

        [GpuDeviceFunction]
        public static IEnumerator<int> EnumeratorIterator(int n)
        {
            for (int i = 0; i < n; i++)
            {
                yield return i;
            }
        }

        [GpuDeviceFunction]
        public static IEnumerable<T> GenericIterator<T>(T x)
        {
            yield return x;
        }

        [GpuDeviceFunction]
        public static IEnumerable<int> ArrayAsEnumerable(int[] a) => a;

        [GpuDeviceFunction]
        public static int ForeachOverStructEnumerator(Counter c)
        {
            int r = 0;
            foreach (int v in c)
            {
                r += v;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int ManualEnumerator(IEnumerable<int> source)
        {
            IEnumerator<int> e = source.GetEnumerator();
            int r = 0;
            while (e.MoveNext())
            {
                r += e.Current;
            }

            return r;
        }

        [GpuDeviceFunction]
        public static int PairValue(KeyValuePair<int, int> pair) => pair.Key + pair.Value;

        [GpuKernel]
        public static IEnumerable<int> YieldInKernel(int[] o)
        {
            yield return o[0];
        }
    }
}
