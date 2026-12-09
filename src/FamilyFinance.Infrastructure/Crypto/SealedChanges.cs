using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using FamilyFinance.Application.Sync;

namespace FamilyFinance.Infrastructure.Crypto;

/// <summary>
/// A batch of changes as the relay server keeps it: everything it may see is in the header (which family,
/// which space, which key, the order number, who signed). The changes themselves are only in the box.
/// </summary>
public sealed record SealedChanges(int Version, Guid FamilyId, Guid SpaceId, Guid KeyId, long Sequence, byte[] Signer, byte[] Box, byte[] Signature);

/// <summary>
/// Seals and opens batches of changes (sync-design.md, т. 5): encrypted with the space key, the header bound in
/// as associated data, and the header plus box signed with the author's Ed25519 key. Opening checks the signature
/// first, then that the signer is a trusted member, then decrypts — a box moved to another family, space or
/// position, or changed in any byte, is refused.
/// </summary>
public static class ChangeSealing
{
    public const int CurrentVersion = 1;

    public static SealedChanges Seal(IReadOnlyList<ChangeEvent> changes, SpaceKey key, Guid familyId, Guid spaceId, long sequence, MemberKeys author)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(author);
        var header = Header(CurrentVersion, familyId, spaceId, key.Id, sequence, author.Public.SigningKey);
        var box = SecretBox.Seal(key.Bytes, Serialize(changes), header);
        return new SealedChanges(CurrentVersion, familyId, spaceId, key.Id, sequence, author.Public.SigningKey, box, author.Sign([.. header, .. box]));
    }

    /// <param name="isTrustedSigner">Whether a signing key belongs to a member of this family (from the verified member list).</param>
    /// <exception cref="CryptographicException">Unknown version, bad signature, untrusted signer, wrong key or changed data.</exception>
    public static IReadOnlyList<ChangeEvent> Open(SealedChanges sealedChanges, SpaceKey key, Func<byte[], bool> isTrustedSigner)
    {
        ArgumentNullException.ThrowIfNull(sealedChanges);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(isTrustedSigner);
        var s = sealedChanges;
        if (s.Version != CurrentVersion)
        {
            throw new CryptographicException($"Unknown format version {s.Version}.");
        }

        if (s.KeyId != key.Id)
        {
            throw new CryptographicException("The changes were sealed with another key.");
        }

        var header = Header(s.Version, s.FamilyId, s.SpaceId, s.KeyId, s.Sequence, s.Signer);
        if (!MemberKeys.Verify(s.Signer, [.. header, .. s.Box], s.Signature))
        {
            throw new CryptographicException("The signature does not match: the changes were altered.");
        }

        if (!isTrustedSigner(s.Signer))
        {
            throw new CryptographicException("Signed by a key that is not a member of this family.");
        }

        return Deserialize(SecretBox.Open(key.Bytes, s.Box, header));
    }

    /// <summary>
    /// Whether the batch is intact and signed by its stated signer — checkable without any key, so the relay
    /// server refuses broken or forged batches without being able to read them.
    /// </summary>
    public static bool HasValidSignature(SealedChanges sealedChanges)
    {
        ArgumentNullException.ThrowIfNull(sealedChanges);
        var s = sealedChanges;
        return s.Version == CurrentVersion
            && MemberKeys.Verify(s.Signer, [.. Header(s.Version, s.FamilyId, s.SpaceId, s.KeyId, s.Sequence, s.Signer), .. s.Box], s.Signature);
    }

    private static byte[] Header(int version, Guid familyId, Guid spaceId, Guid keyId, long sequence, byte[] signer)
    {
        var bytes = new byte[8 + 4 + (3 * 16) + 8 + signer.Length];
        "ffchg1\0\0"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), version);
        familyId.TryWriteBytes(bytes.AsSpan(12), bigEndian: true, out _);
        spaceId.TryWriteBytes(bytes.AsSpan(28), bigEndian: true, out _);
        keyId.TryWriteBytes(bytes.AsSpan(44), bigEndian: true, out _);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(60), sequence);
        signer.CopyTo(bytes, 68);
        return bytes;
    }

    private static byte[] Serialize(IReadOnlyList<ChangeEvent> changes) =>
        JsonSerializer.SerializeToUtf8Bytes(changes.Select(c => new Line(c.Table, c.RowKey, c.Column, c.Value, c.Clock.ToString())).ToList());

    private static List<ChangeEvent> Deserialize(byte[] json) =>
        [.. (JsonSerializer.Deserialize<List<Line>>(json) ?? []).Select(l => new ChangeEvent(l.T, l.K, l.C, l.V, HlcTimestamp.Parse(l.H)))];

    private sealed record Line(string T, string K, string C, string? V, string H);
}
