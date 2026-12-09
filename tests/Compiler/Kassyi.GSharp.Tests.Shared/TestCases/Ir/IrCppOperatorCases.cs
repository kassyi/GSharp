namespace IrCppOperatorCases;

public enum Flags : byte { A = 1, B = 2 }

public struct Money
{
    public int Cents;

    public static Money operator +(Money a, Money b) => a;

    public static Money operator -(Money a) => a;
}

public struct Flag
{
    public bool On;

    public static Flag operator &(Flag a, Flag b) => a;

    public static bool operator true(Flag a) => a.On;

    public static bool operator false(Flag a) => !a.On;
}

// Plain methods, each with the one expression a test of the C++ writer looks at
public static class Operators
{
    public static uint ShiftUInt(uint u, int y) { uint s = u << y; return s; }
    public static ulong ShiftULong(ulong v, int y) { ulong s = v << y; return s; }
    public static uint ShiftOutOfRange(uint u) { uint s = u << 33; return s; }
    public static int ShiftInt(int x) { int s = x << 33; return s; }
    public static int UnsignedShiftInt(int x, int y) { int s = x >>> y; return s; }
    public static int UnsignedShiftIntConstant(int x) { int s = x >>> 3; return s; }
    public static uint UnsignedShiftUInt(uint u, int y) { uint s = u >>> y; return s; }
    public static uint UnsignedShiftUIntConstant(uint u) { uint s = u >>> 40; return s; }
    public static uint ShiftLoose(uint u, int a, int b) { uint s = u << (a | b); return s; }
    public static long NegatedLongBoundary() { long m = -2147483648L; return m; }
    private const float NegativeConstant = -1.5f;
    public static double NegatedTenthFloat() { double d = -0.1f; return d; }
    public static int IntMinimum() { int m = int.MinValue; return m; }
    public static long LongMinimum() { long m = long.MinValue; return m; }
    public static char AccentedChar() { char c = 'é'; return c; }
    public static float SubtractNegativeConstant(float a) { float s = a - NegativeConstant; return s; }
    public static Flag UserDefinedLogical(Flag a, Flag b) { Flag s = a && b; return s; }
    public static int FoldedShift() { int s = 3 << 33; return s; }
    public static long MixedUnsigned(uint u, int i) { long s = u + i; return s; }
    public static float FloatRemainder(float f) { float s = f % 2.5f; return s; }
    public static double MixedRemainder(float f, double d) { double s = f % d; return s; }
    public static Flags NarrowOr(Flags a, Flags b) { Flags s = a | b; return s; }
    public static int Negate(int x) { int s = -x; return s; }
    public static long NegateUnsigned(uint u) { long s = -u; return s; }
    public static double NegatedFloat() { double d = -1.5f; return d; }
    public static int NegatedInt() { int m = -5; return m; }
    public static float NegatedParenthesized() { float s = -(1.5f); return s; }
    public static float SpacedMinus(float a, float b) { float s = a - -b; return s; }
    public static float ParenthesizedMinus(float a, float b) { float s = a - (-b); return s; }
    public static float DoubleNegation(float a) { float s = - -a; return s; }
    public static int Divide(int a, int b) { int s = a / b; return s; }
    public static double ConstantZeroDivision() { double s = 1.0 / 0.0; return s; }
    public static double VariableZeroDivision(double x) { double s = x / 0.0; return s; }
    public static bool Logical(bool a, bool b) { bool s = a && b; return s; }
    public static Money UserDefinedAdd(Money a, Money b) { Money s = a + b; return s; }
    public static Money UserDefinedNegate(Money a) { Money s = -a; return s; }

    public static int Conditional(bool c, int a, int b) { int s = c ? a : b; return s; }
    public static int ConditionalParenthesized(bool c, int a, int b) { int s = (c ? a : b); return s; }
    public static long ConditionalMixed(bool c, uint u, int i) { long s = c ? u : i; return s; }
    public static int? NullableConditional(bool c, int a) { int? s = c ? a : null; return s; }
    public static int[] ArrayConditional(bool c, int[] a, int[] b) { int[] s = c ? a : b; return s; }

    public static int FloatToInt(float f) { int s = (int)f; return s; }
    public static byte FloatToByte(float f) { byte s = (byte)f; return s; }
    public static int FoldedCast() { int s = (int)(3L << 65); return s; }
    public static long ExplicitCast(int x) { long s = (long)x; return s; }
    public static long ImplicitWiden(int x) { long s = x; return s; }
    public static object Boxing(int x) { object o = x; return o; }
    public static int[] NullArrayCast() { int[] a = (int[])default(int[]); return a; }

    public static int RefRead(ref int r, int x) { int t = r + x; return t; }
    public static int InRead(in int r) { int t = r; return t; }
    public static int RefLocal(ref int r) { ref int l = ref r; return l; }
}
