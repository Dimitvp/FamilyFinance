using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay;

/// <summary>
/// Attached files (receipt photos) of a family, in sealed parts. Only the family's devices may put, read or remove
/// them; the relay never has their keys. A part sent again replaces itself, so an interrupted upload simply resumes.
/// </summary>
public static class FileEndpoints
{
    /// <summary>A file of up to 2000 parts (about 1 GB): far more than a photo or a PDF needs.</summary>
    public const int MaxParts = 2000;

    /// <summary>What one family may keep here, unless <c>Relay:MaxFamilyFileMegabytes</c> says otherwise.</summary>
    public const int DefaultMaxFamilyMegabytes = 5 * 1024;

    public static void MapFiles(this RouteGroupBuilder v1)
    {
        ArgumentNullException.ThrowIfNull(v1);

        v1.MapPut("/families/{familyId:guid}/files/{fileId:guid}/{part:int}", async (Guid familyId, Guid fileId, int part, FilePart body, HttpContext http, RelayDbContext db, IConfiguration configuration, TimeProvider time, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (part is < 0 or >= MaxParts || !TryDecode(body.Box, out var box) || box.Length > FilePart.MaxBoxBytes)
            {
                return Results.BadRequest("Not a file part.");
            }

            var existing = await db.FileParts.FirstOrDefaultAsync(p => p.FamilyId == familyId && p.FileId == fileId && p.Part == part, ct).ConfigureAwait(false);
            var limit = configuration.GetValue("Relay:MaxFamilyFileMegabytes", DefaultMaxFamilyMegabytes) * 1024L * 1024L;
            var used = await db.FileParts.Where(p => p.FamilyId == familyId).SumAsync(p => (long)p.Box.Length, ct).ConfigureAwait(false);
            if (used - (existing?.Box.Length ?? 0) + box.Length > limit)
            {
                return Results.Problem("The family's space for files is full.", statusCode: StatusCodes.Status507InsufficientStorage);
            }

            if (existing is null)
            {
                db.FileParts.Add(new FilePartRecord { FamilyId = familyId, FileId = fileId, Part = part, Box = box, ReceivedAt = time.GetUtcNow() });
            }
            else
            {
                (existing.Box, existing.ReceivedAt) = (box, time.GetUtcNow());
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        v1.MapGet("/families/{familyId:guid}/files/{fileId:guid}/{part:int}", async (Guid familyId, Guid fileId, int part, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var box = await db.FileParts.AsNoTracking()
                .Where(p => p.FamilyId == familyId && p.FileId == fileId && p.Part == part)
                .Select(p => p.Box)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            return box is null ? Results.NotFound() : Results.Ok(new FilePart(Convert.ToBase64String(box)));
        });

        v1.MapDelete("/families/{familyId:guid}/files/{fileId:guid}", async (Guid familyId, Guid fileId, HttpContext http, RelayDbContext db, CancellationToken ct) =>
        {
            if (!await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            await db.FileParts.Where(p => p.FamilyId == familyId && p.FileId == fileId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return Results.NoContent();
        });
    }

    private static bool TryDecode(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            bytes = Convert.FromBase64String(text);
            return bytes.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
