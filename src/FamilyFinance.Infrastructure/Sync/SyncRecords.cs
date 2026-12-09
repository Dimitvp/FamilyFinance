using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// One entry of the change log: this device's own changes and every change received from others.
/// The log decides conflicts: a field's current version is the latest clock among its entries.
/// </summary>
public sealed class SyncEventRecord
{
    /// <summary>Local order of arrival; never exchanged.</summary>
    public long Sequence { get; set; }

    public required string TableName { get; init; }

    public required string RowKey { get; init; }

    public required string ColumnName { get; init; }

    public string? Value { get; init; }

    /// <summary><see cref="Application.Sync.HlcTimestamp"/> as sortable text.</summary>
    public required string Clock { get; init; }

    public required string Device { get; init; }

    /// <summary>For this device's own changes: already handed to the channel.</summary>
    public bool Published { get; set; }
}

/// <summary>Small key/value settings of the sync itself (this device's id).</summary>
public sealed class SyncStateRecord
{
    public required string Key { get; init; }

    public required string Value { get; set; }
}

/// <summary>A row whose changes arrived before the row itself (or its parent) — retried on every sync.</summary>
public sealed class SyncPendingRow
{
    public required string TableName { get; init; }

    public required string RowKey { get; init; }
}

internal sealed class SyncPendingRowConfiguration : IEntityTypeConfiguration<SyncPendingRow>
{
    public void Configure(EntityTypeBuilder<SyncPendingRow> builder)
    {
        builder.ToTable("SyncPendingRows");
        builder.HasKey(p => new { p.TableName, p.RowKey });
        builder.Property(p => p.TableName).HasMaxLength(100);
        builder.Property(p => p.RowKey).HasMaxLength(200);
    }
}

internal sealed class SyncEventRecordConfiguration : IEntityTypeConfiguration<SyncEventRecord>
{
    public void Configure(EntityTypeBuilder<SyncEventRecord> builder)
    {
        builder.ToTable("SyncEvents");
        builder.HasKey(e => e.Sequence);
        builder.Property(e => e.Sequence).ValueGeneratedOnAdd();
        builder.Property(e => e.TableName).HasMaxLength(100);
        builder.Property(e => e.RowKey).HasMaxLength(200);
        builder.Property(e => e.ColumnName).HasMaxLength(100);
        builder.Property(e => e.Clock).HasMaxLength(100);
        builder.Property(e => e.Device).HasMaxLength(40);

        // One event per field and clock tick: receiving it again changes nothing.
        builder.HasIndex(e => new { e.Clock, e.TableName, e.RowKey, e.ColumnName }).IsUnique();

        // The field's latest version.
        builder.HasIndex(e => new { e.TableName, e.RowKey, e.ColumnName, e.Clock });
        builder.HasIndex(e => new { e.Device, e.Published });
    }
}

internal sealed class SyncStateRecordConfiguration : IEntityTypeConfiguration<SyncStateRecord>
{
    public void Configure(EntityTypeBuilder<SyncStateRecord> builder)
    {
        builder.ToTable("SyncState");
        builder.HasKey(s => s.Key);
        builder.Property(s => s.Key).HasMaxLength(50);
        builder.Property(s => s.Value).HasMaxLength(200);
    }
}
