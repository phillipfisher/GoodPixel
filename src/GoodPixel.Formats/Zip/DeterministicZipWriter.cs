using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GoodPixel.Formats.Png;

namespace GoodPixel.Formats.Zip;

/// <summary>
/// Deterministic ZIP writer: fixed 1980-01-01 timestamps, UTF-8 names, deflate (or store when deflate is larger),
/// no extra fields. Writes to any stream; entries are buffered one at a time.
/// </summary>
public sealed class DeterministicZipWriter : IDisposable
{
    private const ushort DosDate = (0 << 9) | (1 << 5) | 1;
    private readonly Stream _output;
    private readonly List<(byte[] Name, ushort Method, uint Crc, uint CSize, uint USize, uint Offset)> _central = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private bool _finished;

    public DeterministicZipWriter(Stream output)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public void Add(string name, ReadOnlySpan<byte> content)
    {
        ArgumentNullException.ThrowIfNull(name);
        ObjectDisposedException.ThrowIf(_finished, this);
        SafeZipReader.ValidateName(name);
        if (!_names.Add(name))
        {
            throw new ArgumentException($"Duplicate entry '{name}'.", nameof(name));
        }

        var compressed = Deflate(content);
        var method = compressed.Length < content.Length ? (ushort)8 : (ushort)0;
        var payload = method == 8 ? compressed : content.ToArray();
        var crc = Crc32.Compute(content);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var offset = checked((uint)_output.Position);
        Span<byte> h = stackalloc byte[30];
        BinaryPrimitives.WriteUInt32LittleEndian(h, 0x04034b50);
        BinaryPrimitives.WriteUInt16LittleEndian(h[4..], 20);
        BinaryPrimitives.WriteUInt16LittleEndian(h[6..], 0x800);
        BinaryPrimitives.WriteUInt16LittleEndian(h[8..], method);
        BinaryPrimitives.WriteUInt16LittleEndian(h[10..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], DosDate);
        BinaryPrimitives.WriteUInt32LittleEndian(h[14..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(h[18..], checked((uint)payload.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(h[22..], checked((uint)content.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(h[26..], checked((ushort)nameBytes.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(h[28..], 0);
        _output.Write(h);
        _output.Write(nameBytes);
        _output.Write(payload);
        _central.Add((nameBytes, method, crc, (uint)payload.Length, (uint)content.Length, offset));
    }

    public void Finish()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        var cdStart = checked((uint)_output.Position);
        Span<byte> h = stackalloc byte[46];
        foreach (var (name, method, crc, csize, usize, offset) in _central)
        {
            h.Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(h, 0x02014b50);
            BinaryPrimitives.WriteUInt16LittleEndian(h[4..], 20);
            BinaryPrimitives.WriteUInt16LittleEndian(h[6..], 20);
            BinaryPrimitives.WriteUInt16LittleEndian(h[8..], 0x800);
            BinaryPrimitives.WriteUInt16LittleEndian(h[10..], method);
            BinaryPrimitives.WriteUInt16LittleEndian(h[14..], DosDate);
            BinaryPrimitives.WriteUInt32LittleEndian(h[16..], crc);
            BinaryPrimitives.WriteUInt32LittleEndian(h[20..], csize);
            BinaryPrimitives.WriteUInt32LittleEndian(h[24..], usize);
            BinaryPrimitives.WriteUInt16LittleEndian(h[28..], (ushort)name.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(h[42..], offset);
            _output.Write(h);
            _output.Write(name);
        }

        var cdSize = checked((uint)_output.Position - cdStart);
        Span<byte> e = stackalloc byte[22];
        e.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(e, 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(e[8..], checked((ushort)_central.Count));
        BinaryPrimitives.WriteUInt16LittleEndian(e[10..], checked((ushort)_central.Count));
        BinaryPrimitives.WriteUInt32LittleEndian(e[12..], cdSize);
        BinaryPrimitives.WriteUInt32LittleEndian(e[16..], cdStart);
        _output.Write(e);
        _output.Flush();
    }

    public void Dispose() => Finish();

    private static byte[] Deflate(ReadOnlySpan<byte> content)
    {
        using var ms = new MemoryStream();
        using (var d = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            d.Write(content);
        }

        return ms.ToArray();
    }
}
