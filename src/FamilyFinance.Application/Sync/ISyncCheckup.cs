namespace FamilyFinance.Application.Sync;

/// <summary>A record this device received but cannot write yet, and why.</summary>
/// <param name="Table">The table, as the change log names it.</param>
/// <param name="Row">What the record says about itself (amount, note, name), so a person can recognise it.</param>
/// <param name="Reason">What it waits for, in words.</param>
public sealed record WaitingRecord(string Table, string Row, string Reason);

/// <param name="Unsent">Records with changes made on this device that were not handed to the server yet.</param>
/// <param name="Waiting">Received records that cannot be written yet.</param>
/// <param name="Resent">Records that had never got into the change log (so no other device had them) and were logged now.</param>
public sealed record SyncCheckupResult(int Unsent, IReadOnlyList<WaitingRecord> Waiting, int Resent);

/// <summary>Looks for what keeps devices apart, and sends what was never sent.</summary>
public interface ISyncCheckup
{
    Task<SyncCheckupResult> RunAsync(CancellationToken cancellationToken);
}
