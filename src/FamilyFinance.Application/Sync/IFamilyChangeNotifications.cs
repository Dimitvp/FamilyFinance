namespace FamilyFinance.Application.Sync;

/// <summary>"Something new from the family", pushed by the server while the app is open.</summary>
public interface IFamilyChangeNotifications
{
    /// <summary>Raised on a background thread; never for this device's own changes.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// Starts listening, or does nothing when already listening or not connected. False when the server could not be
    /// reached; nothing is lost, the regular sync still runs and the next call tries again.
    /// </summary>
    Task<bool> TryListenAsync(CancellationToken cancellationToken);

    Task StopAsync();
}
