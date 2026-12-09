namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The state and the buffers of a modular exponentiation ladder that reduces each product by an n-word Barrett
/// reduction (#2132): the result and the base stay in <c>n</c> words below the normalized modulus <c>M</c>, and a step
/// allocates, rents and clears nothing.
/// </summary>
/// <remarks>
/// <para>
/// With <c>β = 2^32</c>, <c>M = modulus &lt;&lt; lz</c> and <c>r = floor(β^(2n) / M)</c> (see
/// <see cref="NWordBarrett"/>), one step computes the product <c>a</c> (<c>2n</c> words, below <c>M²</c>), then
/// <c>h·r</c> from the top <c>n + 1</c> words <c>h</c> of <c>a</c>, takes <c>q</c> = its words <c>n + 1</c> and up,
/// subtracts <c>q·M</c> from <c>a</c> in <c>n + 1</c> words and corrects the remainder (at most two subtractions of
/// <c>M</c>) into <c>[0, M)</c>. The constants are always the right factor of a product.
/// </para>
/// <para>
/// The ladder works modulo <c>M</c>: for <c>x = k·modulus + t</c>, <c>x·2^lz mod M = t·2^lz</c>, so
/// <see cref="ReduceFinal"/> brings the result back modulo the modulus by one more reduction between two shifts.
/// </para>
/// </remarks>
internal sealed class NWordBarrettLadder : IDisposable
{
    private readonly NWordBarrettConstants _constants;
    private readonly GpuBigUInt _tempResult;
    private readonly GpuBigUInt _tempBase;
    private readonly GpuBigUInt _product;
    private readonly GpuBigUInt _highProduct;
    private readonly GpuBigUInt _quotientProduct;
    private readonly GpuBigUInt _remainder;
    private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch _productScratch;
    private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch _highProductScratch;
    private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch _quotientProductScratch;

    // Borrowed views of the buffers above; they free nothing.
    private readonly GpuBigUInt _productHigh;
    private readonly GpuBigUInt _productLow;
    private readonly GpuBigUInt _quotient;
    private readonly GpuBigUInt _quotientProductLow;
    private readonly GpuBigUInt _remainderLow;

