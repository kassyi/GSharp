#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases
{
    public delegate int Transform(int x);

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
        public static int ObjectMethodsOnInt(int a, int b)
        {
            int r = a.Equals(b) ? 1 : 0;
            r += a.GetHashCode();
            r += a.CompareTo(b);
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

        [GpuDeviceFunction]
        public static int GenericStructStaticField() => GenericHolder<int>.Count;

        [GpuDeviceFunction]
        public static int JaggedArray()
        {
            int[][] rows = new int[2][];
            rows[0] = new int[3];
            return rows[0].Length;
        }

        [GpuDeviceFunction]
        public static int EnumName(int t)
        {
            Direction d = (Direction)t;
            return d.ToString().Length;
        }

        [GpuDeviceFunction]
        public static IEnumerable<int> YieldInTryFinally(int n)
        {
            try
            {
                yield return n;
            }
            finally
            {
                n++;
            }
        }

        [GpuDeviceFunction]
        public static int TryCatch(int t)
        {
            try
            {
                return t;
            }
            catch (InvalidOperationException)
            {
                return -1;
            }
        }

        [GpuDeviceFunction]
        public static int StructObjectOverrides(Overriding o)
        {
            return o.ToString().Length + (o.Equals(o) ? 1 : 0) + o.GetHashCode();
        }

        [GpuDeviceFunction]
        public static Func<int, int> MakeAdder(int k) => x => x + k;

        [GpuDeviceFunction]
        public static int TypeComparison() => typeof(int) == typeof(long) ? 1 : 0;

        [GpuDeviceFunction]
        public static int Boxing(int t)
        {
            object boxed = t;
            return boxed is int ? 1 : 0;
        }

        [GpuDeviceFunction]
        public static int StringConcatenation(int t)
        {
            string s = "a" + t;
            return s.Length;
        }

        [GpuDeviceFunction]
        public static decimal DecimalValue(int t) => 1m + t;

        [GpuDeviceFunction]
        public static int ClassInstance()
        {
            Holder h = new Holder();
            return h.Value;
        }

        [GpuDeviceFunction]
        public static int MulticastDelegate(int t)
        {
            Func<int, int> f = Square;
            f += Square;
            return f(t);
        }

        [GpuDeviceFunction]
        public static int StructEvent()
        {
            var h = new EventHolder();
            h.Raised += Nothing;
            return 0;
        }

        [GpuDeviceFunction]
        public static void Nothing()
        {
        }

        [GpuDeviceFunction]
        public static int ExternalCall() => GetCurrentProcessId();

        [GpuDeviceFunction]
        public static int MutableStaticField() => s_counter;

        [GpuDeviceFunction]
        public static int InterfaceCallOnStruct(Adder a)
        {
            IAdd i = a;
            return i.Add(1);
        }

        [GpuDeviceFunction]
        public static int AbstractDispatch(int t) => new Derived().Twice(t);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern int GetCurrentProcessId();

        private static int s_counter;
    }

    public partial struct GenericHolder<T>
    {
        public static int Count;

        public T Value;
    }

    public enum Direction
    {
        Up,
        Down,
    }

    public struct Overriding
    {
        public int V;

        public override string ToString() => "v";

        public override bool Equals(object? obj) => obj is Overriding o && o.V == V;

        public override int GetHashCode() => V;
    }

    public class Holder
    {
        public int Value;
    }

    public struct EventHolder
    {
        public event Action? Raised;
    }

    public interface IAdd
    {
        int Add(int x);
    }

    public struct Adder : IAdd
    {
        public int Add(int x) => x + 1;
    }

    public abstract class Base
    {
        public abstract int Twice(int x);
    }

    public partial class Derived : Base
    {
        [GpuDeviceFunction]
        public override int Twice(int x) => x * 2;
    }
}
