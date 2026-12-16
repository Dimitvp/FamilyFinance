namespace FamilyFinance.Application.Abstractions;

public enum DatabaseUnlockResult
{
    /// <summary>The key opened the database; the app goes on with it.</summary>
    Opened,

    /// <summary>The text is not a database key at all.</summary>
    NotAKey,

    /// <summary>A database key, but not the one this database was locked with.</summary>
    WrongKey,
}

/// <summary>Opens the encrypted database with a key the person types from paper.</summary>
public interface IDatabaseUnlocker
{
    DatabaseUnlockResult UnlockWith(string keyText);
}
