namespace FamilyFinance.Application.Sync;

/// <summary>The member this device is connected as.</summary>
/// <param name="Username">Empty for a member who joined by invitation and has no password login yet.</param>
/// <param name="LoginReady">The password login and its authenticator are set up, so another device can join.</param>
public sealed record SyncAccount(string Username, bool LoginReady);

/// <summary>Whether, and as whom, this device is connected to the family's sync.</summary>
public interface ISyncConnection
{
    /// <summary>False where the device cannot keep a sync identity safely; then sync is not offered.</summary>
    bool IsAvailable { get; }

    /// <summary>Null while this device is not connected.</summary>
    SyncAccount? Account { get; }

    /// <summary>Disconnects this device. The family's data stays here and on the server.</summary>
    void Disconnect();
}
