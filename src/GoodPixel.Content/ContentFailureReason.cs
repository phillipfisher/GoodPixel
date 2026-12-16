namespace GoodPixel.Content;

/// <summary>Stable machine-readable reasons for rejected or deferred official content. The app maps these to localized text.</summary>
public enum ContentFailureReason
{
    /// <summary>No failure.</summary>
    None,

    /// <summary>Transaction JSON is malformed, out of bounds or non-canonical.</summary>
    MalformedTransaction,

    /// <summary>Transaction is not a native format-2 transaction (format 1, bundles and other formats are excluded).</summary>
    UnsupportedFormat,

    /// <summary>Transaction ID is not SHA-256 of the signature.</summary>
    IdMismatch,

    /// <summary>The owner address derived from the public key is not whitelisted.</summary>
    OwnerNotWhitelisted,

    /// <summary>RSA-PSS signature over the deep hash is invalid.</summary>
    InvalidSignature,

    /// <summary>Downloaded byte count differs from the signed <c>data_size</c>.</summary>
    DataSizeMismatch,

    /// <summary>Merkle data root of the downloaded bytes differs from the signed <c>data_root</c>.</summary>
    DataRootMismatch,

    /// <summary>Required Good Pixel protocol tags are missing, duplicated or invalid.</summary>
    InvalidTags,

    /// <summary>Signed tags disagree with the payload contents (e.g. puzzle ID or hash).</summary>
    TagContentMismatch,

    /// <summary>Puzzle package failed format validation.</summary>
    InvalidPackage,

    /// <summary>Notice JSON is invalid.</summary>
    InvalidNotice,

    /// <summary>Transaction is not yet mined or has fewer than the required confirmations.</summary>
    InsufficientConfirmations,

    /// <summary>Gateways disagree about, or cannot report, the confirming block.</summary>
    ConfirmationUnavailable,

    /// <summary>Response or payload exceeds the configured safety limit.</summary>
    TooLarge,

    /// <summary>All gateways failed (network error, timeout or HTTP error).</summary>
    NetworkError,

    /// <summary>A gateway returned an invalid response.</summary>
    InvalidGatewayResponse,

    /// <summary>An official package with the same puzzle ID but different bytes exists locally; it is never replaced.</summary>
    PuzzleIdCollision,

    /// <summary>A notice names a package hash or transaction that differs from the local package.</summary>
    NoticeTargetMismatch,
}
