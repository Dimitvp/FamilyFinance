using System.Text.Json;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay;

/// <summary>
/// Inviting a member (sync-design.md, т. 3): the relay matches the code's hash, passes public keys both ways and
/// stores the inviter's signed acceptance. Both people compare a safety code in person, so a relay that swapped a key
/// would be caught; the relay never sees the family's keys.
/// </summary>
public static class InvitationEndpoints
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public static void MapInvitations(this RouteGroupBuilder signedGroup)
    {
        ArgumentNullException.ThrowIfNull(signedGroup);

        signedGroup.MapPost("/families/{familyId:guid}/invitations", async (Guid familyId, CreateInvitationRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (body.TokenHash is not { Length: 44 } || !IsIdentity(body.Inviter))
            {
                return Results.BadRequest("Malformed invitation.");
            }

            var invitation = new InvitationRecord
            {
                Id = Guid.NewGuid(),
                FamilyId = familyId,
                TokenHash = body.TokenHash,
                InviterSigningKey = body.Inviter.SigningKey,
                InviterAgreementKey = body.Inviter.AgreementKey,
                ExpiresAt = time.GetUtcNow() + Lifetime,
            };
            db.Invitations.Add(invitation);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.Ok(new CreateInvitationResponse(invitation.Id));
        });

        signedGroup.MapGet("/families/{familyId:guid}/invitations", async (Guid familyId, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var now = time.GetUtcNow();
            var answered = (await db.Invitations.AsNoTracking()
                    .Where(i => i.FamilyId == familyId && i.InviteeSigningKey != null && i.Acceptance == null)
                    .ToListAsync(ct).ConfigureAwait(false))
                .Where(i => i.ExpiresAt > now)
                .Select(i => new PendingInvitation(i.Id, new PublicIdentity(i.InviteeSigningKey!, i.InviteeAgreementKey!)))
                .ToList();
            return Results.Ok(answered);
        });

        signedGroup.MapPost("/families/{familyId:guid}/invitations/{invitationId:guid}/accept", async (Guid familyId, Guid invitationId, AcceptInvitationRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var invitation = await db.Invitations.FirstOrDefaultAsync(i => i.Id == invitationId && i.FamilyId == familyId, ct).ConfigureAwait(false);
            var now = time.GetUtcNow();
            if (invitation is not { InviteeSigningKey: not null, Acceptance: null } || invitation.ExpiresAt <= now)
            {
                return Results.NotFound();
            }

            var certificate = body.Certificate;
            if (!certificate.IsValidFor(familyId) || !certificate.SubjectSigningKey.AsSpan().SequenceEqual(invitation.InviteeSigningKey)
                || !await RelayEndpoints.IsActiveAsync(db, familyId, Convert.ToBase64String(certificate.Issuer), ct).ConfigureAwait(false))
            {
                return Results.BadRequest("The certificate does not match.");
            }

            invitation.Acceptance = JsonSerializer.Serialize(body.Acceptance);
            db.Certificates.Add(Record(familyId, certificate));
            await RelayEndpoints.AllowKeyAsync(db, familyId, Convert.ToBase64String(invitation.InviteeSigningKey), KeyKind.Member, now, ct).ConfigureAwait(false);
            await RelayEndpoints.AllowKeyAsync(db, familyId, invitation.InviteeDevice!, KeyKind.Device, now, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        signedGroup.MapPost("/invitations/join", async (JoinInvitationRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            byte[] token;
            try
            {
                token = Convert.FromBase64String(body.Token);
            }
            catch (FormatException)
            {
                return Results.BadRequest("Malformed code.");
            }

            var hash = InviteCodes.TokenHash(token);
            var invitation = await db.Invitations.FirstOrDefaultAsync(i => i.TokenHash == hash, ct).ConfigureAwait(false);
            if (invitation is null || invitation.ExpiresAt <= time.GetUtcNow() || invitation.InviteeSigningKey is not null || !IsIdentity(body.Member))
            {
                return Results.NotFound(); // unknown, expired or used: the same answer
            }

            (invitation.InviteeSigningKey, invitation.InviteeAgreementKey, invitation.InviteeDevice) = (body.Member.SigningKey, body.Member.AgreementKey, RelayEndpoints.Signer(http));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.Ok(new JoinInvitationResponse(invitation.Id, invitation.FamilyId, new PublicIdentity(invitation.InviterSigningKey, invitation.InviterAgreementKey)));
        }).RequireRateLimiting(PasswordLoginEndpoints.RateLimitPolicy);

        signedGroup.MapGet("/invitations/{invitationId:guid}", async (Guid invitationId, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            var invitation = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invitationId, ct).ConfigureAwait(false);
            if (invitation is null || invitation.InviteeDevice != RelayEndpoints.Signer(http))
            {
                return Results.NotFound();
            }

            var acceptance = invitation.Acceptance is null ? null : JsonSerializer.Deserialize<InviteAcceptance>(invitation.Acceptance);
            return Results.Ok(new InvitationStatus(acceptance is not null, acceptance));
        });

        signedGroup.MapPost("/families/{familyId:guid}/certificates", async (Guid familyId, MemberCertificate body, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!body.IsValidFor(familyId) || !await RelayEndpoints.IsActiveAsync(db, familyId, Convert.ToBase64String(body.Issuer), ct).ConfigureAwait(false))
            {
                return Results.BadRequest("Not a valid certificate from a member of this family.");
            }

            db.Certificates.Add(Record(familyId, body));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        signedGroup.MapGet("/families/{familyId:guid}/certificates", async (Guid familyId, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var certificates = await db.Certificates.AsNoTracking().Where(c => c.FamilyId == familyId).OrderBy(c => c.Id)
                .Select(c => new MemberCertificate(c.Issuer, c.SubjectSigningKey, c.SubjectAgreementKey, c.Signature))
                .ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(certificates);
        });
    }

    private static CertificateRecord Record(Guid familyId, MemberCertificate certificate) => new()
    {
        FamilyId = familyId,
        Issuer = certificate.Issuer,
        SubjectSigningKey = certificate.SubjectSigningKey,
        SubjectAgreementKey = certificate.SubjectAgreementKey,
        Signature = certificate.Signature,
    };

    private static bool IsIdentity(PublicIdentity? identity) => identity is { SigningKey.Length: 32, AgreementKey.Length: 32 };
}
