using GoodPixel.Content.Protocol;
using GoodPixel.Content.Transactions;
using GoodPixel.Formats.Packages;
using GoodPixel.Storage.Backup;

namespace GoodPixel.Storage.Content;

/// <summary>
/// Re-authenticates an official package found in a backup from its stored Arweave transaction envelope:
/// RSA-PSS signature by a whitelisted owner, transaction ID, signed data root over the exact package bytes and protocol tags.
/// </summary>
public sealed class ArweaveProvenanceVerifier : IProvenanceVerifier
{
    private readonly IReadOnlyCollection<string> _owners;

    public ArweaveProvenanceVerifier(IReadOnlyCollection<string> whitelistedOwners) => _owners = whitelistedOwners;

    public bool Verify(PuzzlePackage package, string transactionId, byte[] provenance)
    {
        if (_owners.Count == 0 || !ArweaveTransactionParser.TryParse(provenance, out var tx, out _) || tx.Id != transactionId)
        {
            return false;
        }

        if (!ArweaveTransactionVerifier.Verify(tx, _owners).IsValid)
        {
            return false;
        }

        var payload = ContentVerifier.VerifyPayload(tx, package.Bytes);
        return payload.IsValid && payload.Package is { } p && p.PuzzleId == package.PuzzleId && p.Sha256 == package.Sha256;
    }
}
