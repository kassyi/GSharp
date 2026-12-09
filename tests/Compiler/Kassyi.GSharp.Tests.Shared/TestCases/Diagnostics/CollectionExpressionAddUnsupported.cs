using System;
using System.Collections;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace CollectionExpressionAddUnsupportedTest
{
    public partial struct UnmarkedBag : IEnumerable
    {
        public int Sum;

        public void Add(int value) { Sum += value; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public partial struct GenericBag : IEnumerable
    {
        public int Count;

        [GpuDeviceFunction]
        public void Add<T>(T value) { Count++; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public partial struct BarrierBag : IEnumerable
    {
        public int Sum;

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public static partial class BarrierBagExtensions
    {
        [GpuDeviceFunction]
        public static void Add(this ref BarrierBag bag, int value)
        {
            Gpu.SyncThreads();
            bag.Sum += value;
        }
    }

    public partial struct ParamsBag : IEnumerable
    {
        public int Sum;

        [GpuDeviceFunction]
        public void Add(params int[] values) { Sum += values.Length; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }


    public partial struct MarkedBag : IEnumerable
    {
        public int Sum;

        [GpuDeviceFunction]
        public void Add(int value) { Sum += value; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }

    public static partial class CollectionExpressionAddKernels
    {
        [GpuDeviceFunction]
        public static int Exchange(int value) => Warp.ShuffleXorSync(0xFFFFFFFFu, value, 1);

        [GpuKernel]
        public static void UnmarkedAddKernel(int[] output)
        {
            UnmarkedBag unmarked = [output[0], 2];
            output[0] = unmarked.Sum;
        }

        [GpuKernel]
        public static void GenericAddKernel(int[] output)
        {
            GenericBag generic = [output[0], 2.5];
            output[0] = generic.Count;
        }

        [GpuKernel]
        public static void BarrierAddKernel(int[] output)
        {
            BarrierBag barrier = [output[0]];
            output[0] = barrier.Sum;
        }

        [GpuKernel]
        public static void ParamsAddKernel(int[] output)
        {
            ParamsBag bag = [output[0]];
            output[0] = bag.Sum;
        }

        [GpuKernel]
        public static void SpreadOverIteratorKernel(int[] output)
        {
            IEnumerable<int> source = output;
            MarkedBag marked = [..source];
            output[0] = marked.Sum;
        }

        [GpuKernel]
        public static void WithElementKernel(int[] output)
        {
            MarkedBag marked = [with(), output[0]];
            output[0] = marked.Sum;
        }

        [GpuKernel]
        public static void SplitInSecondElementKernel(int[] output)
        {
            int x = output[ThreadIndex.X];
            MarkedBag second = [x, Exchange(x)];
            MarkedBag first = [Exchange(x), x];
            output[ThreadIndex.X] = second.Sum + first.Sum;
        }

        // C# converts each int of the array to int? for Add: a conversion that has no form here
        [GpuKernel]
        public static void SpreadItemsToNullableKernel(int[] output)
        {
            NullableItemBag bag = [..output];
            output[0] = bag.Count;
        }
    }

    public partial struct NullableItemBag : IEnumerable
    {
        public int Count;

        [GpuDeviceFunction]
        public void Add(int? value) { Count += value ?? 0; }

        public IEnumerator GetEnumerator() => throw new NotSupportedException();
    }
}
