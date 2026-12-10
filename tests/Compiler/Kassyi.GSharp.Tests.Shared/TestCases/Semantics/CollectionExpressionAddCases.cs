using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

namespace CollectionExpressionAdds
{
    public class Left { }

    public class Right { }

    public struct InstanceAndExtension : IEnumerable
    {
        public void Add(int value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public static class InstanceAndExtensionExtensions
    {
        public static void Add(this InstanceAndExtension bag, int value) { }
    }

    public struct Overloaded : IEnumerable
    {
        public void Add(int value) { }

        public void Add(long value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    // Add(Left) and Add(Right) both take null; C# converts a typeless element to the iteration type first
    public struct TwoReferences : IEnumerable<Left>
    {
        public void Add(Left value) { }

        public void Add(Right value) { }

        public IEnumerator<Left> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    public struct Lambdas : IEnumerable<Func<int, int>>
    {
        public void Add(Func<int, int> value) { }

        public IEnumerator<Func<int, int>> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    public struct Inner : IEnumerable
    {
        public void Add(int value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public struct Outer : IEnumerable<Inner>
    {
        public void Add(Inner value) { }

        public IEnumerator<Inner> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    public struct Generic : IEnumerable
    {
        public void Add<T>(T value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public struct ByRef : IEnumerable
    {
        public void Add(ref int value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public struct Conditional : IEnumerable
    {
        [Conditional("NEVER_DEFINED")]
        public void Add(int value) { }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public static class Cases
    {
        public static void InstanceWins()
        {
            InstanceAndExtension bag = [1];
        }

        public static void OverloadsByElement(byte small, long wide)
        {
            Overloaded bag = [small, wide, 5, 5L];
        }

        public static void TypelessNull()
        {
            TwoReferences bag = [null];
        }

        public static void TypelessDefault()
        {
            TwoReferences bag = [default];
        }

        public static void TypelessLambda(int x)
        {
            Lambdas bag = [v => v + x];
        }

        public static void NestedCollection()
        {
            Outer bag = [[1, 2], []];
        }

        public static void GenericAdd()
        {
            Generic bag = [1, 2.5];
        }

        public static void SpreadItems(int[] items, Span<int> window)
        {
            Overloaded bag = [..items, ..window, 1];
        }

        public static void ArrayTarget(int x)
        {
            int[] array = [x];
        }

        public static void RefParameter()
        {
            ByRef bag = [1];
        }

        public static void ConditionalAdd()
        {
            Conditional bag = [1];
        }
    }
}
