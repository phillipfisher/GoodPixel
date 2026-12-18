using System.Security.Cryptography;
using System.Text;

namespace GoodPixel.Content;

/// <summary>Git object hashing (SHA-1 blob IDs as listed in GitHub tree responses).</summary>
public static class GitBlob
{
    /// <summary>Lowercase hex git blob ID: <c>sha1("blob " + length + "\0" + bytes)</c>.</summary>
    public static string Sha1(ReadOnlySpan<byte> content)
    {
        var header = Encoding.ASCII.GetBytes($"blob {content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}\0");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(header);
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>True for a 40-character lowercase hex object ID.</summary>
    public static bool IsObjectId(string? value)
    {
        if (value is not { Length: 40 })
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigitLower(c) && !char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
