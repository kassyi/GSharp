using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace ExtensionBlockArgumentsCase;

public enum Small : byte { A = 1, B = 2 }

public enum Big : long { A = 1L << 40 }

[Flags]
public enum Bits { A = 1, B = 2 }

public enum Negative { A = -1 }

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Add3(int a, long b) => a + (int)b + 300;

        [GpuDeviceFunction]
        public static int Skip(int x, [CallerLineNumber] int line = 0, int y = 5) => x + y + line;

        [GpuDeviceFunction]
        public static double Specials(double a = double.NaN, double b = double.PositiveInfinity, double c = -0.0,
            float f = float.NegativeInfinity, char ch = '\n') => a + b + c + f + ch;

        [GpuDeviceFunction]
        public static decimal Money(decimal m = 79228162514264337593543950335m) => m;

        [GpuDeviceFunction]
        public static decimal Cents(decimal m = 1.50m) => m;

        [GpuDeviceFunction]
        public static DateTime Stamp([Optional, DateTimeConstant(5)] DateTime d) => d;

        [GpuDeviceFunction]
        public static int Defaults(int? n = 5, double? d = double.NaN, Small s = Small.B, Big b = Big.A,
            Bits f = (Bits)3, Small? e = Small.A, nint ni = 5, nuint nu = 7, Negative g = Negative.A,
            long lm = long.MinValue) => 1;

        // C# passes a wrapper object for these, which has no constant to write
        [GpuDeviceFunction]
        public static int Unknown([Optional, IUnknownConstant] object o) => 1;

        [GpuDeviceFunction]
        public static int Dispatch([Optional, IDispatchConstant] object o) => 1;

        [GpuDeviceFunction]
        public static object Missing([Optional] object o) => o;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void Two(int[] data) => data[0] = int.Add3(data[1], data[2]);

    [GpuKernel]
    public static void SkipKernel(int[] data) => data[0] = int.Skip(data[1]);

    [GpuKernel]
    public static void SpecialsKernel(double[] data) => data[0] = int.Specials();

    [GpuKernel]
    public static void MoneyKernel(int[] data) => data[0] = (int)int.Money();

    [GpuKernel]
    public static void CentsKernel(int[] data) => data[0] = (int)int.Cents();

    [GpuKernel]
    public static void StampKernel(int[] data) => data[0] = int.Stamp().Year;

    [GpuKernel]
    public static void MissingKernel(int[] data) => data[0] = int.Missing() is null ? 1 : 2;

    [GpuKernel]
    public static void DefaultsKernel(int[] data) => data[0] = int.Defaults();

    [GpuKernel]
    public static void WrapperKernel(int[] data) => data[0] = int.Unknown() + int.Dispatch();
}
