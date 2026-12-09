using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Relay;

/// <summary>A family on the relay: only its id and when it was made.</summary>
public sealed class FamilyRecord
{
    public Guid Id { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>A key allowed in the family; revoked keys keep their history.</summary>
public sealed class DeviceRecord
{
    public Guid FamilyId { get; init; }

    /// <summary>Ed25519 public key, base64.</summary>
    public required string PublicKey { get; init; }

    /// <summary>
    /// A member's key signs batches and vouches for other members, but never a request: every request comes from a
    /// device. So a lost phone's device key, once revoked, shuts it out although the phone still holds the member's key.
    /// </summary>
    public KeyKind Kind { get; set; }

    public DateTimeOffset AddedAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }
}

public enum KeyKind
{
    Device = 0,
    Member = 1,
}

/// <summary>A sealed batch exactly as received. The server cannot open <see cref="Box"/>.</summary>
public sealed class BatchRecord
{
    /// <summary>Order of arrival over all families; a family's stream is its batches in this order.</summary>
    public long Position { get; set; }

    public Guid FamilyId { get; init; }

    public Guid SpaceId { get; init; }

    public Guid KeyId { get; init; }

    public int Version { get; init; }

    public long Sequence { get; init; }

    public required string Signer { get; init; }

    public required byte[] Box { get; init; }

    public required byte[] Signature { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }
}

/// <summary>
/// A member's password login: what SRP-6a needs to check it (never the password), the member's keys still wrapped,
/// and the authenticator-app secret. Without a confirmed authenticator the login does not work at all.
/// </summary>
public sealed class LoginRecord
{
    public Guid Id { get; init; }

    public Guid FamilyId { get; set; }

    /// <summary>Normalised (see <c>Srp.NormalizeUsername</c>); unique over the whole relay.</summary>
    public required string Username { get; init; }

    public required byte[] KdfSalt { get; set; }

    public int KdfPasses { get; set; }

    public int KdfMemoryKiB { get; set; }

    public int KdfParallelism { get; set; }

    public required byte[] SrpSalt { get; set; }

    public required byte[] Verifier { get; set; }

    public required byte[] KeyBundle { get; set; }

    public byte[]? TotpSecret { get; set; }

    /// <summary>A new authenticator secret waiting for its first code.</summary>
    public byte[]? PendingTotpSecret { get; set; }

    /// <summary>The time step of the last code accepted; a code is never accepted twice.</summary>
    public long LastTotpStep { get; set; }

    public int FailedAttempts { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>An invitation to join the family: open, answered by the invited person's device, then accepted.</summary>
public sealed class InvitationRecord
{
    public Guid Id { get; init; }

    public Guid FamilyId { get; init; }

    /// <summary>SHA-256 of the code; the code itself is never sent here by the inviter.</summary>
    public required string TokenHash { get; init; }

    public required byte[] InviterSigningKey { get; init; }

    public required byte[] InviterAgreementKey { get; init; }

    public byte[]? InviteeSigningKey { get; set; }

    public byte[]? InviteeAgreementKey { get; set; }

    /// <summary>The device that answered: only it may read the acceptance.</summary>
    public string? InviteeDevice { get; set; }

    /// <summary>The inviter's signed acceptance (JSON), set once.</summary>
    public string? Acceptance { get; set; }

    public DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>A member vouching for another member; devices check the signatures and trust a chain from themselves.</summary>
public sealed class CertificateRecord
{
    public long Id { get; init; }

    public Guid FamilyId { get; init; }

    public required byte[] Issuer { get; init; }

    public required byte[] SubjectSigningKey { get; init; }

    public required byte[] SubjectAgreementKey { get; init; }

    public required byte[] Signature { get; init; }
}

/// <summary>
/// One piece of an attached file (a receipt photo), sealed on the device with the file's own key. The relay cannot
/// open it; which file it is and its key travel only inside the family's sealed changes.
/// </summary>
public sealed class FilePartRecord
{
    public Guid FamilyId { get; init; }

    /// <summary>Random, made by the device: says nothing about the file.</summary>
    public Guid FileId { get; init; }

    public int Part { get; init; }

    public required byte[] Box { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }
}

public sealed class RelayDbContext(DbContextOptions<RelayDbContext> options) : DbContext(options)
{
    public DbSet<FamilyRecord> Families => Set<FamilyRecord>();

    public DbSet<DeviceRecord> Devices => Set<DeviceRecord>();

    public DbSet<BatchRecord> Batches => Set<BatchRecord>();

    public DbSet<LoginRecord> Logins => Set<LoginRecord>();

    public DbSet<InvitationRecord> Invitations => Set<InvitationRecord>();

    public DbSet<CertificateRecord> Certificates => Set<CertificateRecord>();

    public DbSet<FilePartRecord> FileParts => Set<FilePartRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<FamilyRecord>(f =>
        {
            f.ToTable("Families");
            f.HasKey(x => x.Id);
            f.Property(x => x.CreatedAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
        });
        modelBuilder.Entity<DeviceRecord>(d =>
        {
            d.ToTable("Devices");
            d.HasKey(x => new { x.FamilyId, x.PublicKey });
            d.Property(x => x.PublicKey).HasMaxLength(64);
            d.Property(x => x.AddedAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            d.Property(x => x.RevokedAt).HasConversion(v => v!.Value.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            d.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<BatchRecord>(b =>
        {
            b.ToTable("Batches");
            b.HasKey(x => x.Position);
            b.Property(x => x.Position).ValueGeneratedOnAdd();
            b.Property(x => x.Signer).HasMaxLength(64);
            b.Property(x => x.ReceivedAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            b.HasIndex(x => new { x.FamilyId, x.Signer, x.Sequence }).IsUnique(); // one batch per author and number
            b.HasIndex(x => new { x.FamilyId, x.Position });
            b.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LoginRecord>(l =>
        {
            l.ToTable("Logins");
            l.HasKey(x => x.Id);
            l.Property(x => x.Username).HasMaxLength(256);
            l.HasIndex(x => x.Username).IsUnique();
            l.Property(x => x.UpdatedAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            l.Property(x => x.LockedUntil).HasConversion(v => v!.Value.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            l.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<InvitationRecord>(i =>
        {
            i.ToTable("Invitations");
            i.HasKey(x => x.Id);
            i.HasIndex(x => x.TokenHash).IsUnique();
            i.Property(x => x.TokenHash).HasMaxLength(64);
            i.Property(x => x.ExpiresAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            i.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CertificateRecord>(c =>
        {
            c.ToTable("Certificates");
            c.HasKey(x => x.Id);
            c.HasIndex(x => x.FamilyId);
            c.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FilePartRecord>(f =>
        {
            f.ToTable("FileParts");
            f.HasKey(x => new { x.FamilyId, x.FileId, x.Part });
            f.Property(x => x.ReceivedAt).HasConversion(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v));
            f.HasOne<FamilyRecord>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
