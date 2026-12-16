using System.Text;

namespace FamilyFinance.Infrastructure.Crypto;

/// <summary>
/// Secrets written for paper: a prefix that says what the secret is, then Crockford base32 (no I, L, O, U) in groups
/// of four, e.g. <c>FF1-7K3Q-…</c>. Reading ignores case, spaces and dashes and maps the look-alike letters.
/// </summary>
internal static class KitText
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(string prefix, ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder(prefix);
        var bits = 0;
        var buffer = 0;
        var count = 0;
        foreach (var b in bytes)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                Append(text, Alphabet[(buffer >> bits) & 31], ref count);
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            Append(text, Alphabet[(buffer << (5 - bits)) & 31], ref count); // the last bits, padded with zeros
        }

        return text.ToString();
    }

    /// <summary>Whether <see cref="Decode"/> would read <paramref name="text"/>.</summary>
    public static bool IsValid(string text, string prefix, int size)
    {
        try
        {
            _ = Decode(text, prefix, size, "secret");
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <param name="what">Named in the error, e.g. "recovery secret".</param>
    public static byte[] Decode(string text, string prefix, int size, string what)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = new StringBuilder();
        foreach (var c in text.ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                clean.Append(c switch { 'O' => '0', 'I' or 'L' => '1', _ => c });
            }
        }

        var characters = (size * 8 + 4) / 5;
        var body = clean.ToString();
        if (!body.StartsWith(prefix, StringComparison.Ordinal) || body.Length != prefix.Length + characters)
        {
            throw new FormatException($"This is not a valid {what} (it starts with {prefix} and has {characters} more characters).");
        }

        var bytes = new byte[size];
        var bits = 0;
        var buffer = 0;
        var index = 0;
        foreach (var c in body[prefix.Length..])
        {
            var value = Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (value < 0)
            {
                throw new FormatException($"'{c}' cannot be in a {what}.");
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8 && index < size)
            {
                bits -= 8;
                bytes[index++] = (byte)(buffer >> bits);
                buffer &= (1 << bits) - 1;
            }
        }

        return bytes;
    }

    private static void Append(StringBuilder text, char c, ref int count)
    {
        if (count++ % 4 == 0)
        {
            text.Append('-');
        }

        text.Append(c);
    }
}
