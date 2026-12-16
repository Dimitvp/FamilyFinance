using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace FamilyFinance.Infrastructure.Crypto;

/// <summary>
/// Password-stretching settings kept next to the account. Not secret, but fixed per account: changing them
/// changes every key derived from the password.
/// </summary>
/// <param name="MemoryKiB">Argon2id memory in KiB (64 MiB by default — slow for an attacker, fine for a phone).</param>
public sealed record KdfParameters(byte[] Salt, int Passes, int MemoryKiB, int Parallelism)
{
    public const int SaltSize = 16;

    public static KdfParameters NewDefault() => new(RandomNumberGenerator.GetBytes(SaltSize), 3, 64 * 1024, 1);
}

/// <summary>
/// The account's keys, as in the design (sync-design.md, т. 4): the password is stretched with Argon2id and
/// combined with the recovery-kit secret, so a leaked password alone opens nothing. From the master key come two
/// unrelated keys: one that wraps the family's keys and one for logging in, so the server never learns the first.
/// </summary>
public static class KeyDerivation
{
    private static readonly byte[] MasterInfo = "familyfinance/master/v1"u8.ToArray();
    private static readonly byte[] WrapInfo = "familyfinance/wrap/v1"u8.ToArray();
    private static readonly byte[] LoginInfo = "familyfinance/login/v1"u8.ToArray();

    /// <summary>Argon2id over the password (Unicode-normalised, so the same password typed on any device matches).</summary>
    public static byte[] StretchPassword(string password, KdfParameters parameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.Salt.Length != KdfParameters.SaltSize)
        {
            throw new ArgumentException($"The salt must be {KdfParameters.SaltSize} bytes.", nameof(parameters));
        }

        var argon = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            DegreeOfParallelism = parameters.Parallelism,
            MemorySize = parameters.MemoryKiB,
            NumberOfPasses = parameters.Passes,
        });
        // UTF-8 bytes explicitly: NSec's string overload encodes differently from other Argon2 implementations.
        var utf8 = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        try
        {
            return argon.DeriveBytes(utf8, parameters.Salt, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }

    /// <summary>The master key: stretched password and recovery secret through HKDF-SHA256. Zero it after use.</summary>
    public static byte[] MasterKey(string password, RecoverySecret secret, KdfParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var stretched = StretchPassword(password, parameters);
        var material = new byte[stretched.Length + RecoverySecret.Size];
        try
        {
            stretched.CopyTo(material, 0);
            secret.CopyTo(material.AsSpan(stretched.Length));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 32, parameters.Salt, MasterInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stretched);
            CryptographicOperations.ZeroMemory(material);
        }
    }

    /// <summary>Wraps (encrypts) the family's and the member's own keys. Never leaves the device.</summary>
    public static byte[] WrappingKey(ReadOnlySpan<byte> masterKey) => Expand(masterKey, WrapInfo);

    /// <summary>For the login protocol (OPAQUE/SRP, stage 5); unrelated to the wrapping key.</summary>
    public static byte[] LoginKey(ReadOnlySpan<byte> masterKey) => Expand(masterKey, LoginInfo);

    private static byte[] Expand(ReadOnlySpan<byte> masterKey, byte[] info)
    {
        if (masterKey.Length != 32)
        {
            throw new ArgumentException("The master key must be 32 bytes.", nameof(masterKey));
        }

        var output = new byte[32];
        HKDF.Expand(HashAlgorithmName.SHA256, masterKey, output, info);
        return output;
    }
}

/// <summary>
/// The secret printed in the recovery kit: 160 random bits, never sent anywhere. Written as kit text
/// (<see cref="KitText"/>), e.g. <c>FF1-7K3Q-…</c>, so it can be typed back from paper.
/// </summary>
public sealed class RecoverySecret
{
    public const int Size = 20;
    private const string Prefix = "FF1";
    private readonly byte[] _bytes;

    private RecoverySecret(byte[] bytes) => _bytes = bytes;

    public static RecoverySecret Generate() => new(RandomNumberGenerator.GetBytes(Size));

    public static RecoverySecret FromBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length == Size ? new RecoverySecret(bytes.ToArray()) : throw new ArgumentException($"A recovery secret is {Size} bytes.", nameof(bytes));

    public static RecoverySecret Parse(string text) => new(KitText.Decode(text, Prefix, Size, "recovery secret"));

    /// <summary>Whether <see cref="Parse"/> would read <paramref name="text"/>.</summary>
    public static bool IsValid(string text) => KitText.IsValid(text, Prefix, Size);

    public void CopyTo(Span<byte> destination) => _bytes.CopyTo(destination);

    /// <summary>Never the secret itself, so it cannot end up in a log by accident.</summary>
    public override string ToString() => "RecoverySecret(hidden)";

    /// <summary>The text for the recovery kit.</summary>
    public string ToKitText() => KitText.Encode(Prefix, _bytes);
}
