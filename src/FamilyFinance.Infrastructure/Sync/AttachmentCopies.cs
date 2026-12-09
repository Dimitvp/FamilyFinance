using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Where the shared copy of an attached file is on the relay and the key that opens it. The row syncs like any other,
/// so only the devices that may read the transaction (the family, or the owner for "само моя") learn the key; the relay
/// keeps only sealed parts under a random id (sync-design.md: each file with its own random key, wrapped in its event).
/// </summary>
public sealed class AttachmentCopy
{
    /// <summary>The attachment's key, as the transaction or receipt names it.</summary>
    public required string Key { get; init; }

    public Guid FileId { get; init; }

    public required byte[] FileKey { get; init; }

    public int Parts { get; init; }

    public long Length { get; init; }

    /// <summary>No longer used: whichever device sees it first removes the parts from the relay, then the row.</summary>
    public bool Removed { get; set; }
}

internal sealed class AttachmentCopyConfiguration : IEntityTypeConfiguration<AttachmentCopy>
{
    public void Configure(EntityTypeBuilder<AttachmentCopy> builder)
    {
        builder.ToTable("AttachmentCopies");
        builder.HasKey(c => c.Key);
        builder.Property(c => c.Key).HasMaxLength(200).ValueGeneratedNever();
    }
}

/// <summary>What one pass of sharing did.</summary>
/// <param name="Left">Files still to share: the pass ran out of time, or the server is full or not ready.</param>
public sealed record ShareReport(int Uploaded, int Left, int Removed, bool ServerFull = false);

/// <summary>
/// Shares this device's attached files through the relay and brings those of the other devices on demand. Every file
/// is split into parts of <see cref="FilePart.PlainBytes"/>, each sealed with the file's own random key; the part's
/// number and count are in the seal, so parts cannot be swapped, dropped or moved to another file.
/// </summary>
public sealed class AttachmentCopies(FinanceDbContext db, IAttachmentStore store, SyncConnection? connection, RelayHttp? relay, TimeProvider time) : IAttachmentCopies
{
    private RelayClient? Client => connection?.Identity is { } identity && relay is not null
        ? new RelayClient(relay.Client, identity.Device, identity.FamilyId, time)
        : null;

    public bool IsAvailable => Client is not null;

    public async Task<IReadOnlySet<string>> FetchAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var here = keys.Where(store.Exists).ToHashSet(StringComparer.Ordinal);
        var wanted = keys.Except(here).ToList();
        if (wanted.Count == 0 || Client is not { } client)
        {
            return here;
        }

        var copies = await db.Set<AttachmentCopy>().AsNoTracking().Where(c => wanted.Contains(c.Key) && !c.Removed).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var copy in copies)
        {
            using var content = new MemoryStream();
            try
            {
                for (var part = 0; part < copy.Parts; part++)
                {
                    var box = await client.GetFilePartAsync(copy.FileId, part, cancellationToken).ConfigureAwait(false);
                    content.Write(SecretBox.Open(copy.FileKey, box, Seal(copy.FileId, part, copy.Parts)));
                }
            }
            catch (RelayException ex) when (ex.Status == HttpStatusCode.NotFound)
            {
                continue; // not all of it reached the server (yet)
            }
            catch (CryptographicException)
            {
                continue; // damaged on the way or not the family's: never written as the photo
            }

            content.Position = 0;
            await store.SaveAsync(copy.Key, content, cancellationToken).ConfigureAwait(false);
            here.Add(copy.Key);
        }

        return here;
    }

    public async Task<IReadOnlySet<string>> SharedAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var wanted = keys.ToList();
        return (await db.Set<AttachmentCopy>().AsNoTracking().Where(c => wanted.Contains(c.Key) && !c.Removed).Select(c => c.Key).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);
    }

    public async Task ForgetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var wanted = keys.ToList();
        foreach (var copy in await db.Set<AttachmentCopy>().Where(c => wanted.Contains(c.Key)).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            copy.Removed = true;
        }
    }

    /// <summary>
    /// Puts on the relay the files this device has and no device has shared yet, and removes the parts of the ones no
    /// longer used, until <paramref name="budget"/> runs out (the rest goes with the next sync).
    /// </summary>
    public async Task<ShareReport> ShareAsync(TimeSpan budget, CancellationToken cancellationToken)
    {
        if (Client is not { } client)
        {
            return new ShareReport(0, 0, 0);
        }

        var clock = Stopwatch.StartNew();
        var removed = 0;
        foreach (var copy in await db.Set<AttachmentCopy>().Where(c => c.Removed).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            await client.DeleteFileAsync(copy.FileId, cancellationToken).ConfigureAwait(false);
            db.Remove(copy);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            removed++;
        }

        var shared = (await db.Set<AttachmentCopy>().AsNoTracking().Select(c => c.Key).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var waiting = (await UsedKeysAsync(cancellationToken).ConfigureAwait(false)).Where(k => !shared.Contains(k) && store.Exists(k)).Order(StringComparer.Ordinal).ToList();
        var uploaded = 0;
        foreach (var key in waiting)
        {
            if (clock.Elapsed > budget)
            {
                break;
            }

            byte[] content;
            try
            {
                content = await File.ReadAllBytesAsync(store.PathOf(key)!, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // tried again next time
            }

            try
            {
                db.Add(await UploadAsync(client, key, content, cancellationToken).ConfigureAwait(false));
            }
            catch (RelayException ex) when (ex.Status == HttpStatusCode.InsufficientStorage)
            {
                return new ShareReport(uploaded, waiting.Count - uploaded, removed, ServerFull: true);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false); // the row goes to the others with the next sync
            uploaded++;
        }

        return new ShareReport(uploaded, waiting.Count - uploaded, removed);
    }

    private static async Task<AttachmentCopy> UploadAsync(RelayClient client, string key, byte[] content, CancellationToken cancellationToken)
    {
        var fileId = Guid.NewGuid();
        var fileKey = RandomNumberGenerator.GetBytes(SecretBox.KeySize);
        var parts = Math.Max(1, (content.Length + FilePart.PlainBytes - 1) / FilePart.PlainBytes);
        for (var part = 0; part < parts; part++)
        {
            var start = part * FilePart.PlainBytes;
            var piece = content.AsSpan(start, Math.Min(FilePart.PlainBytes, content.Length - start));
            await client.PutFilePartAsync(fileId, part, SecretBox.Seal(fileKey, piece, Seal(fileId, part, parts)), cancellationToken).ConfigureAwait(false);
        }

        return new AttachmentCopy { Key = key, FileId = fileId, FileKey = fileKey, Parts = parts, Length = content.Length };
    }

    /// <summary>Every file a transaction or a receipt names.</summary>
    private async Task<IReadOnlyList<string>> UsedKeysAsync(CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<string>(
                "SELECT j.value AS Value FROM Transactions t, json_each(t.Attachments) j UNION SELECT j.value FROM Receipts r, json_each(r.Images) j")
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>What a part is sealed with besides the key: which file, which part, out of how many.</summary>
    private static byte[] Seal(Guid fileId, int part, int parts)
    {
        var data = new byte[8 + 16 + 8];
        "ffile1\0\0"u8.CopyTo(data);
        fileId.TryWriteBytes(data.AsSpan(8));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(24), part);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(28), parts);
        return data;
    }
}
