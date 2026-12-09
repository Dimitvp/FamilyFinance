using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Application.Attachments;

/// <summary>A file shown on a transaction. Receipt photos come from the linked receipt and are removed with the receipt, not here.</summary>
/// <param name="Degrees">Clockwise turn the user saved for this photo.</param>
public sealed record AttachmentItem(string Key, string? Path, bool FromReceipt, int Degrees = 0)
{
    public bool IsMissing => Path is null;
}

public sealed record PhotoImportResult(int Added, int AlreadyStored, int NotOnAnyReceipt, int ReceiptPhotosStillMissing);

public sealed class AttachmentService(
    ITransactionRepository transactions,
    IReceiptRepository receipts,
    IAttachmentStore store,
    IAttachmentOrientationRepository orientations,
    IAttachmentCopies copies,
    IUnitOfWork unitOfWork)
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".bmp", ".gif" };

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));

    /// <summary>Own attachments first, then the photos of the linked receipt.</summary>
    public async Task<IReadOnlyList<AttachmentItem>> ListAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var transaction = await transactions.GetAsync(transactionId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", transactionId);
        var items = transaction.Attachments.Select(k => new AttachmentItem(k, store.PathOf(k), FromReceipt: false)).ToList();
        if (transaction.ReceiptId is { } receiptId && await receipts.GetAsync(receiptId, cancellationToken).ConfigureAwait(false) is { } receipt)
        {
            items.AddRange(receipt.Images.Select(k => new AttachmentItem(k, store.PathOf(k), FromReceipt: true)));
        }

        var degrees = await orientations.DegreesAsync(items.Select(i => i.Key), cancellationToken).ConfigureAwait(false);
        return items.Select(i => i with { Degrees = degrees.GetValueOrDefault(i.Key) }).ToList();
    }

    /// <summary>Turns a photo a quarter clockwise for display and returns the new turn.</summary>
    public async Task<int> RotateAsync(string key, CancellationToken cancellationToken)
    {
        var orientation = await orientations.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (orientation is null)
        {
            orientation = new Domain.Attachments.AttachmentOrientation(key);
            orientations.Add(orientation);
        }

        orientation.RotateClockwise();
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return orientation.Degrees;
    }

    public async Task<string> AttachAsync(Guid transactionId, string sourcePath, CancellationToken cancellationToken)
    {
        var transaction = await transactions.GetAsync(transactionId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", transactionId);
        var key = await store.AddAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        transaction.Attach(key);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return key;
    }

    public async Task DetachAsync(Guid transactionId, string key, CancellationToken cancellationToken)
    {
        var transaction = await transactions.GetAsync(transactionId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Transaction", transactionId);
        transaction.Detach(key);
        await copies.ForgetAsync([key], cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Own attachments get a unique key on upload, so no other record can point to the file.
        store.Delete(key);
    }

    /// <summary>
    /// How many photos named on imported receipts (Money Manager keeps only the file name) no device of the family
    /// has: only these need the photo folder. The rest are here or come with sync when shown.
    /// </summary>
    public async Task<int> ReceiptPhotosToImportAsync(CancellationToken cancellationToken)
    {
        var missing = (await receipts.ImageReferencesAsync(cancellationToken).ConfigureAwait(false)).Where(k => !store.Exists(k)).ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        var shared = await copies.SharedAsync(missing, cancellationToken).ConfigureAwait(false);
        return missing.Count(k => !shared.Contains(k));
    }

    /// <summary>
    /// Brings receipt photos into the app: every file named on an imported receipt is copied into the store.
    /// Running it again (or on a second folder) only adds what is still missing.
    /// </summary>
    public async Task<PhotoImportResult> ImportReceiptPhotosAsync(IEnumerable<string> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        var wanted = await receipts.ImageReferencesAsync(cancellationToken).ConfigureAwait(false);
        int added = 0, alreadyStored = 0, unknown = 0;
        foreach (var file in files.Where(IsImage))
        {
            if (!wanted.Contains(Path.GetFileName(file)))
            {
                unknown++;
            }
            else if (await store.AddKeepingNameAsync(file, cancellationToken).ConfigureAwait(false))
            {
                added++;
            }
            else
            {
                alreadyStored++;
            }
        }

        return new PhotoImportResult(added, alreadyStored, unknown, wanted.Count(k => !store.Exists(k)));
    }
}
