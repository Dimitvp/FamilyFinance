using System.Security.Cryptography;
using System.Text;
using FamilyFinance.Infrastructure.Crypto;

namespace FamilyFinance.Infrastructure.Relay;

/// <summary>Made by a member's device; the code itself never reaches the relay, only its hash.</summary>
public sealed record CreateInvitationRequest(string TokenHash, PublicIdentity Inviter);

public sealed record CreateInvitationResponse(Guid InvitationId);

/// <summary>Sent by the invited person's new device, signed with that device's key.</summary>
public sealed record JoinInvitationRequest(string Token, PublicIdentity Member);

public sealed record JoinInvitationResponse(Guid InvitationId, Guid FamilyId, PublicIdentity Inviter);

public sealed record PendingInvitation(Guid InvitationId, PublicIdentity Invitee);

public sealed record AcceptInvitationRequest(MemberCertificate Certificate, InviteAcceptance Acceptance);

/// <param name="Acceptance">Null until the inviter has accepted.</param>
public sealed record InvitationStatus(bool Accepted, InviteAcceptance? Acceptance);

/// <summary>"<paramref name="SubjectSigningKey"/> is a member of the family", signed by a member (<paramref name="Issuer"/>).</summary>
public sealed record MemberCertificate(byte[] Issuer, byte[] SubjectSigningKey, byte[] SubjectAgreementKey, byte[] Signature)
{
    public static MemberCertificate Issue(Guid familyId, MemberKeys issuer, PublicIdentity subject)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(subject);
        return new MemberCertificate(issuer.Public.SigningKey, subject.SigningKey, subject.AgreementKey, issuer.Sign(Body(familyId, subject.SigningKey, subject.AgreementKey)));
    }

    public PublicIdentity Subject => new(SubjectSigningKey, SubjectAgreementKey);

    public bool IsValidFor(Guid familyId) => MemberKeys.Verify(Issuer, Body(familyId, SubjectSigningKey, SubjectAgreementKey), Signature);

    private static byte[] Body(Guid familyId, byte[] signing, byte[] agreement) =>
        Encoding.UTF8.GetBytes($"ffcert1\n{familyId:N}\n{Convert.ToBase64String(signing)}\n{Convert.ToBase64String(agreement)}");
}

/// <summary>The family's keys for the new member, sealed to their key and signed by the inviter, so the relay can neither read nor swap them.</summary>
public sealed record InviteAcceptance(Guid FamilyId, Guid InvitationId, IReadOnlyList<SharedKey> Shares, byte[] Signature)
{
    public static InviteAcceptance Create(Guid familyId, Guid invitationId, MemberKeys inviter, PublicIdentity invitee, IReadOnlyList<SpaceKey> spaces)
    {
        ArgumentNullException.ThrowIfNull(inviter);
        ArgumentNullException.ThrowIfNull(spaces);
        var shares = spaces.Select(s => MemberKeys.Share(s, invitee)).ToList();
        return new InviteAcceptance(familyId, invitationId, shares, inviter.Sign(Body(familyId, invitationId, invitee, shares)));
    }

    public bool IsSignedBy(PublicIdentity inviter, PublicIdentity invitee) =>
        MemberKeys.Verify(inviter.SigningKey, Body(FamilyId, InvitationId, invitee, Shares), Signature);

    private static byte[] Body(Guid familyId, Guid invitationId, PublicIdentity invitee, IReadOnlyList<SharedKey> shares)
    {
        var text = new StringBuilder($"ffaccept1\n{familyId:N}\n{invitationId:N}\n{Convert.ToBase64String(invitee.SigningKey)}\n");
        foreach (var share in shares)
        {
            text.Append(CultureInvariant($"{share.KeyId:N}|{Convert.ToBase64String(share.EphemeralPublicKey)}|{Convert.ToBase64String(share.Box)}\n"));
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);
}

/// <summary>
/// The invitation code the inviter reads out or sends (<c>FFP1-…</c>), and the safety code both people compare in
/// person: it is made from both members' keys, so a relay that swapped a key would show a different code.
/// </summary>
public static class InviteCodes
{
    public const int TokenSize = 20;
    private const string Prefix = "FFP1"; // П for покана; an I would read as 1

    public static (string Code, byte[] Token) NewInvitation()
    {
        var token = RandomNumberGenerator.GetBytes(TokenSize);
        return (KitText.Encode(Prefix, token), token);
    }

    /// <exception cref="FormatException">Not an invitation code.</exception>
    public static byte[] ParseInvitation(string code) => KitText.Decode(code, Prefix, TokenSize, "invitation code");

    /// <summary>Whether <see cref="ParseInvitation"/> would read <paramref name="code"/>.</summary>
    public static bool IsInvitation(string code) => KitText.IsValid(code, Prefix, TokenSize);

    public static string TokenHash(byte[] token) => Convert.ToBase64String(SHA256.HashData(token));

    /// <summary>Twelve digits in three groups; the same on both screens whatever the order of the keys.</summary>
    public static string SafetyCode(PublicIdentity one, PublicIdentity other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        var (first, second) = one.SigningKey.AsSpan().SequenceCompareTo(other.SigningKey) <= 0 ? (one, other) : (other, one);
        var hash = SHA256.HashData([.. "ffsafety1"u8, .. first.SigningKey, .. first.AgreementKey, .. second.SigningKey, .. second.AgreementKey]);
        var number = BitConverter.ToUInt64(hash, 0) % 1_000_000_000_000UL;
        var digits = number.ToString("D12", System.Globalization.CultureInfo.InvariantCulture);
        return $"{digits[..4]} {digits[4..8]} {digits[8..]}";
    }

    /// <summary>The members to trust: <paramref name="self"/>, and anyone a trusted member vouched for, in this family.</summary>
    public static IReadOnlyList<PublicIdentity> TrustedMembers(Guid familyId, PublicIdentity self, IEnumerable<MemberCertificate> certificates)
    {
        ArgumentNullException.ThrowIfNull(self);
        var valid = certificates.Where(c => c.IsValidFor(familyId)).ToList();
        var trusted = new List<PublicIdentity> { self };
        for (var i = 0; i < trusted.Count; i++)
        {
            foreach (var certificate in valid.Where(c => c.Issuer.AsSpan().SequenceEqual(trusted[i].SigningKey)))
            {
                if (!trusted.Any(t => t.SigningKey.AsSpan().SequenceEqual(certificate.SubjectSigningKey)))
                {
                    trusted.Add(certificate.Subject);
                }
            }
        }

        return trusted;
    }
}
