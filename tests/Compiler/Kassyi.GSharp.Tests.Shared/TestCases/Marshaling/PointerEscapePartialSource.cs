using System;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Marshaling;

// The implementing parts of partial methods that PointerEscapeSource.cs defines: the body is in another syntax tree
public static unsafe partial class PointerEscapeCases
{
    public static partial int ReadInAnotherFile(ReadOnlySpan<int> p) => p[0] + p.Length;

    public static partial void PinnedInAnotherFile(ReadOnlySpan<int> p)
    {
        fixed (int* q = p)
        {
            q[1] = 99;
        }
    }
}
