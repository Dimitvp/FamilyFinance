using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay;

/// <summary>
/// The relay (sync-design.md, stage 5): a family's stream of sealed batches, readable and writable only by the
/// family's devices. It checks who signed each request and that each batch is intact, and keeps the batches in order;
/// it holds no key and never sees the data.
/// </summary>
public static class RelayEndpoints
{
    public const int MaxBodyBytes = 1024 * 1024;
    public const int PageSize = 200;

    /// <summary>Keeps request bodies readable twice: once to check the signature, once to bind them.</summary>
    public static IApplicationBuilder UseRequestBuffering(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Request.EnableBuffering(MaxBodyBytes);
            await next(context).ConfigureAwait(false);
        });

    public static void MapRelay(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var v1 = app.MapGroup("/v1").AddEndpointFilter<SignedRequestFilter>();
        app.MapPasswordLogin(v1);
        v1.MapInvitations();
        app.MapNotifications(v1);
        v1.MapFiles();

        v1.MapPost("/families", async (CreateFamilyRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (await db.Families.AnyAsync(f => f.Id == body.FamilyId, ct).ConfigureAwait(false))
            {
                return await IsActiveDeviceAsync(db, body.FamilyId, Signer(http), ct).ConfigureAwait(false)
                    ? Results.NoContent()
                    : Results.Conflict("This family already exists.");
            }

            var now = time.GetUtcNow();
            db.Families.Add(new FamilyRecord { Id = body.FamilyId, CreatedAt = now });
            db.Devices.Add(new DeviceRecord { FamilyId = body.FamilyId, PublicKey = Signer(http), AddedAt = now });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.Created($"/v1/families/{body.FamilyId}", null);
        });

        // Everything of the family goes: devices, batches, logins, invitations, certificates (cascade).
        v1.MapDelete("/families/{familyId:guid}", async (Guid familyId, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await IsActiveDeviceAsync(db, familyId, Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            await db.Families.Where(f => f.Id == familyId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        v1.MapPost("/families/{familyId:guid}/devices", async (Guid familyId, AddDeviceRequest body, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!await IsActiveDeviceAsync(db, familyId, Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!IsPublicKey(body.PublicKey))
            {
                return Results.BadRequest("Not an Ed25519 public key.");
            }

            await AllowKeyAsync(db, familyId, body.PublicKey, body.IsMember ? KeyKind.Member : KeyKind.Device, time.GetUtcNow(), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        // The key is in the path, so it is base64url there (no '/', '+' or '=').
        v1.MapDelete("/families/{familyId:guid}/devices/{key}", async (Guid familyId, string key, HttpContext http, RelayDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            if (!System.Buffers.Text.Base64Url.IsValid(key))
            {
                return Results.BadRequest("Not a base64url key.");
            }

            var publicKey = Convert.ToBase64String(System.Buffers.Text.Base64Url.DecodeFromChars(key));
            if (!await IsActiveDeviceAsync(db, familyId, Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var device = await db.Devices.FirstOrDefaultAsync(d => d.FamilyId == familyId && d.PublicKey == publicKey, ct).ConfigureAwait(false);
            if (device is { RevokedAt: null })
            {
                device.RevokedAt = time.GetUtcNow();
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            return Results.NoContent();
        });

        v1.MapPost("/families/{familyId:guid}/changes", async (Guid familyId, RelayBatch body, HttpContext http, RelayDbContext db, TimeProvider time, IHubContext<RelayHub> hub, CancellationToken ct) =>
        {
            // A device sends; the batch is signed by its author, the member. Both keys must be the family's.
            var signer = body.Signer;
            if (!await IsActiveDeviceAsync(db, familyId, Signer(http), ct).ConfigureAwait(false) || !await IsActiveAsync(db, familyId, signer, ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            SealedChanges sealedChanges;
            try
            {
                sealedChanges = body.ToSealed();
            }
            catch (FormatException)
            {
                return Results.BadRequest("Malformed batch.");
            }

            if (body.FamilyId != familyId || !ChangeSealing.HasValidSignature(sealedChanges))
            {
                return Results.BadRequest("The batch is not intact or not for this family.");
            }

            var same = await db.Batches.AsNoTracking()
                .FirstOrDefaultAsync(b => b.FamilyId == familyId && b.Signer == signer && b.Sequence == body.Sequence, ct).ConfigureAwait(false);
            if (same is not null)
            {
                return same.Box.AsSpan().SequenceEqual(sealedChanges.Box)
                    ? Results.Ok(body with { Position = same.Position }) // sent again: nothing changes
                    : Results.Conflict("This number was already used for another batch.");
            }

            var record = new BatchRecord
            {
                FamilyId = familyId,
                SpaceId = body.SpaceId,
                KeyId = body.KeyId,
                Version = body.Version,
                Sequence = body.Sequence,
                Signer = signer,
                Box = sealedChanges.Box,
                Signature = sealedChanges.Signature,
                ReceivedAt = time.GetUtcNow(),
            };
            db.Batches.Add(record);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await hub.Clients.Group(RelayHub.Group(familyId)).SendAsync(RelayHub.Changed, record.Position, Signer(http), ct).ConfigureAwait(false); // the sender, so it can ignore its own
            return Results.Ok(body with { Position = record.Position });
        });

        v1.MapGet("/families/{familyId:guid}/changes", async (Guid familyId, long? after, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await IsActiveDeviceAsync(db, familyId, Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var from = after ?? 0L;
            var page = await db.Batches.AsNoTracking()
                .Where(b => b.FamilyId == familyId && b.Position > from)
                .OrderBy(b => b.Position)
                .Take(PageSize)
                .ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(new BatchPage(
                [.. page.Select(b => new RelayBatch(b.Version, b.FamilyId, b.SpaceId, b.KeyId, b.Sequence, b.Signer, Convert.ToBase64String(b.Box), Convert.ToBase64String(b.Signature), b.Position))],
                page.Count == 0 ? from : page[^1].Position));
        });
    }

    /// <summary>Adds the key to the family, or gives a revoked key its access back. Saved by the caller.</summary>
    internal static async Task AllowKeyAsync(RelayDbContext db, Guid familyId, string publicKey, KeyKind kind, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Devices.FirstOrDefaultAsync(d => d.FamilyId == familyId && d.PublicKey == publicKey, ct).ConfigureAwait(false);
        if (existing is null)
        {
            db.Devices.Add(new DeviceRecord { FamilyId = familyId, PublicKey = publicKey, Kind = kind, AddedAt = now });
        }
        else
        {
            (existing.RevokedAt, existing.Kind) = (null, kind);
        }
    }

    internal static string Signer(HttpContext http) => (string)http.Items[SignedRequestFilter.SignerItem]!;

    /// <summary>Any key of the family that is not revoked: a device, or a member who signs batches and certificates.</summary>
    internal static Task<bool> IsActiveAsync(RelayDbContext db, Guid familyId, string key, CancellationToken ct) =>
        db.Devices.AnyAsync(d => d.FamilyId == familyId && d.PublicKey == key && d.RevokedAt == null, ct);

    /// <summary>Who may send a request: a device of the family, never a member's key (see <see cref="DeviceRecord.Kind"/>).</summary>
    internal static Task<bool> IsActiveDeviceAsync(RelayDbContext db, Guid familyId, string key, CancellationToken ct) =>
        db.Devices.AnyAsync(d => d.FamilyId == familyId && d.PublicKey == key && d.RevokedAt == null && d.Kind == KeyKind.Device, ct);

    private static bool IsPublicKey(string text)
    {
        try
        {
            return Convert.FromBase64String(text).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>Refuses any request that is not signed by an Ed25519 key, fresh and intact (see <see cref="RequestSigning"/>).</summary>
public sealed class SignedRequestFilter(TimeProvider time) : IEndpointFilter
{
    public const string SignerItem = "ff-signer";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var request = http.Request;
        var body = await ReadBodyAsync(request).ConfigureAwait(false);
        if (body is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var signer = RequestSigning.Verify(
            request.Headers[RequestSigning.KeyHeader], request.Headers[RequestSigning.TimeHeader], request.Headers[RequestSigning.SignatureHeader],
            request.Method, RawTarget(http), body, time.GetUtcNow());
        if (signer is null)
        {
            return Results.Unauthorized();
        }

        http.Items[SignerItem] = signer;
        return await next(context).ConfigureAwait(false);
    }

    /// <summary>The path and query exactly as sent (still escaped), which is what the client signed.</summary>
    private static string RawTarget(HttpContext http) =>
        http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget is { Length: > 0 } raw
            ? raw
            : http.Request.Path + http.Request.QueryString;

    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request)
    {
        request.Body.Position = 0;
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer).ConfigureAwait(false);
        request.Body.Position = 0;
        return buffer.Length > RelayEndpoints.MaxBodyBytes ? null : buffer.ToArray();
    }
}
