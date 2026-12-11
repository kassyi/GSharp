#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The check of the residual <c>R</c> of a ladder level on the GPU, on residuals built word by word: the words of the
/// window of <c>a + dw</c> words are free, the word above it may use its 6 low bits (<c>D</c> keeps 22 bits to spare),
/// and every word above that must be zero (a negative <c>R</c> sets the top words).
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class LadderResidualCheckTests
{
    // One word of the residual is set; the status counts one report for each word out of range and carries the code of
    // the check in its second word. Rows: the window of 4 words in a residual of 8 words.
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `(word >> 6) != 0u` -> `(word >> 7) != 0u`
    //         (the row with 0x40 does not report)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `(word >> 6) != 0u` -> `(word >> 5) != 0u`
    //         (the row with 0x3f reports)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `word != 0u` -> `false`
    //         (the rows with a word above the first one do not report)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `idx == windowEnd ?` -> `idx > windowEnd ?`
    //         (the rows with a word at the window end do not report)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `int idx = windowEnd +` -> `int idx = 0 +`
    //         (the rows with a set word inside the window report)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `idx < residualWords` -> `idx <= residualWords`
    //         (reads the word after the residual, which every row sets to 0xffffffff: the rows that expect no report
    //         report)
    // input: the word at the window end 0x3f, 0x40 and all ones; a word above it, the top one (a negative R), and one
    //        beyond the first stride of the block; words inside the window; a window that ends with the residual
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4, 8, 4, 0x3fu, 0u)]
    [InlineData(4, 8, 4, 0x40u, 1u)]
    [InlineData(4, 8, 4, 0xffffffffu, 1u)]
    [InlineData(4, 8, 5, 0x1u, 1u)]
    [InlineData(4, 8, 7, 0x80000000u, 1u)]
    [InlineData(4, 8, 3, 0xffffffffu, 0u)]
    [InlineData(4, 8, 0, 0xffffffffu, 0u)]
    [InlineData(4, 100, 90, 0x1u, 1u)]
    [InlineData(4, 5, 4, 0x40u, 1u)]
    [InlineData(8, 8, 7, 0xffffffffu, 0u)]
    public void ReportResidualKernel_OneWordSet_ReportsOnlyAWordOutOfRange(
        int windowEnd, int residualWords, int wordIndex, uint value, uint expectedReports)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        // The word after the residual is never read: it is all ones, so that a read past the end shows
        var residual = new uint[residualWords + 1];
        residual[residualWords] = 0xffffffffu;
        residual[wordIndex] = value;
        var status = new uint[2];

        // One block: the reports of the words are counted once each
        LadderResidualCheckTestKernels.LaunchReportResidualKernel(
            residual, status, residualWords, windowEnd, gridDimX: 1, blockDimX: 32);

        Assert.Equal(expectedReports, status[0]);
        var expectedCode = expectedReports == 0u ? 0u : GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange;
        Assert.Equal(expectedCode, status[1]);
    }
}
