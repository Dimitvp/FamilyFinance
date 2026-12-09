using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace FamilyFinance.Infrastructure.Crypto;

/// <summary>
/// XChaCha20-Poly1305 with a random 24-byte nonce stored in front of the ciphertext. The associated data is
/// authenticated but not stored: opening with different associated data fails, so a box cannot be moved to
/// another place (family, space, purpose) without being noticed.
/// </summary>
public static class SecretBox
{
    public const int KeySize = 32;
    private static readonly AeadAlgorithm Aead = AeadAlgorithm.XChaCha20Poly1305;

    public static int Overhead => Aead.NonceSize + Aead.TagSize;

    public static byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData)
    {
        using var k = Import(key);
        var nonce = RandomNumberGenerator.GetBytes(Aead.NonceSize);
        var ciphertext = Aead.Encrypt(k, nonce, associatedData, plaintext);
        return [.. nonce, .. ciphertext];
    }

    /// <exception cref="CryptographicException">Wrong key, tampered box or different associated data.</exception>
    public static byte[] Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> box, ReadOnlySpan<byte> associatedData)
    {
        if (box.Length < Overhead)
        {
            throw new CryptographicException("The encrypted data is too short.");
        }

        using var k = Import(key);
        var ciphertext = box[Aead.NonceSize..];
        var plaintext = new byte[ciphertext.Length - Aead.TagSize];
        return Aead.Decrypt(k, box[..Aead.NonceSize], associatedData, ciphertext, plaintext)
            ? plaintext
            : throw new CryptographicException("The data could not be decrypted: wrong key or it was changed.");
    }

    private static Key Import(ReadOnlySpan<byte> key) =>
        key.Length == KeySize
            ? Key.Import(Aead, key, KeyBlobFormat.RawSymmetricKey)
            : throw new ArgumentException($"A key is {KeySize} bytes.", nameof(key));

    internal static byte[] Label(string purpose, params ReadOnlySpan<Guid> ids)
    {
        var bytes = new List<byte>(Encoding.UTF8.GetBytes(purpose));
        foreach (var id in ids)
        {
            bytes.Add((byte)'|');
            bytes.AddRange(id.ToByteArray(bigEndian: true));
        }

        return [.. bytes];
    }
}

/// <summary>A symmetric key of a space (the family, "само моя", a shopping list), with the id it is known by.</summary>
public sealed class SpaceKey(Guid id, byte[] key)
{
    public Guid Id { get; } = id;

    internal ReadOnlySpan<byte> Bytes => key.Length == SecretBox.KeySize ? key : throw new ArgumentException("A space key is 32 bytes.", nameof(key));

    public static SpaceKey Generate() => new(Guid.NewGuid(), RandomNumberGenerator.GetBytes(SecretBox.KeySize));

    /// <summary>Encrypts this key with the member's wrapping key, to keep it (or send it to their other devices).</summary>
    public byte[] WrapWith(ReadOnlySpan<byte> wrappingKey) => SecretBox.Seal(wrappingKey, key, SecretBox.Label("familyfinance/space-key/v1", Id));

    public static SpaceKey Unwrap(Guid id, ReadOnlySpan<byte> wrappingKey, ReadOnlySpan<byte> wrapped) =>
        new(id, SecretBox.Open(wrappingKey, wrapped, SecretBox.Label("familyfinance/space-key/v1", id)));

    public override string ToString() => $"SpaceKey({Id})";
}

/// <summary>Public half of a member's (or device's) keys: for verifying their signatures and sending them keys.</summary>
public sealed record PublicIdentity(byte[] SigningKey, byte[] AgreementKey);

/// <summary>
/// A member's own key pairs: Ed25519 to sign changes, X25519 to receive keys from others.
/// Kept on the device only wrapped with the member's wrapping key.
/// </summary>
public sealed class MemberKeys : IDisposable
{
    private readonly Key _signing;
    private readonly Key _agreement;

