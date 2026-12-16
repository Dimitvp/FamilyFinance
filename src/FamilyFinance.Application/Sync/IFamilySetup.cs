namespace FamilyFinance.Application.Sync;

/// <summary>What an authenticator app needs: the secret to type in, or the same as an <c>otpauth://</c> link for a QR code.</summary>
public sealed record AuthenticatorSetup(string Secret, string Uri);

/// <summary>A password login that was just made.</summary>
/// <param name="RecoveryKitText">The recovery secret (<c>FF1-…</c>), shown once, to be written down.</param>
public sealed record NewLogin(string RecoveryKitText, AuthenticatorSetup Authenticator);

/// <summary>Connecting a device: making the family (first device), its password login, or joining it with a login.</summary>
public interface IFamilySetup
{
    /// <summary>The first device: makes the family, sets up the password login and starts the authenticator.</summary>
    Task<NewLogin> CreateFamilyAsync(string username, string password, CancellationToken cancellationToken);

    /// <summary>The member's password login, for a member who joined by invitation.</summary>
    Task<NewLogin> SetUpLoginAsync(string username, string password, CancellationToken cancellationToken);

    /// <summary>A new authenticator secret, when the first one was not confirmed.</summary>
    Task<AuthenticatorSetup> StartAuthenticatorAsync(CancellationToken cancellationToken);

    /// <summary>The first code from the authenticator app; after it, other devices can join.</summary>
    Task ConfirmAuthenticatorAsync(string code, CancellationToken cancellationToken);

    /// <summary>Deletes the whole family from the server and disconnects this device. The data on the devices stays.</summary>
    Task DeleteFamilyAsync(CancellationToken cancellationToken);

    /// <summary>Another device of the member: only into an empty database, so nothing is doubled.</summary>
    /// <exception cref="FormatException"><paramref name="recoveryKitText"/> is not a recovery secret.</exception>
    /// <exception cref="InvalidOperationException">This database already has data.</exception>
    Task JoinAsync(string username, string password, string recoveryKitText, string code, CancellationToken cancellationToken);
}
