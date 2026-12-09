using System.Security.Cryptography;
using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using NSec.Cryptography;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>
/// Stage 3 of the sync design. Known-answer vectors from the standards check that the primitives are called
/// correctly; the rest checks what the design promises: wrong keys, moved or changed data and strangers are refused.
/// </summary>
public sealed class CryptoTests
{
    private static readonly Guid Family = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Space = Guid.Parse("22222222-2222-2222-2222-222222222222");

    // ---- Known-answer vectors ----

    [Fact]
    public void XChaCha20Poly1305_MatchesTheDraftVector()
    {
        // draft-irtf-cfrg-xchacha-03, A.3.1 (also re-computed independently with HChaCha20 + ChaCha20-Poly1305)
        var key = Enumerable.Range(0x80, 32).Select(i => (byte)i).ToArray();
        var nonce = Enumerable.Range(0x40, 24).Select(i => (byte)i).ToArray();
        var aad = Convert.FromHexString("50515253c0c1c2c3c4c5c6c7");
        var plaintext = "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it."u8;
        using var k = Key.Import(AeadAlgorithm.XChaCha20Poly1305, key, KeyBlobFormat.RawSymmetricKey);

        var ciphertext = AeadAlgorithm.XChaCha20Poly1305.Encrypt(k, nonce, aad, plaintext);

        Assert.Equal(
            "bd6d179d3e83d43b9576579493c0e939572a1700252bfaccbed2902c21396cbb731c7f1b0b4aa6440bf3a82f4eda7e39ae64c6708c54c216cb96b72e1213b4522f8c9ba40db5d945b11b69b982c1bb9e3f3fac2bc369488f76b2383565d3fff921f9664c97637da9768812f615c68b13b52ec0875924c1c7987947deafd8780acf49",
            Convert.ToHexStringLower(ciphertext));
        Assert.Equal(plaintext.ToArray(), SecretBox.Open(key, [.. nonce, .. ciphertext], aad));
    }

    [Fact]
    public void Ed25519_MatchesRfc8032TestOne()
    {
        using var keys = MemberKeys.FromPrivate(
            Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60"), new byte[32]);

        Assert.Equal("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", Convert.ToHexStringLower(keys.Public.SigningKey));
        Assert.Equal(
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b",
            Convert.ToHexStringLower(keys.Sign([])));
    }

    [Fact]
    public void X25519_MatchesRfc7748()
    {
        var alicePrivate = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        var bobPublic = Convert.FromHexString("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f");
        using var alice = Key.Import(KeyAgreementAlgorithm.X25519, alicePrivate, KeyBlobFormat.RawPrivateKey);
        using var shared = KeyAgreementAlgorithm.X25519.Agree(alice, PublicKey.Import(KeyAgreementAlgorithm.X25519, bobPublic, KeyBlobFormat.RawPublicKey))!;

        Assert.Equal("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", Convert.ToHexStringLower(alice.PublicKey.Export(KeyBlobFormat.RawPublicKey)));
        // HKDF with empty salt/info over the shared secret equals HKDF over the RFC's shared value.
        var expected = HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromHexString("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742"), 32);
        Assert.Equal(expected, KeyDerivationAlgorithm.HkdfSha256.DeriveBytes(shared, [], [], 32));
    }

    [Fact]
    public void Hkdf_MatchesRfc5869TestOne()
    {
        var okm = HKDF.DeriveKey(HashAlgorithmName.SHA256, Enumerable.Repeat((byte)0x0b, 22).ToArray(), 42,
            Convert.FromHexString("000102030405060708090a0b0c"), Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9"));

        Assert.Equal("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865", Convert.ToHexStringLower(okm));
    }

    [Fact]
    public void Argon2id_MatchesTheReferenceImplementation()
    {
        // Computed with argon2-cffi (the reference C code): t=3, m=64 MiB, p=1, 32 bytes.
        var parameters = new KdfParameters("ff-test-salt-16b"u8.ToArray(), 3, 64 * 1024, 1);

        var stretched = KeyDerivation.StretchPassword("correct horse battery staple", parameters);

        Assert.Equal("785a21b550f7883e662f69ad7b550538d5c55ab85db2c052294be4f71ff7fa0c", Convert.ToHexStringLower(stretched));
    }

    // ---- Account keys ----

    [Fact]
    public void TheMasterKey_NeedsBothThePasswordAndTheRecoverySecret()
    {
        var parameters = Fast();
        var secret = RecoverySecret.Generate();
        var master = KeyDerivation.MasterKey("парола", secret, parameters);

        Assert.Equal(master, KeyDerivation.MasterKey("парола", RecoverySecret.Parse(secret.ToKitText()), parameters));
        Assert.NotEqual(master, KeyDerivation.MasterKey("парола", RecoverySecret.Generate(), parameters));
        Assert.NotEqual(master, KeyDerivation.MasterKey("Парола", secret, parameters));
        Assert.NotEqual(KeyDerivation.WrappingKey(master), KeyDerivation.LoginKey(master));
    }

    [Fact]
    public void ThePasswordIsNormalised_SoComposedAndDecomposedLettersMatch()
    {
        var parameters = Fast();
        var secret = RecoverySecret.Generate();

        Assert.Equal(
            KeyDerivation.MasterKey("й", secret, parameters),   // U+0439
            KeyDerivation.MasterKey("й", secret, parameters));  // и + combining breve
    }

    [Fact]
    public void TheRecoverySecret_ReadsBackFromPaper_AndIsNotPrintedByAccident()
    {
        var secret = RecoverySecret.Generate();
        var text = secret.ToKitText();

        Assert.Matches("^FF1(-[0-9A-HJKMNP-TV-Z]{4}){8}$", text);
        var typed = text.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal).Replace('0', 'o').Replace('1', 'l');
        Assert.Equal(text, RecoverySecret.Parse(typed).ToKitText());
        Assert.DoesNotContain(text[4..8], secret.ToString(), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => RecoverySecret.Parse("FF1-1234"));
    }

