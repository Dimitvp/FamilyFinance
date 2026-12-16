using System.Security.Cryptography;
using FamilyFinance.Infrastructure.Crypto;

namespace FamilyFinance.Infrastructure.Persistence.Encryption;

/// <summary>
/// The key the local database is encrypted with: 256 random bits. On this computer it is kept protected by the
/// operating system (<see cref="DatabaseKeyFile"/>); on paper it is written as <c>FFDB1-…</c> so the data can be
/// opened after Windows is reinstalled or on another computer.
/// </summary>
public sealed class DatabaseKey : IEquatable<DatabaseKey>
{
    public const int Size = 32;
    private const string Prefix = "FFDB1";
    private readonly byte[] _bytes;

    private DatabaseKey(byte[] bytes) => _bytes = bytes;

    public static DatabaseKey Generate() => new(RandomNumberGenerator.GetBytes(Size));

    public static DatabaseKey FromBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length == Size ? new DatabaseKey(bytes.ToArray()) : throw new ArgumentException($"A database key is {Size} bytes.", nameof(bytes));

    /// <exception cref="FormatException">The text is not a database key.</exception>
    public static DatabaseKey Parse(string text) => new(KitText.Decode(text, Prefix, Size, "database key"));

    public static bool TryParse(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DatabaseKey? key)
    {
        key = KitText.IsValid(text, Prefix, Size) ? Parse(text) : null;
        return key is not null;
    }

    /// <summary>The text to write down.</summary>
    public string ToKitText() => KitText.Encode(Prefix, _bytes);

    /// <summary>What SQLite3 Multiple Ciphers is opened with.</summary>
    internal string ConnectionPassword => Convert.ToHexString(_bytes);

    internal byte[] ToBytes() => (byte[])_bytes.Clone();

    public bool Equals(DatabaseKey? other) => other is not null && CryptographicOperations.FixedTimeEquals(_bytes, other._bytes);

    public override bool Equals(object? obj) => Equals(obj as DatabaseKey);

    public override int GetHashCode() => 0; // not used as a dictionary key; avoids leaking bits of the key

    /// <summary>Never the key itself, so it cannot end up in a log by accident.</summary>
    public override string ToString() => "DatabaseKey(hidden)";
}
