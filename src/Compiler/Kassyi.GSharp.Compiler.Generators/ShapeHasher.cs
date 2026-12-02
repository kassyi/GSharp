#nullable enable
using System.Security.Cryptography;
using System.Text;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Hashes the tokens of a body as they are produced, so that the text of the body is never built or kept.
/// </summary>
/// <remarks>
/// Two bodies share a key when their SHA-256 hashes are equal; a collision that merged two groups by mistake needs
/// about 2^128 bodies, so it is not handled.
/// </remarks>
internal sealed class ShapeHasher : IDisposable
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[] _buffer = new byte[256];

    /// <summary>Gets the number of tokens added.</summary>
    public int TokenCount { get; private set; }

    /// <summary>Adds one token; a space after it keeps <c>a b</c> and <c>ab</c> apart.</summary>
    public void Add(string token)
    {
        var length = Encoding.UTF8.GetMaxByteCount(token.Length) + 1;
        if (_buffer.Length < length)
        {
            _buffer = new byte[length];
        }

        var written = Encoding.UTF8.GetBytes(token, 0, token.Length, _buffer, 0);
        _buffer[written] = (byte)' ';
        _hash.AppendData(_buffer, 0, written + 1);
        TokenCount++;
    }

    /// <summary>Gets the key of the tokens added, as 64 hexadecimal digits.</summary>
    public string GetKey() => Convert.ToHexString(_hash.GetHashAndReset());

    public void Dispose() => _hash.Dispose();
}