    private MemberKeys(Key signing, Key agreement)
    {
        _signing = signing;
        _agreement = agreement;
        Public = new PublicIdentity(
            signing.PublicKey.Export(KeyBlobFormat.RawPublicKey),
            agreement.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

    public PublicIdentity Public { get; }

    private static KeyCreationParameters Exportable() => new() { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };

    public static MemberKeys Generate() =>
        new(Key.Create(SignatureAlgorithm.Ed25519, Exportable()), Key.Create(KeyAgreementAlgorithm.X25519, Exportable()));

    /// <summary>Both private keys, encrypted with the wrapping key.</summary>
    public byte[] WrapWith(ReadOnlySpan<byte> wrappingKey)
    {
        var raw = new byte[64];
        try
        {
            _signing.Export(KeyBlobFormat.RawPrivateKey).CopyTo(raw, 0);
            _agreement.Export(KeyBlobFormat.RawPrivateKey).CopyTo(raw, 32);
            return SecretBox.Seal(wrappingKey, raw, SecretBox.Label("familyfinance/member-keys/v1"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    public static MemberKeys Unwrap(ReadOnlySpan<byte> wrappingKey, ReadOnlySpan<byte> wrapped)
    {
        var raw = SecretBox.Open(wrappingKey, wrapped, SecretBox.Label("familyfinance/member-keys/v1"));
        try
        {
            return FromPrivate(raw.AsSpan(0, 32), raw.AsSpan(32, 32));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    internal static MemberKeys FromPrivate(ReadOnlySpan<byte> signingSeed, ReadOnlySpan<byte> agreementPrivate) =>
        new(Key.Import(SignatureAlgorithm.Ed25519, signingSeed, KeyBlobFormat.RawPrivateKey, Exportable()),
            Key.Import(KeyAgreementAlgorithm.X25519, agreementPrivate, KeyBlobFormat.RawPrivateKey, Exportable()));

    /// <summary>
    /// The key of this member's "само моя" space, derived from the member's own private key (HKDF, its own label):
    /// every device that has the member's keys has it, and no one else, without storing or sending it anywhere.
    /// </summary>
    public SpaceKey PrivateSpaceKey()
    {
        var secret = _agreement.Export(KeyBlobFormat.RawPrivateKey);
        try
        {
            var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, SecretBox.KeySize, Public.SigningKey, "familyfinance/private-space/v1"u8.ToArray());
            var id = new Guid(SHA256.HashData([.. "familyfinance/private-space-id/v1"u8, .. Public.SigningKey])[..16]);
            return new SpaceKey(id, key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    public byte[] Sign(ReadOnlySpan<byte> data) => SignatureAlgorithm.Ed25519.Sign(_signing, data);

    public static bool Verify(ReadOnlySpan<byte> signingKey, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature) =>
        PublicKey.TryImport(SignatureAlgorithm.Ed25519, signingKey, KeyBlobFormat.RawPublicKey, out var key)
        && SignatureAlgorithm.Ed25519.Verify(key!, data, signature);

    /// <summary>
    /// Sends a space key to another member: an ephemeral X25519 key agreed with theirs, HKDF-SHA256 over the
    /// shared secret and both public keys, and the space key sealed with the result. Only that member can open it.
    /// </summary>
    public static SharedKey Share(SpaceKey key, PublicIdentity recipient)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(recipient);
        using var ephemeral = Key.Create(KeyAgreementAlgorithm.X25519);
        var ephemeralPublic = ephemeral.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var boxKey = ShareKey(ephemeral, recipient.AgreementKey, ephemeralPublic, recipient.AgreementKey);
        try
        {
            return new SharedKey(key.Id, ephemeralPublic, SecretBox.Seal(boxKey, key.Bytes, SecretBox.Label("familyfinance/share/v1", key.Id)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(boxKey);
        }
    }

    /// <exception cref="CryptographicException">Not meant for this member, or changed on the way.</exception>
    public SpaceKey Receive(SharedKey shared)
    {
        ArgumentNullException.ThrowIfNull(shared);
        var boxKey = ShareKey(_agreement, shared.EphemeralPublicKey, shared.EphemeralPublicKey, Public.AgreementKey);
        try
        {
            return new SpaceKey(shared.KeyId, SecretBox.Open(boxKey, shared.Box, SecretBox.Label("familyfinance/share/v1", shared.KeyId)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(boxKey);
        }
    }

    private static byte[] ShareKey(Key own, byte[] otherPublic, byte[] ephemeralPublic, byte[] recipientPublic)
    {
        var other = PublicKey.Import(KeyAgreementAlgorithm.X25519, otherPublic, KeyBlobFormat.RawPublicKey);
        using var secret = KeyAgreementAlgorithm.X25519.Agree(own, other)
            ?? throw new CryptographicException("The other key is not a valid X25519 key.");
        return KeyDerivationAlgorithm.HkdfSha256.DeriveBytes(secret, [.. ephemeralPublic, .. recipientPublic], "familyfinance/share/v1"u8, SecretBox.KeySize);
    }

    public void Dispose()
    {
        _signing.Dispose();
        _agreement.Dispose();
    }
}

/// <summary>A space key sent to one member.</summary>
public sealed record SharedKey(Guid KeyId, byte[] EphemeralPublicKey, byte[] Box);