    /// <summary>
    /// Allocates the buffers of a ladder, sets the result to 1 and the base to <paramref name="baseValue"/> mod
    /// <c>M</c>.
    /// </summary>
    /// <param name="constants">The constants of the modulus; taken when the constructor returns, left with the caller
    /// when it throws.</param>
    /// <param name="baseValue">The base in <c>n</c> words, any value below <c>β^n</c>; only read.</param>
    /// <exception cref="ArgumentException"><paramref name="baseValue"/> is not as wide as the modulus.</exception>
    public NWordBarrettLadder([TakesOwnership] NWordBarrettConstants constants, GpuBigUInt baseValue)
    {
        var modulus = constants.Modulus;
        var n = modulus.NumWords;
        if (baseValue.NumWords != n)
        {
            throw new ArgumentException(
                $"The base needs the width of the modulus. base: {baseValue.NumWords}, modulus: {n} words.",
                nameof(baseValue));
        }

        var workspace = modulus.Workspace;
        GpuBigUInt tempResult = default;
        GpuBigUInt tempBase = default;
        GpuBigUInt product = default;
        GpuBigUInt highProduct = default;
        GpuBigUInt quotientProduct = default;
        GpuBigUInt remainder = default;
        Ntt35ConvolutionLauncher.NttMultiplyScratch? productScratch = null;
        Ntt35ConvolutionLauncher.NttMultiplyScratch? highProductScratch = null;
        Ntt35ConvolutionLauncher.NttMultiplyScratch? quotientProductScratch = null;
        try
        {
            tempResult = GpuBigUInt.CreatePowerOfTwo(workspace, n, 0);
            tempBase = new GpuBigUInt(workspace, n);
            product = new GpuBigUInt(workspace, 2 * n);
            highProduct = new GpuBigUInt(workspace, 2 * n + 2);
            quotientProduct = new GpuBigUInt(workspace, 2 * n);
            remainder = new GpuBigUInt(workspace, n + 1);

            // The argument is the product's word count: x·y and x² (2n), h·r (2n + 2) and q·M (2n).
            productScratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * n);
            highProductScratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * n + 2);
            quotientProductScratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * n);

            _productHigh = product.BorrowWords(n - 1, n + 1);
            _productLow = product.BorrowWords(0, n + 1);
            _quotient = highProduct.BorrowWords(n + 1, n);
            _quotientProductLow = quotientProduct.BorrowWords(0, n + 1);
            _remainderLow = remainder.BorrowWords(0, n);

            // The initial reduction: base < β^n <= 2M, so the correction subtracts M at most once. The remainder has
            // one word more than the base for the sign bit that the correction reads.
            remainder.Clear();
            remainder.CopyFrom(baseValue, numWords: n);
            NWordBarrett.Correct(remainder, modulus);
            tempBase.CopyFrom(remainder, numWords: n);
        }
        catch
        {
            // Written out (not '?.') so that the ownership analyzer (GSH0022) sees the calls.
            if (quotientProductScratch != null)
            {
                quotientProductScratch.Dispose();
            }

            if (highProductScratch != null)
            {
                highProductScratch.Dispose();
            }

            if (productScratch != null)
            {
                productScratch.Dispose();
            }

            remainder.Dispose();
            quotientProduct.Dispose();
            highProduct.Dispose();
            product.Dispose();
            tempBase.Dispose();
            tempResult.Dispose();
            throw;
        }

        NumWords = n;
        _constants = constants;
        _tempResult = tempResult;
        _tempBase = tempBase;
        _product = product;
        _highProduct = highProduct;
        _quotientProduct = quotientProduct;
        _remainder = remainder;
        _productScratch = productScratch;
        _highProductScratch = highProductScratch;
        _quotientProductScratch = quotientProductScratch;
    }

    /// <summary>Gets the workspace whose stream runs every step.</summary>
    public GpuWorkspace Workspace => _tempResult.Workspace;

    /// <summary>Gets <c>n</c>, the word count of the modulus, the result and the base.</summary>
    public int NumWords { get; }

    /// <summary>
    /// Gets the result in <c>n</c> words: below <c>M</c> between steps, below the modulus after
    /// <see cref="ReduceFinal"/>.
    /// </summary>
    public GpuBigUInt TempResult => _tempResult;

    /// <summary>Gets the base in <c>n</c> words, below <c>M</c>.</summary>
    internal GpuBigUInt TempBase => _tempBase;

    /// <summary>Gets the product <c>a</c> of a step, <c>2n</c> words.</summary>
    internal GpuBigUInt Product => _product;

    /// <summary>Gets <c>h·r</c>, <c>2n + 2</c> words; its top word is always 0.</summary>
    internal GpuBigUInt HighProduct => _highProduct;

    /// <summary>Gets <c>q</c>: the view of words <c>n + 1</c> to <c>2n</c> of <see cref="HighProduct"/>.</summary>
    internal GpuBigUInt Quotient => _quotient;

    /// <summary>Gets <c>q·M</c>, <c>2n</c> words.</summary>
    internal GpuBigUInt QuotientProduct => _quotientProduct;

    /// <summary>Gets the remainder <c>a - q·M</c>, <c>n + 1</c> words.</summary>
    internal GpuBigUInt Remainder => _remainder;

    /// <summary>Gets the NTT scratch of <c>x·y</c> and <c>x²</c>.</summary>
    internal Ntt35ConvolutionLauncher.NttMultiplyScratch ProductScratch => _productScratch;

    /// <summary>Gets the NTT scratch of <c>h·r</c>.</summary>
    internal Ntt35ConvolutionLauncher.NttMultiplyScratch HighProductScratch => _highProductScratch;

    /// <summary>Gets the NTT scratch of <c>q·M</c>.</summary>
    internal Ntt35ConvolutionLauncher.NttMultiplyScratch QuotientProductScratch => _quotientProductScratch;

    /// <summary><c>TempResult = TempResult · TempBase mod M</c>.</summary>
    public void Multiply()
    {
        MultiplyProduct();
        SubtractQuotientMultiple();
        NWordBarrett.Correct(_remainder, _constants.Modulus);
        _tempResult.CopyFrom(_remainder, numWords: NumWords);
    }

    /// <summary><c>TempBase = TempBase² mod M</c>.</summary>
    public void Square()
    {
        SquareProduct();
        SubtractQuotientMultiple();
        NWordBarrett.Correct(_remainder, _constants.Modulus);
        _tempBase.CopyFrom(_remainder, numWords: NumWords);
    }

    /// <summary>
    /// <c>TempResult = ((TempResult &lt;&lt; lz) mod M) &gt;&gt; lz</c>, which is <c>TempResult mod modulus</c>;
    /// launches nothing when <c>lz = 0</c>.
    /// </summary>
    internal void ReduceFinal()
    {
        var lz = _constants.LeadingZeroBits;
        if (lz == 0)
        {
            return;
        }

        // TempResult < M, so a = TempResult << lz < M·2^lz < M·β^n: inside the range of one reduction. The shift writes
        // every word of the 2n-word product.
        GpuBigIntMath.ShiftLeft(_tempResult, lz, _product);
        SubtractQuotientMultiple();
        NWordBarrett.Correct(_remainder, _constants.Modulus);

        // The corrected remainder is t·2^lz < M for t = TempResult mod modulus: its low lz bits are 0.
        GpuBigIntMath.ShiftRight(_remainderLow, lz, _tempResult);
    }

    /// <summary><c>a = TempResult · TempBase</c>.</summary>
    internal void MultiplyProduct() =>
        Ntt35ConvolutionLauncher.Multiply(Workspace, _tempResult, _tempBase, _product, _productScratch);

    /// <summary><c>a = TempBase²</c>.</summary>
    internal void SquareProduct() =>
        Ntt35ConvolutionLauncher.Square(Workspace, _tempBase, _product, _productScratch);

    /// <summary>
    /// <c>hr = h·r</c>, <c>qM = q·M</c> and <c>rem = (a - q·M) mod β^(n + 1)</c>, without the correction; needs
    /// <c>a &lt; M·β^n</c>.
    /// </summary>
    internal void SubtractQuotientMultiple()
    {
        var workspace = Workspace;
        Ntt35ConvolutionLauncher.Multiply(
            workspace, _productHigh, _constants.Reciprocal, _highProduct, _highProductScratch);
        Ntt35ConvolutionLauncher.Multiply(
            workspace, _quotient, _constants.Modulus, _quotientProduct, _quotientProductScratch);

        // a - q·M lies in [0, 3M) and 3M < β^(n + 1) / 2, so the low n + 1 words hold it exactly with the top bit 0.
        BigIntWideOps.AddSubtractModulo(_productLow, _quotientProductLow, _remainder, subtract: true);
    }

    /// <summary>Frees every buffer and the constants.</summary>
    public void Dispose()
    {
        // The views free nothing: the ownership analyzer (GSH0022) cannot tell a view from a buffer, so they are
        // disposed like one.
        _remainderLow.Dispose();
        _quotientProductLow.Dispose();
        _quotient.Dispose();
        _productLow.Dispose();
        _productHigh.Dispose();

        _quotientProductScratch.Dispose();
        _highProductScratch.Dispose();
        _productScratch.Dispose();
        _remainder.Dispose();
        _quotientProduct.Dispose();
        _highProduct.Dispose();
        _product.Dispose();
        _tempBase.Dispose();
        _tempResult.Dispose();
        _constants.Dispose();
    }
}
