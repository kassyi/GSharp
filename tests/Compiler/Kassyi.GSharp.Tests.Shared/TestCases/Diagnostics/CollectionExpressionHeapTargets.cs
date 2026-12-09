using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace CollectionExpressionHeapTargetsTest
{
    public partial struct AddBag : IEnumerable
    {
        public int Total;

        [GpuDeviceFunction]
        public void Add(int value) { Total += value * 2; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public partial struct PairBag : IEnumerable
    {
        public int A;
        public int B;

        [GpuDeviceFunction]
        public void Add(int value) { A += value; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public partial struct CtorBag : IEnumerable
    {
        public int Total;

        public CtorBag() { Total = 7; }

        [GpuDeviceFunction]
        public void Add(int value) { Total += value; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    [CollectionBuilder(typeof(SpanBagBuilder), nameof(SpanBagBuilder.Create))]
    public struct SpanBag
    {
        public int First;

        public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();
    }

    public static class SpanBagBuilder
    {
        [GpuDeviceFunction]
        public static SpanBag Create(ReadOnlySpan<int> values)
        {
            SpanBag bag;
            bag.First = values[0];
            return bag;
        }
    }

    public static partial class CollectionExpressionHeapTargetCases
    {
        [GpuDeviceFunction]
        public static int Count(IReadOnlyList<int> values) => 0;

        // Every form of a class or an interface target: a declaration, an assignment, an argument and a return
        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void HeapTargetKernel(int[] o)
        {
            int t = ThreadIndex.X;
            List<int> list = [t, 2];
            HashSet<int> set = [t];
            IReadOnlyList<int> readOnlyList = [t, 2];
            IReadOnlyCollection<int> readOnlyCollection = [t];
            IList<int> ilist = [t];
            ICollection<int> collection = [t];
            IEnumerable<int> sequence = [t];
            list = [t, 3];
            o[t] = Count([t, 3]) + list.Count + set.Count + readOnlyList.Count + readOnlyCollection.Count +
                ilist.Count + collection.Count + Total(sequence) + ReturnsList(t).Count;
        }

        [GpuDeviceFunction]
        public static IReadOnlyList<int> ReturnsList(int t) => [t];

        [GpuDeviceFunction]
        public static int Total(IEnumerable<int> values) => 0;

        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void EmptyHeapTargetKernel(int[] o)
        {
            List<int> list = [];
            IReadOnlyList<int> readOnlyList = [];
            o[0] = list.Count + readOnlyList.Count;
        }

#nullable enable
        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void NullableHeapTargetKernel(int[] o)
        {
            List<int>? list = [o[0]];
            o[0] = list.Count;
        }
#nullable restore

        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void WithElementKernel(int[] o)
        {
            int t = ThreadIndex.X;
            List<int> list = [with(4), t];
            o[t] = list.Count;
        }

        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void EnumerableLocalKernel(int[] o)
        {
            int t = ThreadIndex.X;
            IEnumerable<int> e = [t, 2];
            int s = 0;
            foreach (int x in e) { s += x; }
            o[t] = s;
        }

        // The targets that are not a class or an interface: no GSH0001
        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void StorageAndBuilderKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int[] array = [t, 2];
            Span<int> span = [t, 2];
            ReadOnlySpan<int> readOnlySpan = [t, 2];
            SpanBag bag = [t, 2];
            o[t] = array.Length + span.Length + readOnlySpan.Length + bag.First;
        }

        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void ImmutableArrayKernel(int[] o)
        {
            int t = ThreadIndex.X;
            ImmutableArray<int> x = [t];
            o[t] = x.Length;
        }

        // A struct with Add: the braced list that was written for it never called Add
        [GpuKernel]
        [SkipSnapshotConsistency("Diagnostics case")]
        public static void StructWithAddKernel(int[] o)
        {
            int t = ThreadIndex.X;
            AddBag single = [t];
            PairBag pair = [t, 5];
            CtorBag withConstructor = [];
            AddBag empty = [];
            o[t] = single.Total + pair.A + withConstructor.Total + empty.Total;
        }
    }
}
