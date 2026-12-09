using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.TestCases.Semantics;

[InlineArray(4)]
public struct ElementBoundsCasesBuffer
{
    private int _element0;
}

public static class ElementBoundsCasesExtensions
{
    public static void Skip(this ref int value) => value += 100;

    public static ref int Self(this ref int value) => ref value;
}

// A stack array local is never reassigned (the stack array escape diagnostic reports it), so its length in the
// declaration is its length at every access.
// Each method indexes a stack array of four elements once; the tests ask whether that access needs the bounds check.
public static class ElementBoundsCases
{
    private static void Touch(ref int value) => value++;

    public static void ConstantInside() { var s = new int[4]; s[3] = 1; }

    public static void ConstantOutside() { var s = new int[4]; s[4] = 1; }

    public static void ConstantNegative() { var s = new int[4]; s[-1] = 1; }

    public static void CountUpBelowLength() { var s = new int[4]; for (int i = 0; i < 4; i++) { s[i] = i; } }

    public static void CountUpToLastIndex() { var s = new int[4]; for (int i = 0; i <= 3; i++) { s[i] = i; } }

    public static void CountUpPastLength() { var s = new int[4]; for (int i = 0; i <= 4; i++) { s[i] = i; } }

    public static void CountUpBelowFive() { var s = new int[4]; for (int i = 0; i < 5; i++) { s[i] = i; } }

    public static void CountUpFromNegative() { var s = new int[4]; for (int i = -1; i < 4; i++) { s[i] = i; } }

    public static void CountUpByTwo() { var s = new int[4]; for (int i = 0; i < 4; i += 2) { s[i] = i; } }

    public static void CountUpBelowLengthProperty() { var s = new int[4]; for (int i = 0; i < s.Length; i++) { s[i] = i; } }

    public static void CountUpBelowLastIndex() { var s = new int[4]; for (int i = 0; i < s.Length - 1; i++) { s[i] = i; } }

    public static void CountDownToZero() { var s = new int[4]; for (int i = 3; i >= 0; i--) { s[i] = i; } }

    public static void CountDownFromLength() { var s = new int[4]; for (int i = 4; i >= 0; i--) { s[i] = i; } }

    public static void CountDownPastZero() { var s = new int[4]; for (int i = 3; i >= -1; i--) { s[i] = i; } }

    public static void CountDownByTwo() { var s = new int[4]; for (int i = 3; i > 0; i -= 2) { s[i] = i; } }

    public static void WrittenInBody() { var s = new int[4]; for (int i = 0; i < 4; i++) { s[i] = i; i += 2; } }

    public static void IncrementedAsAnElementIndexOnly() { var s = new int[4]; for (int i = 0; i < 4; i++) { s[i]++; } }

    public static void PassedByReference() { var s = new int[4]; for (int i = 0; i < 4; i++) { Touch(ref i); s[i] = i; } }

    public static void ChangedByASecondDeclarator() { var s = new int[4]; for (int i = 0, j = (i -= 5); i < 4; i++) { s[i] = j; } }

    public static void ChangedByALambda() { var s = new int[4]; Action<int> store = i => s[i] = i; for (int i = 0; i < 4; i++) { store(i); } }

    public static void AfterTheLoop() { var s = new int[4]; int i; for (i = 0; i < 4; i++) { } s[i] = 1; }

    public static void ByteIndex() { var s = new int[300]; byte i = 7; s[i] = 1; }

    public static void IndexOutsideAnyLoop(int index) { var s = new int[4]; s[index] = 1; }

    private static void Set(out int value) => value = 3;

    private static int Peek(in int value) => value;

    private static bool Ready() => true;

    public static void WrappedBound() { var s = new int[4]; for (int i = 0; i < s.Length - int.MaxValue - int.MaxValue; i++) { s[i] = i; } }

    public static void WrappedStart() { var s = new int[4]; for (int i = s.Length - int.MaxValue - int.MaxValue; i >= 0; i--) { s[i] = i; } }

    public static void ThisRefReceiver() { var s = new int[4]; for (int i = 0; i < 4; i++) { i.Skip(); s[i] = 1; } }

    public static void RefReturnedFromThisRef() { var s = new int[4]; for (int i = 0; i < 4; i++) { ref int r = ref i.Self(); r = 9; s[i] = 1; } }

    public static void ChangedThroughARefLocal() { var s = new int[4]; for (int i = 0; i < 4; i++) { ref int r = ref i; r = 9; s[i] = 1; } }

    public static void InQueryClause() { var s = new int[4]; var keys = new[] { 1 }; IEnumerable<int> q = Enumerable.Empty<int>(); for (int i = 0; i < 4; i++) { q = from k in keys select s[i]; } }

    public static void StoredLambda() { var s = new int[4]; Action pending = () => { }; for (int i = 0; i < 4; i++) { pending = () => s[i] = 1; } pending(); }

    public static void LocalFunctionInBody() { var s = new int[4]; for (int i = 0; i < 4; i++) { void F() { s[i] = 1; } F(); } }

    public static void LoopInsideALambda() { Action a = () => { var s = new int[4]; for (int i = 0; i < 4; i++) { s[i] = i; } }; a(); }

    public static void PreIncrementInBody() { var s = new int[4]; for (int i = 0; i < 4; i++) { ++i; s[i] = 1; } }

    public static void PostDecrementInBody() { var s = new int[4]; for (int i = 0; i < 4; i++) { i--; s[i] = 1; } }

    public static void OutArgument() { var s = new int[4]; for (int i = 0; i < 4; i++) { Set(out i); s[i] = 1; } }

    public static void InArgumentWithTheKeyword() { var s = new int[4]; for (int i = 0; i < 4; i++) { Peek(in i); s[i] = 1; } }

