using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GoodPixel.Formats.Png;

namespace GoodPixel.Formats.Zip;

public sealed record ZipEntryInfo(string Name, ushort Flags, ushort Method, uint Crc, long CompressedSize, long UncompressedSize, long LocalHeaderOffset);

/// <summary>
/// Minimal, defensive ZIP reader (no ZIP64, no multi-disk, stored/deflate only). Entry names are validated and never
/// used as file-system paths. Reads are bounded by the declared size and verified against it and the CRC.
/// </summary>
public sealed class SafeZipReader
{
    private readonly Stream _stream;

    private SafeZipReader(Stream stream, List<ZipEntryInfo> entries)
    {
        _stream = stream;
        Entries = entries;
    }

    public IReadOnlyList<ZipEntryInfo> Entries { get; }

    public static SafeZipReader Open(Stream stream, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanRead)
        {
            throw new ArgumentException("A seekable stream is required.", nameof(stream));
        }

        var length = stream.Length;
        if (length < 22)
        {
            throw Error(FormatError.NotAZip, "File is not a ZIP archive.");
        }

        // End of central directory: last 22 bytes + up to 64 KiB comment.
        var tailLength = (int)Math.Min(length, 22 + 65535);
        var tail = new byte[tailLength];
        stream.Position = length - tailLength;
        stream.ReadExactly(tail);
        var eocd = -1;
        for (var i = tailLength - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) == 0x06054b50)
            {
                eocd = i;
                break;
            }
        }

        if (eocd < 0)
        {
            throw Error(FormatError.NotAZip, "File is not a ZIP archive.");
        }

        var e = tail.AsSpan(eocd);
        var disk = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]);
        var cdDisk = BinaryPrimitives.ReadUInt16LittleEndian(e[6..]);
        var countDisk = BinaryPrimitives.ReadUInt16LittleEndian(e[8..]);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(e[10..]);
        var cdSize = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]);
        var cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(e[16..]);
        if (disk != 0 || cdDisk != 0 || countDisk != count)
        {
            throw Error(FormatError.ZipCorrupt, "Multi-disk archives are not supported.");
        }

        if (count == 0xFFFF || cdOffset == 0xFFFFFFFF || cdSize == 0xFFFFFFFF)
        {
            throw Error(FormatError.ZipTooLarge, "ZIP64 archives are not supported.");
        }

        if (count > maxEntries)
        {
            throw Error(FormatError.ZipTooLarge, "Archive has too many entries.");
        }

        if ((long)cdOffset + cdSize > length - tailLength + eocd)
        {
            throw Error(FormatError.ZipCorrupt, "Central directory is out of range.");
        }

        var cd = new byte[cdSize];
        stream.Position = cdOffset;
        stream.ReadExactly(cd);
        var entries = new List<ZipEntryInfo>(count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var p = 0;
        for (var i = 0; i < count; i++)
        {
            if (p + 46 > cd.Length || BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(p)) != 0x02014b50)
            {
                throw Error(FormatError.ZipCorrupt, "Corrupt central directory.");
            }

            var h = cd.AsSpan(p);
            var madeBy = BinaryPrimitives.ReadUInt16LittleEndian(h[4..]);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(h[8..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(h[10..]);
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(h[16..]);
            var csize = BinaryPrimitives.ReadUInt32LittleEndian(h[20..]);
            var usize = BinaryPrimitives.ReadUInt32LittleEndian(h[24..]);
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(h[28..]);
            var extraLen = BinaryPrimitives.ReadUInt16LittleEndian(h[30..]);
            var commentLen = BinaryPrimitives.ReadUInt16LittleEndian(h[32..]);
            var diskStart = BinaryPrimitives.ReadUInt16LittleEndian(h[34..]);
            var external = BinaryPrimitives.ReadUInt32LittleEndian(h[38..]);
            var localOffset = BinaryPrimitives.ReadUInt32LittleEndian(h[42..]);
            if (p + 46 + nameLen + extraLen + commentLen > cd.Length)
            {
                throw Error(FormatError.ZipCorrupt, "Corrupt central directory.");
            }

            var nameBytes = cd.AsSpan(p + 46, nameLen);
            var name = DecodeName(nameBytes, flags);
            p += 46 + nameLen + extraLen + commentLen;

            if (csize == 0xFFFFFFFF || usize == 0xFFFFFFFF || localOffset == 0xFFFFFFFF)
            {
                throw Error(FormatError.ZipTooLarge, "ZIP64 entries are not supported.");
            }

            if (diskStart != 0)
            {
                throw Error(FormatError.ZipCorrupt, "Multi-disk archives are not supported.");
            }

            ValidateName(name);
            if ((flags & 0x1) != 0 || (flags & 0x40) != 0 || method == 99)
            {
                throw Error(FormatError.ZipEncrypted, "Encrypted ZIP entries are not supported.");
            }

            if (method != 0 && method != 8)
            {
                throw Error(FormatError.ZipUnsupportedCompression, "Unsupported ZIP compression method.");
            }

            if ((madeBy >> 8) == 3 && ((external >> 16) & 0xF000) == 0xA000)
            {
                throw Error(FormatError.ZipSymlink, "Symbolic links are not allowed.");
            }

            if (!names.Add(name) || !folded.Add(name))
            {
                throw Error(FormatError.ZipEntryDuplicate, $"Duplicate entry '{name}'.");
            }

            if (method == 0 && csize != usize)
            {
                throw Error(FormatError.ZipCorrupt, "Stored entry size mismatch.");
            }

            entries.Add(new ZipEntryInfo(name, flags, method, crc, csize, usize, localOffset));
        }

        return new SafeZipReader(stream, entries);
    }

    /// <summary>
    /// Reads an entry fully into memory, enforcing <paramref name="maxBytes"/> on the actual decompressed bytes and
    /// verifying size and CRC.
    /// </summary>
    public byte[] ReadEntry(ZipEntryInfo entry, long maxBytes, int suspiciousRatio = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var ms = new MemoryStream();
        CopyEntry(entry, ms, maxBytes, suspiciousRatio);
        return ms.ToArray();
    }

    /// <summary>Streams an entry to <paramref name="destination"/> with the same bounds and checks as <see cref="ReadEntry"/>.</summary>
    public void CopyEntry(ZipEntryInfo entry, Stream destination, long maxBytes, int suspiciousRatio = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(destination);
        if (entry.UncompressedSize > maxBytes)
        {
            throw Error(FormatError.ZipTooLarge, $"Entry '{entry.Name}' is too large.");
        }

        if (entry.CompressedSize > 0 && entry.UncompressedSize > 1024 * 1024
            && entry.UncompressedSize / entry.CompressedSize > suspiciousRatio)
        {
            throw Error(FormatError.ZipCompressionRatio, $"Entry '{entry.Name}' has a suspicious compression ratio.");
        }

        _stream.Position = entry.LocalHeaderOffset;
        Span<byte> local = stackalloc byte[30];
        _stream.ReadExactly(local);
        if (BinaryPrimitives.ReadUInt32LittleEndian(local) != 0x04034b50)
        {
            throw Error(FormatError.ZipCorrupt, "Corrupt local header.");
        }

        var localMethod = BinaryPrimitives.ReadUInt16LittleEndian(local[8..]);
        var localNameLen = BinaryPrimitives.ReadUInt16LittleEndian(local[26..]);
        var localExtraLen = BinaryPrimitives.ReadUInt16LittleEndian(local[28..]);
        var localName = new byte[localNameLen];
        _stream.ReadExactly(localName);
        if (localMethod != entry.Method || DecodeName(localName, entry.Flags) != entry.Name)
        {
            throw Error(FormatError.ZipCorrupt, "Local header does not match central directory.");
        }

        _stream.Position += localExtraLen;
        if (_stream.Position + entry.CompressedSize > _stream.Length)
        {
            throw Error(FormatError.ZipCorrupt, "Entry data is truncated.");
        }

        using var compressed = new BoundedReadStream(_stream, entry.CompressedSize);
        using var data = entry.Method == 8 ? new DeflateStream(compressed, CompressionMode.Decompress, leaveOpen: true) : (Stream)compressed;
        var buffer = new byte[81920];
        long total = 0;
        uint crc = 0;
        try
        {
            int n;
            while ((n = data.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += n;
                if (total > entry.UncompressedSize || total > maxBytes)
                {
                    throw Error(FormatError.ZipTooLarge, $"Entry '{entry.Name}' expands beyond its declared size.");
                }

                crc = Crc32.Append(crc, buffer.AsSpan(0, n));
                destination.Write(buffer, 0, n);
            }
        }
        catch (InvalidDataException ex)
        {
            throw Error(FormatError.ZipCorrupt, $"Entry '{entry.Name}' is corrupt.", ex);
        }

        if (total != entry.UncompressedSize)
        {
            throw Error(FormatError.ZipCorrupt, $"Entry '{entry.Name}' size mismatch.");
        }

        if (crc != entry.Crc)
        {
            throw Error(FormatError.ZipCorrupt, $"Entry '{entry.Name}' failed its integrity check.");
        }
    }

    internal static void ValidateName(string name)
    {
        if (name.Length == 0 || name.Length > 512 || name[0] == '/' || name.Contains('\\', StringComparison.Ordinal)
            || name.Contains(':', StringComparison.Ordinal) || name.EndsWith('/'))
        {
            throw Error(FormatError.ZipUnsafePath, $"Unsafe or unexpected entry path '{name}'.");
        }

        foreach (var c in name)
        {
            if (char.IsControl(c))
            {
                throw Error(FormatError.ZipUnsafePath, "Entry path contains control characters.");
            }
        }

        foreach (var segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                throw Error(FormatError.ZipUnsafePath, $"Unsafe entry path '{name}'.");
            }
        }
    }

    private static string DecodeName(ReadOnlySpan<byte> bytes, ushort flags)
    {
        // Names are required to be ASCII or flagged UTF-8; CP437 high bytes are rejected as ambiguous.
        var utf8 = (flags & 0x800) != 0;
        foreach (var b in bytes)
        {
            if (b >= 0x80 && !utf8)
            {
                throw Error(FormatError.ZipUnsafePath, "Entry names must be ASCII or UTF-8.");
            }
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw Error(FormatError.ZipUnsafePath, "Invalid entry name encoding.", ex);
        }
    }

    private static FormatValidationException Error(FormatError error, string message, Exception? inner = null) => new(error, message, inner);

    private sealed class BoundedReadStream(Stream inner, long length) : Stream
    {
        private long _remaining = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0)
            {
                return 0;
            }

            var n = inner.Read(buffer, offset, (int)Math.Min(count, _remaining));
            _remaining -= n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
