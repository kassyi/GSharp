using Kassyi.Curius.Core;

[assembly: BclIntrinsicMap("Kassyi.Curius.Tests.Shared.TestCases.Transpiler.BclIntrinsicMap.MockBclWithOptionalIn", "Compute", ["System.Int32", "System.Int32"], "mock_in_compute")]

namespace Kassyi.Curius.Tests.Shared.TestCases.Transpiler.BclIntrinsicMap;

public static class MockBclWithOptionalIn
{
    public static int Compute(in int a = 7, in int b = 9) => a + b;
}

public static class MockBclInCaller
{
    public static void CallWithNoArguments()
    {
        _ = MockBclWithOptionalIn.Compute();
    }
}
