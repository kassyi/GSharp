#nullable enable
using System.Linq;

namespace Kassyi.GSharp.Tests.Infrastructure.Tests;

/// <summary>
/// Pins the format of <c>tests/memory-budgets.yml</c> and keeps its entries in step with the test projects.
/// </summary>
public class MemoryBudgetFileTests
{
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Parse_ReadsEntriesCommentsAndBlankLines()
    {
        const string Text =
            "# comment\r\n\r\nA.Tests: 1200 # measured\nB.Tests:300, stress 900\nC.Tests: 64 ,stress\t128\n"
            + "D.Tests: 64, stress 128, large\t512 # 2 GiB test\nE.Tests: 64 , stress 128 ,large 256\n"
            + "F.Tests: 64, large 1048576\n";

        IReadOnlyList<MemoryBudgetEntry> entries = MemoryBudgetFile.Parse(Text);

        Assert.Equal(
            [
                new("A.Tests", 1200, 0),
                new("B.Tests", 300, 900),
                new("C.Tests", 64, 128),
                new("D.Tests", 64, 128, 512),
                new("E.Tests", 64, 128, 256),
                new("F.Tests", 64, 0, 1048576),
            ],
            entries);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("A.Tests 1200", "line 1")]
    [InlineData("  A.Tests: 1200", "column 0")]
    [InlineData("A.Tests: 0", "line 1")]
    [InlineData("A.Tests: -5", "line 1")]
    [InlineData("A.Tests: 1.5", "line 1")]
    [InlineData("A.Tests: 1\nA.Tests: 2", "listed twice")]
    [InlineData("A.Tests: 100, 200", "line 1")]
    [InlineData("A.Tests: 100, stress", "line 1")]
    [InlineData("A.Tests: 100, stress 0", "line 1")]
    [InlineData("A.Tests: 100, stresses 200", "line 1")]
    [InlineData("A.Tests: 100, stress 200, stress 300", "line 1")]
    [InlineData("A.Tests: 100, large 300, large 400", "line 1")]
    [InlineData("A.Tests: 100, large 300, extra 4", "line 1")]
    [InlineData("A.Tests: 100, stress 1048577", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large 1048577", "line 1")]
    [InlineData("A.Tests: 1048577", "line 1")]
    [InlineData("A.Tests: 100, stress 9223372036854775807", "line 1")]
    [InlineData("A.Tests: 100, large 300, stress 200", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large 0", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large -1", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large 3.5", "line 1")]
    [InlineData("A.Tests: 100, stress 200, large 300, large 400", "line 1")]
    [InlineData("A.Tests: 100, stress 200, larger 300", "line 1")]
    [InlineData("A.Tests: 100, stress 200, huge 300", "line 1")]
    [InlineData("A.Tests: 1\nB.Tests: 100, stress 200, large 300, extra 4", "line 2")]
    public void Parse_RejectsMalformedLines(string text, string expected)
    {
        var ex = Assert.Throws<FormatException>(() => MemoryBudgetFile.Parse(text));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RepositoryFile_NamesNoValueThatNeverApplies()
    {
        // A profile only widens, so a stress value not above the first value, or a large value not above the larger of
        // the two before it, would never take effect
        foreach (MemoryBudgetEntry entry in MemoryBudgetFile.Parse(File.ReadAllText(MemoryBudgetFile.FullPath)))
        {
            Assert.True(entry.StressMegabytes == 0 || entry.StressMegabytes > entry.Megabytes, entry.Name + " stress");
            long before = Math.Max(entry.Megabytes, entry.StressMegabytes);
            Assert.True(entry.LargeMegabytes == 0 || entry.LargeMegabytes > before, entry.Name + " large");
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RepositoryFile_NamesExactlyTheTestProjects()
    {
        var budgeted = MemoryBudgetFile.Parse(File.ReadAllText(MemoryBudgetFile.FullPath))
            .Select(static e => e.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
        var testProjects = Directory
            .EnumerateFiles(RepositoryPaths.Combine("tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(static p => File.ReadAllText(p).Contains("Microsoft.NET.Test.Sdk", StringComparison.Ordinal))
            .Select(static p => Path.GetFileNameWithoutExtension(p))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(testProjects);
        Assert.Equal(testProjects, budgeted);
    }
}
