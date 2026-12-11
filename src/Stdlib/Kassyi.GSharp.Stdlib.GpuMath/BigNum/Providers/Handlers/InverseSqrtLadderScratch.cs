namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The six device numbers of one launch of the inverse square root ladder, freed together: the product, the residual,
/// the correction, the two ping-pong values <c>Y</c> and the carry word.
/// </summary>
internal sealed class InverseSqrtLadderScratch : IDisposable
{
    private InverseSqrtLadderScratch(
        [TakesOwnership] GpuBigUInt product, [TakesOwnership] GpuBigUInt diff, [TakesOwnership] GpuBigUInt correction,
        [TakesOwnership] GpuBigUInt yEven, [TakesOwnership] GpuBigUInt yOdd, [TakesOwnership] GpuBigUInt carryBuffer)
    {
        Product = product;
        Diff = diff;
        Correction = correction;
        YEven = yEven;
        YOdd = yOdd;
        CarryBuffer = carryBuffer;
    }

    /// <summary>The product <c>A_k * S</c> and the other products of a level.</summary>
    public GpuBigUInt Product { get; }

    /// <summary>The residual <c>R</c>.</summary>
    public GpuBigUInt Diff { get; }

    /// <summary>The correction <c>D</c>, then <c>dY</c>.</summary>
    public GpuBigUInt Correction { get; }

    /// <summary><c>Y</c> of the even levels' input; the seed is written here.</summary>
    public GpuBigUInt YEven { get; }

    /// <summary><c>Y</c> of the odd levels' input.</summary>
    public GpuBigUInt YOdd { get; }

    /// <summary>The carry word of the kernel.</summary>
    public GpuBigUInt CarryBuffer { get; }

    /// <summary>Allocates the numbers for the widest level of a ladder; none is left behind when one fails.</summary>
    /// <param name="workspace">The GPU workspace.</param>
    /// <param name="productWords">The words of the widest product.</param>
    /// <param name="correctionWords">The words of the widest correction.</param>
    /// <param name="yWords">The words of the widest <c>Y</c>.</param>
    public static InverseSqrtLadderScratch Create(
        GpuWorkspace workspace, int productWords, int correctionWords, int yWords)
    {
        GpuBigUInt? product = null;
        GpuBigUInt? diff = null;
        GpuBigUInt? correction = null;
        GpuBigUInt? yEven = null;
        GpuBigUInt? yOdd = null;
        GpuBigUInt? carryBuffer = null;
        try
        {
            product = new GpuBigUInt(workspace, productWords);
            diff = new GpuBigUInt(workspace, productWords);
            correction = new GpuBigUInt(workspace, Math.Max(2, correctionWords));
            yEven = new GpuBigUInt(workspace, yWords);
            yOdd = new GpuBigUInt(workspace, yWords);
            carryBuffer = workspace.RentTemp(2);
            return new InverseSqrtLadderScratch(
                product.Value, diff.Value, correction.Value, yEven.Value, yOdd.Value, carryBuffer.Value);
        }
        catch
        {
            carryBuffer?.Dispose();
            yOdd?.Dispose();
            yEven?.Dispose();
            correction?.Dispose();
            diff?.Dispose();
            product?.Dispose();
            throw;
        }
    }

    /// <summary>The numbers in the roles the kernel context gives them.</summary>
    public SqrtScratch ToSqrtScratch() => new(Correction, Product, Diff, YEven, YOdd, CarryBuffer);

    /// <inheritdoc />
    public void Dispose()
    {
        CarryBuffer.Dispose();
        YOdd.Dispose();
        YEven.Dispose();
        Correction.Dispose();
        Diff.Dispose();
        Product.Dispose();
    }
}
