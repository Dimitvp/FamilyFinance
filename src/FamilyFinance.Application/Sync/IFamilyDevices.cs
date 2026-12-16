namespace FamilyFinance.Application.Sync;

public sealed record FamilyDeviceView(Guid Id, string Name, DateTimeOffset AddedAt, bool IsThisDevice);

/// <param name="IsYou">The member this device belongs to: they leave by disconnecting, not by being removed.</param>
public sealed record FamilyMemberView(string MemberKey, string Username, bool IsYou, IReadOnlyList<FamilyDeviceView> Devices);

/// <summary>The family's devices and members, and taking access away from a lost device or a member who leaves.</summary>
public interface IFamilyDevices
{
    /// <summary>Adds or updates this device's row, so the others see it. Nothing happens when not connected.</summary>
    Task RegisterThisDeviceAsync(CancellationToken cancellationToken);

    /// <summary>Members with their devices that still have access; this device's member first.</summary>
    Task<IReadOnlyList<FamilyMemberView>> MembersAsync(CancellationToken cancellationToken);

    /// <summary>A lost, sold or broken device: the server stops taking its requests.</summary>
    Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken);

    /// <summary>A member leaves the family with all their devices and their password login.</summary>
    Task RemoveMemberAsync(string memberKey, CancellationToken cancellationToken);
}
