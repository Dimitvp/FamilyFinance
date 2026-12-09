using FamilyFinance.Application.Sync;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// This database's device id and clock. The id is made once and kept in the database (a copied database file
/// therefore claims to be the same device — restoring a backup on a second device needs a new id; see the design).
/// The clock starts past the latest change in the log, so it never goes back after a restart.
/// </summary>
public sealed class SyncClock(TimeProvider time) : IDisposable
{
    internal const string DeviceKey = "device";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HybridLogicalClock? _clock;

    public async Task<HybridLogicalClock> GetAsync(DbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_clock is { } ready)
        {
            return ready;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_clock is null)
            {
                var states = context.Set<SyncStateRecord>();
                var device = await states.AsNoTracking().Where(s => s.Key == DeviceKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (device is null)
                {
                    device = Guid.NewGuid().ToString("N");
                    await context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"SyncState\" (\"Key\", \"Value\") VALUES ({DeviceKey}, {device})", cancellationToken).ConfigureAwait(false);
                }

                var clock = new HybridLogicalClock(device, time);
                var latest = await context.Set<SyncEventRecord>().AsNoTracking().MaxAsync(e => (string?)e.Clock, cancellationToken).ConfigureAwait(false);
                if (latest is not null)
                {
                    clock.Observe(HlcTimestamp.Parse(latest));
                }

                _clock = clock;
            }

            return _clock;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
