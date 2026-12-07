namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// The thread count and the input array shared by the C# 1 and 2 feature tests. The values include the extremes of
/// <see cref="int"/> so that a form which depends on the value of the input shows it.
/// </summary>
internal static class CSharp1And2Input
{
    public const int ThreadCount = 32;

    public static int[] Create()
    {
        var x = new int[80];
        x[0] = -5;
        x[1] = 0;
        x[2] = 3;
        x[3] = int.MinValue;
        x[4] = int.MaxValue;
        x[5] = 1;
        x[6] = -1;
        x[7] = 100;
        return x;
    }
}
