using System.Security.Cryptography;
using GoodPixel.Content.Crypto;

namespace GoodPixel.Content.Transactions;

/// <summary>Outcome of envelope verification.</summary>
/// <param name="Reason"><see cref="ContentFailureReason.None"/> when valid.</param>
/// <param name="OwnerAddress">Address derived from the transaction's public key.</param>
public sealed record TransactionVerificationResult(ContentFailureReason Reason, string OwnerAddress)
{
    /// <summary>True when every envelope check passed.</summary>
    public bool IsValid => Reason == ContentFailureReason.None;
}

/// <summary>
/// Verifies a native format-2 transaction envelope locally: format, ID = base64url(SHA-256(signature)),
/// owner address = base64url(SHA-256(modulus)) is whitelisted, and the RSA-PSS signature over the deep hash.
/// Gateway claims (owner address fields, status, GraphQL results) are never consulted.
/// </summary>
public static class ArweaveTransactionVerifier
{
    /// <summary>Verifies <paramref name="transaction"/> against a single whitelisted owner address.</summary>
    public static TransactionVerificationResult Verify(ArweaveTransaction transaction, string expectedOwnerAddress) =>
        Verify(transaction, [expectedOwnerAddress]);

    /// <summary>Verifies <paramref name="transaction"/> against a set of whitelisted owner addresses.</summary>
    public static TransactionVerificationResult Verify(ArweaveTransaction transaction, IReadOnlyCollection<string> whitelistedOwners)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(whitelistedOwners);
        var address = transaction.OwnerAddress;
        if (transaction.Format != 2)
        {
            return new(ContentFailureReason.UnsupportedFormat, address);
        }

        if (!string.Equals(Base64Url.Encode(SHA256.HashData(transaction.Signature.Span)), transaction.Id, StringComparison.Ordinal))
        {
            return new(ContentFailureReason.IdMismatch, address);
        }

        if (!whitelistedOwners.Contains(address, StringComparer.Ordinal))
        {
            return new(ContentFailureReason.OwnerNotWhitelisted, address);
        }

        if (!RsaPssVerifier.Verify(transaction.Owner.Span, transaction.GetSignatureData(), transaction.Signature.Span))
        {
            return new(ContentFailureReason.InvalidSignature, address);
        }

        return new(ContentFailureReason.None, address);
    }
}