    public static void InArgumentWithoutTheKeyword() { var s = new int[4]; for (int i = 0; i < 4; i++) { Peek(i); s[i] = 1; } }

    public static void DeconstructionTarget() { var s = new int[4]; int x; for (int i = 0; i < 4; i++) { (i, x) = (9, 9); s[i] = x; } }

    public static void ParenthesizedTarget() { var s = new int[4]; for (int i = 0; i < 4; i++) { (i) = 9; s[i] = 1; } }

    public static void ElementTargetsOnly() { var s = new int[4]; int x; for (int i = 0; i < 4; i++) { (s[i], x) = (1, 2); } }

    public static void ElementPassedByReference() { var s = new int[4]; for (int i = 0; i < 4; i++) { Touch(ref s[i]); } }

    public static void IndexWithAnOffset() { var s = new int[4]; for (int i = 0; i < 4; i++) { s[i + 1] = 1; } }

    public static void NotEqualCondition() { var s = new int[4]; for (int i = 0; i != 4; i++) { s[i] = 1; } }

    public static void ConjunctionCondition() { var s = new int[4]; for (int i = 0; i < 4 && Ready(); i++) { s[i] = 1; } }

    public static void ParameterBound(int n) { var s = new int[4]; for (int i = 0; i < n; i++) { s[i] = 1; } }

    public static void CountDownBelowMinusOne() { var s = new int[4]; for (int i = 3; i > -1; i--) { s[i] = i; } }

    public static void CountDownBelowMinusTwo() { var s = new int[4]; for (int i = 3; i > -2; i--) { s[i] = i; } }

    public static void CountUpToLengthInclusive() { var s = new int[4]; for (int i = 0; i <= s.Length; i++) { s[i] = i; } }

    public static void CountUpToLastIndexInclusive() { var s = new int[4]; for (int i = 0; i <= s.Length - 1; i++) { s[i] = i; } }

    public static void BoundOfAnotherArray() { var s = new int[4]; var t = new int[8]; for (int i = 0; i < t.Length; i++) { s[i] = 1; } t[0] = 1; }

    public static void BoundMinusANegative() { var s = new int[4]; for (int i = 0; i < s.Length - (-1); i++) { s[i] = i; } }

    public static void BoundMinusTheMinimumInt() { var s = new int[4]; for (int i = 0; i < s.Length - int.MinValue; i++) { s[i] = i; } }

    // A pointer from stackalloc is not an array: p[-1] is pointer arithmetic, with no bounds to check
    public static unsafe void PointerFromStackalloc() { int* p = stackalloc int[4]; p[-1] = 1; }

    public static void ZeroLengthArray() { var s = new int[0]; for (int i = 0; i <= s.Length - 1; i++) { s[i] = i; } }

    public static void NestedInnerVariable() { var s = new int[4]; for (int i = 0; i < 8; i++) { for (int j = 0; j < 4; j++) { s[j] = i; } } }

    public static void NestedOuterVariable() { var s = new int[4]; for (int i = 0; i < 8; i++) { for (int j = 0; j < 4; j++) { s[i] = j; } } }

    public static void InnerHeaderChangesTheOuterVariable() { var s = new int[4]; for (int i = 0; i < 4; i++) { for (int j = 0; j < 2; j++, i++) { } s[i] = 1; } }

    public static void LongVariable() { var s = new int[4]; for (long i = 0; i < 4; i++) { s[i] = 1; } }

    public static void CommaIncrementors() { var s = new int[4]; for (int i = 0; i < 4; i++, i -= 3) { s[i] = 1; } }

    public static void CountUpWithTheWrongComparison() { var s = new int[4]; for (int i = 3; i >= 0; i++) { s[i] = 1; } }

    public static void CountDownWithTheWrongComparison() { var s = new int[4]; for (int i = 0; i < 4; i--) { s[i] = 1; } }

    public static void InitializerInsteadOfADeclaration() { var s = new int[4]; int i = 0; ref int r = ref i; for (i = 0; i < 4; i++) { r = 9; s[i] = 1; } }

    public static void InlineArrayInside() { var b = default(ElementBoundsCasesBuffer); for (int i = 0; i < 4; i++) { b[i] = i; } }

    public static void InlineArrayOutside() { var b = default(ElementBoundsCasesBuffer); for (int i = 0; i < 5; i++) { b[i] = i; } }

    public static void WideConstant() { var s = new int[4]; s[4294967296L] = 1; }

    public static void ByteIndexInto256() { var s = new int[256]; byte i = 7; s[i] = 1; }

    public static void ByteIndexInto255() { var s = new int[255]; byte i = 7; s[i] = 1; }

    public static void SByteIndex() { var s = new int[256]; sbyte i = 7; s[i] = 1; }

    public static void RemainderOfAnInt(int x) { var s = new int[4]; s[x % 4] = 1; }

    public static void MaskedIntoEight(int x) { var s = new int[8]; s[x & 7] = 1; }

    public static void MaskedFromTheLeft(int x) { var s = new int[8]; s[7 & x] = 1; }

    public static void MaskedByTheSmallerOfTwo(int x) { var s = new int[8]; s[(x & 15) & 3] = 1; }

    public static void MaskedPastTheLength(int x) { var s = new int[8]; s[x & 8] = 1; }

    public static void MaskedIntoTooShortArray(int x) { var s = new int[4]; s[x & 7] = 1; }

    public static void MaskedByANegativeConstant(int x) { var s = new int[8]; s[x & -2] = 1; }

    public static void ComposedWithOr(int x) { var s = new int[8]; s[x | 7] = 1; }
}
