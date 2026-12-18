using GoodPixel.Content;
using GoodPixel.Formats.Packages;
using GoodPixel.Storage.Backup;
using GoodPixel.Storage.Library;

namespace GoodPixel.Storage.Content;

/// <summary>
/// Accepts a backed-up "downloaded" package only when its exact bytes (git blob SHA-1) were listed as an official
/// package file in the content repository during an earlier check on this device.
/// </summary>
public sealed class OfficialCatalogVerifier(LibraryService library) : IProvenanceVerifier
{
    public bool Verify(PuzzlePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return library.Official.KnownBlobs.Contains(GitBlob.Sha1(package.Bytes.Span));
    }
}