    // ---- Keys and boxes ----

    [Fact]
    public void ASpaceKey_WrappedForTheMember_OpensOnlyWithTheirWrappingKey()
    {
        var space = SpaceKey.Generate();
        var wrapping = RandomNumberGenerator.GetBytes(32);
        var wrapped = space.WrapWith(wrapping);

        var back = SpaceKey.Unwrap(space.Id, wrapping, wrapped);

        Assert.Equal(space.Bytes.ToArray(), back.Bytes.ToArray());
        Assert.ThrowsAny<CryptographicException>(() => SpaceKey.Unwrap(space.Id, RandomNumberGenerator.GetBytes(32), wrapped));
        Assert.ThrowsAny<CryptographicException>(() => SpaceKey.Unwrap(Guid.NewGuid(), wrapping, wrapped)); // bound to its id
    }

    [Fact]
    public void AMembersKeys_SurviveWrapping()
    {
        using var keys = MemberKeys.Generate();
        var wrapping = RandomNumberGenerator.GetBytes(32);

        using var back = MemberKeys.Unwrap(wrapping, keys.WrapWith(wrapping));

        Assert.Equal(keys.Public.SigningKey, back.Public.SigningKey);
        Assert.Equal(keys.Public.AgreementKey, back.Public.AgreementKey);
    }

    [Fact]
    public void ASharedSpaceKey_OpensForTheInvitedMemberOnly()
    {
        using var maria = MemberKeys.Generate();
        using var stranger = MemberKeys.Generate();
        var space = SpaceKey.Generate();

        var shared = MemberKeys.Share(space, maria.Public);

        Assert.Equal(space.Bytes.ToArray(), maria.Receive(shared).Bytes.ToArray());
        Assert.ThrowsAny<CryptographicException>(() => stranger.Receive(shared));
        Assert.ThrowsAny<CryptographicException>(() => maria.Receive(shared with { KeyId = Guid.NewGuid() }));
    }

    // ---- Sealed changes ----

    [Fact]
    public void SealedChanges_OpenForTheFamily_AndHideTheContent()
    {
        using var ivan = MemberKeys.Generate();
        var key = SpaceKey.Generate();
        var changes = Changes();

        var sealedChanges = ChangeSealing.Seal(changes, key, Family, Space, 7, ivan);

        Assert.Equal(changes, ChangeSealing.Open(sealedChanges, key, Trusted(ivan)));
        Assert.DoesNotContain("Иван"u8.ToArray(), Windows(sealedChanges.Box, 8));
    }

    [Fact]
    public void ChangedOrMovedChanges_AreRefused()
    {
        using var ivan = MemberKeys.Generate();
        var key = SpaceKey.Generate();
        var good = ChangeSealing.Seal(Changes(), key, Family, Space, 7, ivan);
        var flipped = good.Box.ToArray();
        flipped[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good with { Box = flipped }, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good with { FamilyId = Guid.NewGuid() }, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good with { SpaceId = Guid.NewGuid() }, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good with { Sequence = 8 }, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good with { Version = 2 }, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(good, SpaceKey.Generate(), Trusted(ivan)));
    }

    [Fact]
    public void ChangesFromSomeoneOutsideTheFamily_AreRefused_EvenWithTheRightKey()
    {
        using var ivan = MemberKeys.Generate();
        using var intruder = MemberKeys.Generate();
        var key = SpaceKey.Generate();

        var forged = ChangeSealing.Seal(Changes(), key, Family, Space, 7, intruder);
        var resigned = ChangeSealing.Seal(Changes(), key, Family, Space, 7, ivan) with { Signer = intruder.Public.SigningKey };

        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(forged, key, Trusted(ivan)));
        Assert.ThrowsAny<CryptographicException>(() => ChangeSealing.Open(resigned, key, Trusted(ivan, intruder)));
    }

    private static KdfParameters Fast() => new(RandomNumberGenerator.GetBytes(16), 1, 8 * 1024, 1); // tests only

    private static Func<byte[], bool> Trusted(params MemberKeys[] members) =>
        signer => members.Any(m => m.Public.SigningKey.AsSpan().SequenceEqual(signer));

    private static IEnumerable<byte[]> Windows(byte[] data, int size) =>
        Enumerable.Range(0, Math.Max(0, data.Length - size + 1)).Select(i => data[i..(i + size)]);

    private static List<ChangeEvent> Changes() =>
    [
        new("Members", "[\"0f8fad5b-d9cb-469f-a165-70867728950e\"]", "Name", "\"Иван\"", new HlcTimestamp(1_764_700_000_000, 0, "a1")),
        new("Members", "[\"0f8fad5b-d9cb-469f-a165-70867728950e\"]", ChangeEvent.Deleted, null, new HlcTimestamp(1_764_700_000_001, 0, "a1")),
    ];
}
