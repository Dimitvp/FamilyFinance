using System.Security.Cryptography;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// A device of the family, as it describes itself to the others. The relay knows only public keys; this row, synced
/// like any other, gives them a name and a member, so access can be taken away from the right one.
/// </summary>
public sealed class FamilyDevice
{
    private FamilyDevice()
    {
        DeviceKey = MemberKey = Username = Name = string.Empty;
    }

    public FamilyDevice(byte[] deviceKey, byte[] memberKey, string username, string name, DateTimeOffset addedAt)
    {
        ArgumentNullException.ThrowIfNull(deviceKey);
        ArgumentNullException.ThrowIfNull(memberKey);
        Id = IdFor(deviceKey);
        (DeviceKey, MemberKey, AddedAt) = (Convert.ToBase64String(deviceKey), Convert.ToBase64String(memberKey), addedAt);
        (Username, Name) = (username ?? string.Empty, name ?? string.Empty);
    }

    /// <summary>From the device's key, so every copy of the database gives the same device the same row.</summary>
    public Guid Id { get; private set; }

    /// <summary>The key the device signs requests with (base64).</summary>
    public string DeviceKey { get; private set; }

    /// <summary>The key of the member it belongs to (base64); every device of a member shares it.</summary>
    public string MemberKey { get; private set; }

    /// <summary>The member's login (empty until a member invited by code sets one up).</summary>
    public string Username { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset AddedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public static Guid IdFor(byte[] deviceKey) => new(SHA256.HashData(deviceKey).AsSpan(0, 16));

    /// <returns>Whether anything changed.</returns>
    public bool Describe(string username, string name)
    {
        if (Username == username && Name == name)
        {
            return false;
        }

        (Username, Name) = (username, name);
        return true;
    }

    public void Revoke(DateTimeOffset at) => RevokedAt ??= at;
}

internal sealed class FamilyDeviceConfiguration : IEntityTypeConfiguration<FamilyDevice>
{
    public void Configure(EntityTypeBuilder<FamilyDevice> builder)
    {
        builder.ToTable("FamilyDevices");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.DeviceKey).HasMaxLength(64);
        builder.Property(d => d.MemberKey).HasMaxLength(64);
        builder.Property(d => d.Username).HasMaxLength(256);
        builder.Property(d => d.Name).HasMaxLength(200);
        builder.Ignore(d => d.IsRevoked);
    }
}

/// <summary>How this device calls itself: the computer's name, or the phone's maker and model.</summary>
public sealed record DeviceName(string Value);

public sealed record FamilyDeviceView(Guid Id, string Name, DateTimeOffset AddedAt, bool IsThisDevice);

/// <param name="IsYou">The member this device belongs to: they leave through „Прекъсни връзката“, not here.</param>
public sealed record FamilyMemberView(string MemberKey, string Username, bool IsYou, IReadOnlyList<FamilyDeviceView> Devices);

/// <summary>
/// The family's devices and members, and taking access away: a lost or sold device alone, or a member with all their
/// devices and their password login. The relay refuses the revoked keys at once. What the devices already hold stays
/// on them, and the family's keys are not changed (docs/security/sync-design.md).
/// </summary>
public sealed class DeviceRegistry(FinanceDbContext db, SyncConnection connection, RelayHttp http, DeviceName name, TimeProvider time)
{
    private DbSet<FamilyDevice> Devices => db.Set<FamilyDevice>();

    /// <summary>Adds or updates this device's row, so the others see it. Nothing happens when not connected.</summary>
    public async Task RegisterThisDeviceAsync(CancellationToken cancellationToken)
    {
        if (connection.Identity is not { } identity)
        {
            return;
        }

        var deviceKey = identity.Device.Public.SigningKey;
        var own = await Devices.FindAsync([FamilyDevice.IdFor(deviceKey)], cancellationToken).ConfigureAwait(false);
        if (own is null)
        {
            Devices.Add(new FamilyDevice(deviceKey, identity.Keys.Member.Public.SigningKey, identity.Username, name.Value, time.GetUtcNow()));
        }
        else if (!own.Describe(identity.Username, name.Value))
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Members with their devices that still have access; this device's member first.</summary>
    public async Task<IReadOnlyList<FamilyMemberView>> MembersAsync(CancellationToken cancellationToken)
    {
        var identity = Connected();
        var ownDevice = Convert.ToBase64String(identity.Device.Public.SigningKey);
        var ownMember = Convert.ToBase64String(identity.Keys.Member.Public.SigningKey);
        var active = (await Devices.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false)).Where(d => !d.IsRevoked);
        return [.. active
            .GroupBy(d => d.MemberKey)
            .Select(member => new FamilyMemberView(
                member.Key,
                member.Select(d => d.Username).FirstOrDefault(u => u.Length > 0) ?? string.Empty,
                member.Key == ownMember,
                [.. member.OrderBy(d => d.AddedAt).Select(d => new FamilyDeviceView(d.Id, d.Name, d.AddedAt, d.DeviceKey == ownDevice))]))
            .OrderByDescending(m => m.IsYou)
            .ThenBy(m => m.Username, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>A lost, sold or broken device: the relay stops taking its requests.</summary>
    /// <exception cref="InvalidOperationException">It is this device (it disconnects instead), or not known.</exception>
    public async Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        var identity = Connected();
        var device = await Devices.FindAsync([deviceId], cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("No such device.");
        if (device.Id == FamilyDevice.IdFor(identity.Device.Public.SigningKey))
        {
            throw new InvalidOperationException("This device cannot revoke itself.");
        }

        await Relay(identity).RemoveKeyAsync(Convert.FromBase64String(device.DeviceKey), cancellationToken).ConfigureAwait(false);
        device.Revoke(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A member leaves the family: their devices, their member key (nothing they sign is taken any more) and their
    /// password login (it cannot bring in a new device). What they wrote before stays.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is this device's own member.</exception>
    public async Task RemoveMemberAsync(string memberKey, CancellationToken cancellationToken)
    {
        var identity = Connected();
        if (memberKey == Convert.ToBase64String(identity.Keys.Member.Public.SigningKey))
        {
            throw new InvalidOperationException("A member cannot remove themselves.");
        }

        var devices = await Devices.Where(d => d.MemberKey == memberKey).ToListAsync(cancellationToken).ConfigureAwait(false);
        var relay = Relay(identity);
        foreach (var device in devices.Where(d => !d.IsRevoked))
        {
            await relay.RemoveKeyAsync(Convert.FromBase64String(device.DeviceKey), cancellationToken).ConfigureAwait(false);
        }

        await relay.RemoveKeyAsync(Convert.FromBase64String(memberKey), cancellationToken).ConfigureAwait(false);
        foreach (var username in devices.Select(d => d.Username).Where(u => u.Length > 0).Distinct(StringComparer.Ordinal))
        {
            await relay.RemoveLoginAsync(username, cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        devices.ForEach(d => d.Revoke(now));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private SyncIdentity Connected() => connection.Identity ?? throw new InvalidOperationException("This device is not connected.");

    private RelayClient Relay(SyncIdentity identity) => new(http.Client, identity.Device, identity.FamilyId, time);
}
