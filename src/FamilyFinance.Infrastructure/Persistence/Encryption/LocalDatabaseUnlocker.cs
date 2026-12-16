using FamilyFinance.Application.Abstractions;

namespace FamilyFinance.Infrastructure.Persistence.Encryption;

/// <summary>
/// Opens <see cref="LocalDatabase"/> with a key typed from paper and, once it opens, hands the opened database on to
/// <paramref name="opened"/> (the app then starts with it).
/// </summary>
public sealed class LocalDatabaseUnlocker(LocalDatabase database, Action<DatabaseUnlock.Unlocked> opened) : IDatabaseUnlocker
{
    public DatabaseUnlockResult UnlockWith(string keyText)
    {
        if (!DatabaseKey.TryParse(keyText, out var key))
        {
            return DatabaseUnlockResult.NotAKey;
        }

        if (database.UnlockWith(key) is not { } unlocked)
        {
            return DatabaseUnlockResult.WrongKey;
        }

        opened(unlocked);
        return DatabaseUnlockResult.Opened;
    }
}
