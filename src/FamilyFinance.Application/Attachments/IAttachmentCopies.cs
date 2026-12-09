namespace FamilyFinance.Application.Attachments;

/// <summary>
/// The family's shared copies of attached files: a photo taken on one device is put on the sync server (sealed with its
/// own key) and brought to another device when it is shown there. Without sync there are no shared copies.
/// </summary>
public interface IAttachmentCopies
{
    /// <summary>This device is connected to the family's sync, so files can come from the other devices.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Brings the files another device of the family has shared and this one lacks.
    /// </summary>
    /// <returns>Those of <paramref name="keys"/> that are now on this device.</returns>
    Task<IReadOnlySet<string>> FetchAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>Of <paramref name="keys"/>, the files that some device of the family has shared.</summary>
    Task<IReadOnlySet<string>> SharedAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>
    /// The files are no longer used: their shared copies are removed from the server at the next sync. Only staged;
    /// it is saved with the change that dropped them.
    /// </summary>
    Task ForgetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);
}
