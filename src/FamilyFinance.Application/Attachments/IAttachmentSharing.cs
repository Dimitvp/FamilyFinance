namespace FamilyFinance.Application.Attachments;

/// <summary>What one pass of sharing did.</summary>
/// <param name="Left">Files still to share: the pass ran out of time, or the server is full or not ready.</param>
public sealed record ShareReport(int Uploaded, int Left, int Removed, bool ServerFull = false);

/// <summary>Puts this device's new attached files on the server for the family's other devices.</summary>
public interface IAttachmentSharing
{
    /// <summary>Shares as many files as fit in <paramref name="budget"/>; the rest wait for the next pass.</summary>
    Task<ShareReport> ShareAsync(TimeSpan budget, CancellationToken cancellationToken);
}
