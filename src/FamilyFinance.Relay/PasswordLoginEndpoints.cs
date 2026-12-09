using System.Security.Cryptography;
using System.Text;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Security;
using OtpNet;

namespace FamilyFinance.Relay;

/// <summary>
/// Password login for a new device (sync-design.md, т. 6): SRP-6a plus a code from an authenticator app. The relay
/// never sees the password; a login without a confirmed authenticator does not work; five wrong tries lock the login
/// for <see cref="LockFor"/>. Unknown, locked and not-yet-ready logins answer exactly like real ones and then fail, so
/// the answers do not tell which usernames exist.
/// </summary>
public static class PasswordLoginEndpoints
{
    public const string RateLimitPolicy = "login";
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(2);
    private const string Issuer = "FamilyFinance";

    public static void MapPasswordLogin(this IEndpointRouteBuilder app, RouteGroupBuilder signedGroup)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(signedGroup);

        signedGroup.MapPut("/families/{familyId:guid}/logins", async (Guid familyId, LoginSetupRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!TryRead(body, out var salt, out var verifier, out var bundle, out var username))
            {
                return Results.BadRequest("Malformed login.");
            }

            var login = await db.Logins.FirstOrDefaultAsync(l => l.Username == username, ct).ConfigureAwait(false);
            if (login is not null && login.FamilyId != familyId)
            {
                return Results.Conflict("This username is taken.");
            }

            if (login is null)
            {
                login = new LoginRecord { Id = Guid.NewGuid(), FamilyId = familyId, Username = username, KdfSalt = [], SrpSalt = [], Verifier = [], KeyBundle = [] };
                db.Logins.Add(login);
            }

            // A new password: new verifier and wrapped keys; the authenticator stays.
            (login.KdfSalt, login.KdfPasses, login.KdfMemoryKiB, login.KdfParallelism) = (body.Kdf.Salt, body.Kdf.Passes, body.Kdf.MemoryKiB, body.Kdf.Parallelism);
            (login.SrpSalt, login.Verifier, login.KeyBundle) = (salt, verifier, bundle);
            (login.FailedAttempts, login.LockedUntil, login.UpdatedAt) = (0, null, time.GetUtcNow());
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        // A removed member's login goes with them, so the password cannot bring a new device in.
        // The username is base64url (UTF-8) in the path.
        signedGroup.MapDelete("/families/{familyId:guid}/logins/{username}", async (Guid familyId, string username, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!System.Buffers.Text.Base64Url.IsValid(username))
            {
                return Results.BadRequest("Not a base64url username.");
            }

            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var normalized = Srp.NormalizeUsername(Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(username)));
            await db.Logins.Where(l => l.FamilyId == familyId && l.Username == normalized).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        signedGroup.MapPost("/families/{familyId:guid}/logins/totp", async (Guid familyId, TotpSetupRequest body, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            var login = await FamilyLoginAsync(db, familyId, body.Username, http, ct).ConfigureAwait(false);
            if (login is null)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            login.PendingTotpSecret = KeyGeneration.GenerateRandomKey(20);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            var secret = Base32Encoding.ToString(login.PendingTotpSecret);
            var uri = $"otpauth://totp/{Uri.EscapeDataString($"{Issuer}:{login.Username}")}?secret={secret}&issuer={Issuer}&algorithm=SHA1&digits=6&period=30";
            return Results.Ok(new TotpSetupResponse(secret, uri));
        });

        signedGroup.MapPost("/families/{familyId:guid}/logins/totp/confirm", async (Guid familyId, TotpConfirmRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var login = await FamilyLoginAsync(db, familyId, body.Username, http, ct).ConfigureAwait(false);
            if (login is null)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (login.PendingTotpSecret is null || CodeStep(login.PendingTotpSecret, body.Code, time) is not { } step)
            {
                return Results.BadRequest("Wrong code.");
            }

            (login.TotpSecret, login.PendingTotpSecret, login.LastTotpStep) = (login.PendingTotpSecret, null, step);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        app.MapPost("/v1/login/start", async (LoginStartRequest body, RelayDbContext db, LoginSessions sessions, TimeProvider time, CancellationToken ct) =>
        {
            var username = Srp.NormalizeUsername(body.Username);
            var login = await db.Logins.AsNoTracking().FirstOrDefaultAsync(l => l.Username == username, ct).ConfigureAwait(false);
            var ready = login is { TotpSecret: not null } && !(login.LockedUntil > time.GetUtcNow());
            var (kdf, salt, verifier) = ready
                ? (new KdfParameters(login!.KdfSalt, login.KdfPasses, login.KdfMemoryKiB, login.KdfParallelism), login.SrpSalt, new Org.BouncyCastle.Math.BigInteger(1, login.Verifier))
                : sessions.Fake(username);

            var server = new Srp6Server();
            server.Init(Srp.Group, verifier, new Sha256Digest(), new SecureRandom());
            var b = server.GenerateServerCredentials();
            var session = sessions.Start(ready ? login!.Id : null, server, SessionLifetime);
            return Results.Ok(new LoginStartResponse(session, kdf, Convert.ToBase64String(salt), Srp.ToText(b)));
        }).RequireRateLimiting(RateLimitPolicy);

        signedGroup.MapPost("/login/finish", async (LoginFinishRequest body, HttpContext http, RelayDbContext db, LoginSessions sessions, TimeProvider time, CancellationToken ct) =>
        {
            var refused = Results.Problem("Wrong username, password, recovery secret or code.", statusCode: StatusCodes.Status401Unauthorized);
            if (sessions.Take(body.Session) is not { LoginId: { } loginId } session)
            {
                return refused; // unknown or expired session, or one for a login that does not exist or cannot be used
            }

            var login = await db.Logins.FirstAsync(l => l.Id == loginId, ct).ConfigureAwait(false);
            var now = time.GetUtcNow();
            if (login.LockedUntil > now || login.TotpSecret is null)
            {
                return refused;
            }

            Org.BouncyCastle.Math.BigInteger m2;
            try
            {
                session.Server.CalculateSecret(Srp.FromText(body.A));
                if (!session.Server.VerifyClientEvidenceMessage(Srp.FromText(body.M1)) || CodeStep(login.TotpSecret, body.Code, time) is not { } step || step <= login.LastTotpStep)
                {
                    await FailAsync(db, login, now, ct).ConfigureAwait(false);
                    return refused;
                }

                m2 = session.Server.CalculateServerEvidenceMessage();
                login.LastTotpStep = step;
            }
            catch (Exception ex) when (ex is CryptoException or FormatException)
            {
                await FailAsync(db, login, now, ct).ConfigureAwait(false);
                return refused;
            }

            (login.FailedAttempts, login.LockedUntil) = (0, null);
            await RelayEndpoints.AllowKeyAsync(db, login.FamilyId, RelayEndpoints.Signer(http), KeyKind.Device, now, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.Ok(new LoginFinishResponse(login.FamilyId, Srp.ToText(m2), Convert.ToBase64String(login.KeyBundle)));
        }).RequireRateLimiting(RateLimitPolicy);
    }

    private static async Task FailAsync(RelayDbContext db, LoginRecord login, DateTimeOffset now, CancellationToken ct)
    {
        if (++login.FailedAttempts >= MaxFailedAttempts)
        {
            (login.FailedAttempts, login.LockedUntil) = (0, now + LockFor);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The time step of the code when it is right (one step of clock drift either way), else null.</summary>
    private static long? CodeStep(byte[] secret, string code, TimeProvider time) =>
        new Totp(secret).VerifyTotp(time.GetUtcNow().UtcDateTime, code?.Trim() ?? string.Empty, out var step, VerificationWindow.RfcSpecifiedNetworkDelay) ? step : null;

    private static async Task<LoginRecord?> FamilyLoginAsync(RelayDbContext db, Guid familyId, string username, HttpContext http, CancellationToken ct)
    {
        if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
        {
            return null;
        }

        var normalized = Srp.NormalizeUsername(username);
        return await db.Logins.FirstOrDefaultAsync(l => l.Username == normalized && l.FamilyId == familyId, ct).ConfigureAwait(false);
    }

    private static bool TryRead(LoginSetupRequest body, out byte[] salt, out byte[] verifier, out byte[] bundle, out string username)
    {
        (salt, verifier, bundle, username) = ([], [], [], string.Empty);
        try
        {
            username = Srp.NormalizeUsername(body.Username);
            (salt, verifier, bundle) = (Convert.FromBase64String(body.SrpSalt), Convert.FromBase64String(body.Verifier), Convert.FromBase64String(body.KeyBundle));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return false;
        }

        return username.Length <= 256 && salt.Length >= 16 && verifier.Length > 0 && bundle.Length > 0
            && body.Kdf is { Salt.Length: KdfParameters.SaltSize, Passes: >= 1, MemoryKiB: >= 19 * 1024, Parallelism: >= 1 };
    }
}

/// <param name="LoginId">Null for a session that is bound to fail (unknown, locked or not-ready login).</param>
public sealed record LoginSession(Guid? LoginId, Srp6Server Server);

/// <summary>Logins in progress, kept in memory for a short time and usable once.</summary>
public sealed class LoginSessions(IMemoryCache cache)
{
    /// <summary>Changes on every restart; it only has to make made-up answers look the same within a run.</summary>
    private readonly byte[] _fakeSecret = RandomNumberGenerator.GetBytes(32);

    public Guid Start(Guid? loginId, Srp6Server server, TimeSpan lifetime)
    {
        var id = Guid.NewGuid();
        cache.Set(Key(id), new LoginSession(loginId, server), lifetime);
        return id;
    }

    public LoginSession? Take(Guid session)
    {
        var found = cache.Get<LoginSession>(Key(session));
        cache.Remove(Key(session));
        return found;
    }

    /// <summary>Settings and salts that look real and stay the same for the same name, for names that cannot log in.</summary>
    public (KdfParameters Kdf, byte[] SrpSalt, Org.BouncyCastle.Math.BigInteger Verifier) Fake(string username)
    {
        byte[] Derive(string purpose, int size) => HMACSHA256.HashData(_fakeSecret, Encoding.UTF8.GetBytes(purpose + ":" + username))[..size];
        var defaults = KdfParameters.NewDefault();
        var verifier = Srp.Group.G.ModPow(new Org.BouncyCastle.Math.BigInteger(1, Derive("x", 32)), Srp.Group.N);
        return (defaults with { Salt = Derive("kdf", KdfParameters.SaltSize) }, Derive("srp", Srp.SaltSize), verifier);
    }

    private static string Key(Guid session) => "login:" + session.ToString("N");
}
