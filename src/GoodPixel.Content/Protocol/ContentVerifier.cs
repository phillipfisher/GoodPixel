using System.Security.Cryptography;
using GoodPixel.Content.Crypto;
using GoodPixel.Content.Transactions;
using GoodPixel.Formats;
using GoodPixel.Formats.Packages;

namespace GoodPixel.Content.Protocol;

/// <summary>Outcome of payload verification.</summary>
public sealed class PayloadVerificationResult
{
    internal PayloadVerificationResult(ContentFailureReason reason, ProtocolTags? tags = null, PuzzlePackage? package = null, ContentNotice? notice = null)
    {
        Reason = reason;
        Tags = tags;
        Package = package;
        Notice = notice;
    }

    /// <summary><see cref="ContentFailureReason.None"/> when the payload is authentic and consistent.</summary>
    public ContentFailureReason Reason { get; }

    /// <summary>True when verified.</summary>
    public bool IsValid => Reason == ContentFailureReason.None;

    /// <summary>Validated protocol tags (when tags were valid).</summary>
    public ProtocolTags? Tags { get; }

    /// <summary>The validated package for <see cref="ContentKind.Puzzle"/>.</summary>
    public PuzzlePackage? Package { get; }

    /// <summary>The validated notice for withdraw/reinstate transactions.</summary>
    public ContentNotice? Notice { get; }
}

/// <summary>
/// Binds downloaded bytes to a (separately verified) signed transaction: exact <c>data_size</c>, recomputed Merkle
/// <c>data_root</c>, then content validation and tag/content consistency.
/// </summary>
public static class ContentVerifier
{
    /// <summary>
    /// Verifies <paramref name="data"/> against <paramref name="transaction"/>. Call only after
    /// <see cref="ArweaveTransactionVerifier"/> accepted the envelope.
    /// </summary>
    public static PayloadVerificationResult VerifyPayload(ArweaveTransaction transaction, ReadOnlyMemory<byte> data, FormatLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        limits ??= FormatLimits.Default;
        if (!ProtocolTagNames.TryRead(transaction, out var tags))
        {
            return new(ContentFailureReason.InvalidTags);
        }

        if (transaction.DataSize != data.Length)
        {
            return new(ContentFailureReason.DataSizeMismatch, tags);
        }

        var root = ArweaveMerkle.ComputeDataRoot(data.Span);
        if (!CryptographicOperations.FixedTimeEquals(root, transaction.DataRoot.Span))
        {
            return new(ContentFailureReason.DataRootMismatch, tags);
        }

        if (tags.Kind == ContentKind.Puzzle)
        {
            if (data.Length > limits.MaxPackageBytes)
            {
                return new(ContentFailureReason.TooLarge, tags);
            }

            PuzzlePackage package;
            try
            {
                package = PuzzlePackageReader.Read(data.ToArray(), limits);
            }
            catch (FormatValidationException)
            {
                return new(ContentFailureReason.InvalidPackage, tags);
            }

            if (package.PuzzleId != tags.PuzzleId
                || (tags.PackageSha256 is not null && !string.Equals(tags.PackageSha256, package.Sha256, StringComparison.Ordinal)))
            {
                return new(ContentFailureReason.TagContentMismatch, tags);
            }

            return new(ContentFailureReason.None, tags, package: package);
        }

        if (data.Length > ContentNotice.MaxBytes)
        {
            return new(ContentFailureReason.TooLarge, tags);
        }

        if (!ContentNotice.TryParse(data, out var notice))
        {
            return new(ContentFailureReason.InvalidNotice, tags);
        }

        if (notice.PuzzleId != tags.PuzzleId || notice.RequiredKind != tags.Kind)
        {
            return new(ContentFailureReason.TagContentMismatch, tags);
        }

        return new(ContentFailureReason.None, tags, notice: notice);
    }

    /// <summary>Lowercase hex SHA-256 of <paramref name="data"/>.</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
