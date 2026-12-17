using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Identity.Infrastructure.Persistence.Identifiers;

/// <summary>Stores ordinal strings as UTF-8 bytes with a nonzero terminator for exact SQL comparisons.</summary>
internal static class OrdinalString
{
    /// <summary>The Entity Framework converter for terminated ordinal UTF-8 strings.</summary>
    internal static readonly ValueConverter<string, byte[]> Converter = new(
        value => Encode(value),
        value => Decode(value));

    /// <summary>Encodes a string as UTF-8 followed by a byte with value one.</summary>
    /// <param name="value">The string to encode.</param>
    /// <returns>The terminated UTF-8 representation.</returns>
    internal static byte[] Encode(string value)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(value) + 1];
        Encoding.UTF8.GetBytes(value.AsSpan(), bytes.AsSpan());
        bytes[^1] = 1;
        return bytes;
    }

    /// <summary>Decodes a terminated ordinal UTF-8 string.</summary>
    /// <param name="value">The terminated byte representation.</param>
    /// <returns>The decoded string.</returns>
    internal static string Decode(byte[] value)
    {
        if (value.Length == 0 || value[^1] != 1)
        {
            throw new InvalidOperationException("The persisted ordinal string is invalid.");
        }

        return Encoding.UTF8.GetString(value.AsSpan(0, value.Length - 1));
    }
}
