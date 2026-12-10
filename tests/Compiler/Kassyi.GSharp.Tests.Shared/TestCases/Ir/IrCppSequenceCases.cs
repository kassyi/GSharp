namespace IrCppSequenceCases;

// Plain methods, each with the one form whose sequence a test of the C++ writer looks at. Nothing here makes the
// sequence pass sequence by itself (no operand writes or calls): the test sequences the operators by hand
public static class Sequences
{
    public static double Sum(double a, double b) { double s = a + b; return s; }
    public static double Chain(double a, double b, double c) { double s = a + b + c; return s; }
    public static double BothSides(double a, double b, double c, double d) { double s = (a + b) * (c + d); return s; }
    public static double ParenthesizedSum(double a, double b) { double s = (a + b); return s; }
    public static long Promoted(uint u, int i) { long s = u + i; return s; }
    public static double MixedRemainder(float f, double d) { double s = f % d; return s; }
    public static int Divide(int a, int b) { int s = a / b; return s; }
    public static double Narrowed(double a, double b, double c) { double s = (float)(a + b) + c; return s; }
    public static void AssignConverted(long target, int value) { target = value; }
    public static double SignedOperand(double x, double y) { double r = x - -y * (y = 2.0); return r; }
    public static double Product(double x, double y, double z) { double r = x - y * z; return r; }
    public static double Twice(double a) { return a + a; }
    public static double CallValue(double a) { double s = Twice(a); return s; }
    public static int Identity(int a) { return a; }
    public static long CallConverted(int a) { long s = Identity(a); return s; }
    public static void Accumulate(double target, double value) { target += value; }
    public static void Count(int target) { target++; }

    // Divisions nested twenty deep, each one the divisor of the next under a cast (a divisor of its own, so no check
    // is proved away)
    public static long NestedDivisions(long a, int b)
    {
        long s = a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(
            a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(a / (int)(
            a / b))))))))))))))))))));
        return s;
    }
}
