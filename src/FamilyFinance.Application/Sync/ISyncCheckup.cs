namespace FamilyFinance.Application.Sync;

/// <summary>A record this device received but cannot write yet, and why.</summary>
/// <param name="Table">The table, as the change log names it.</param>
/// <param name="Row">What the record says about itself (amount, note, name), so a person can recognise it.</param>
/// <param name="Reason">What it waits for, in words.</param>
public sealed record WaitingRecord(string Table, string Row, string Reason);

/// <summary>A record, as a person recognises it.</summary>
/// <param name="Row">What the record says about itself (amount, note, name).</param>
public sealed record SyncRecord(string Table, string Row);

/// <summary>A deleted record, when, and whether the deletion was made on this device.</summary>
public sealed record DeletedRecord(string Table, string Row, DateTimeOffset DeletedAt, bool Here = true);

/// <param name="Unsent">Records with changes made on this device that were not handed to the server yet.</param>
/// <param name="Waiting">Received records that cannot be written yet.</param>
/// <param name="Resent">Records that had never got into the change log (so no other device had them) and were logged now.</param>
/// <param name="Restored">Records the other devices have but this one had lost without a trace; the next sync brings them back.</param>
/// <param name="DeletedHere">Records deleted on this device lately, newest first.</param>
/// <param name="KeptAway">Records the log says belong here, never deleted, that are not here and cannot come back yet, and why.</param>
/// <param name="PaymentsDeletedElsewhere">Payments deleted lately on other devices (or by an earlier install of this one), newest first.</param>
public sealed record SyncCheckupResult(
    int Unsent,
    IReadOnlyList<WaitingRecord> Waiting,
    int Resent,
    IReadOnlyList<SyncRecord> Restored,
    IReadOnlyList<DeletedRecord> DeletedHere,
    IReadOnlyList<WaitingRecord> KeptAway,
    IReadOnlyList<DeletedRecord> PaymentsDeletedElsewhere)
{
    /// <summary>How far back <see cref="DeletedHere"/> looks.</summary>
    public static readonly TimeSpan DeletedLookBack = TimeSpan.FromDays(30);
}

/// <summary>Looks for what keeps devices apart, and sends what was never sent.</summary>
public interface ISyncCheckup
{
    Task<SyncCheckupResult> RunAsync(CancellationToken cancellationToken);
}
