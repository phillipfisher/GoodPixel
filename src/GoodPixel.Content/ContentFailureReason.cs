namespace GoodPixel.Content;

/// <summary>Stable machine-readable reasons for rejected or deferred official content. The app maps these to localized text.</summary>
public enum ContentFailureReason
{
    /// <summary>No failure.</summary>
    None,

    /// <summary>Puzzle package failed format validation.</summary>
    InvalidPackage,

    /// <summary>The content repository's <c>withdrawn.json</c> is invalid; the check stops before changing anything.</summary>
    InvalidWithdrawalList,

    /// <summary>Downloaded bytes do not hash to the git blob SHA listed in the repository tree.</summary>
    BlobHashMismatch,

    /// <summary>The puzzle ID inside the package differs from the UUID in its file name.</summary>
    PathMismatch,

    /// <summary>The repository tree listing was truncated by GitHub; some files may be missing from this check.</summary>
    TruncatedListing,

    /// <summary>Response or payload exceeds the configured safety limit.</summary>
    TooLarge,

    /// <summary>Network error, timeout or unexpected HTTP status.</summary>
    NetworkError,

    /// <summary>GitHub refused the request because the hourly anonymous rate limit was reached.</summary>
    RateLimited,

    /// <summary>GitHub returned a response that could not be understood.</summary>
    InvalidResponse,

    /// <summary>An official package with the same puzzle ID but different bytes exists locally; it is never replaced.</summary>
    PuzzleIdCollision,
}