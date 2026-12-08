using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Analyzers.StackArrays;

// GSH0091 for a lambda that captures a stack array: the lambda refers to the C++ array, which ends with its block
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class StackArrayLambdaCaptureKernels
{
    private static int Apply(Func<int> f) => f();

    // Reported: the delegate keeps the stack array after its block
    [GpuDeviceFunction]
    public static int KeptPastBlock(int t)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [t];
            k = () => arr[0];
        }

        return k();
    }

    // Not reported: the lambda that is returned from the outer lambda is used while the array lives
    [GpuDeviceFunction]
    public static int NestedReturnedLambda(int t)
    {
        int[] arr = [t];
        Func<Func<int>> make = () => () => arr[0];
        return make()();
    }

    // Not reported: a delegate that is passed to a call stays in the call
    [GpuDeviceFunction]
    public static int PassedAsArgument(int t)
    {
        int[] arr = [t];
        return Apply(() => arr[0]);
    }

    // Reported: the array dies when the outer lambda returns, and the lambda that it returns outlives it
    [GpuDeviceFunction]
    public static int ReturnedFromTheLambdaOfTheArray(int t)
    {
        Func<Func<int>> make = () =>
        {
            int[] arr = [t];
            return () => arr[0];
        };
        return make()();
    }

    // Reported: the delegate that the call of a lambda returns keeps the array after its block
    [GpuDeviceFunction]
    public static int RoundTripKeptPastBlock(int t)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [t];
            Func<Func<int>> make = () => () => arr[0];
            k = make();
        }

        return k();
    }
}

// Reported: an accessor that is GPU code is checked like a method
public partial struct StackArrayAccessorHolder
{
    public int Seed;

    public int Value
    {
        [GpuDeviceFunction]
        get
        {
            Func<int> k = () => 0;
            {
                int[] arr = [Seed];
                k = () => arr[0];
            }

            return k();
        }
    }
}

// Reported: an operator that is GPU code is checked like a method
public partial struct StackArrayOperatorHolder
{
    public int Seed;

    [GpuDeviceFunction]
    public static StackArrayOperatorHolder operator +(StackArrayOperatorHolder a, StackArrayOperatorHolder b)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [a.Seed + b.Seed];
            k = () => arr[0];
        }

        return new StackArrayOperatorHolder { Seed = k() };
    }
}
