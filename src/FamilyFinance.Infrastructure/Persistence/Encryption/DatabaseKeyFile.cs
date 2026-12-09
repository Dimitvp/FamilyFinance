using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace FamilyFinance.Infrastructure.Persistence.Encryption;

/// <summary>Locks a key to this computer's user account; only that account can unlock it again.</summary>
public interface IKeyProtector
{
    byte[] Protect(byte[] secret);

    /// <exception cref="CryptographicException">Locked by another user or computer, or damaged.</exception>
    byte[] Unprotect(byte[] protectedSecret);
}

/// <summary>Windows DPAPI for the current user: the key opens only after this user has signed in to Windows.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiKeyProtector : IKeyProtector
{
    private static readonly byte[] Entropy = "FamilyFinance.DatabaseKey.v1"u8.ToArray();

    public byte[] Protect(byte[] secret) => ProtectedData.Protect(secret, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] protectedSecret) => ProtectedData.Unprotect(protectedSecret, Entropy, DataProtectionScope.CurrentUser);
}

/// <summary>The database key on disk, next to the database (<c>finance.key</c>), protected by <see cref="IKeyProtector"/>.</summary>
public sealed class DatabaseKeyFile(string path, IKeyProtector protector)
{
    public string Path { get; } = path;

    /// <summary>Null when there is no file or it cannot be unlocked here (another user, another computer, damaged).</summary>
    public DatabaseKey? TryLoad()
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        try
        {
            return DatabaseKey.FromBytes(protector.Unprotect(File.ReadAllBytes(Path)));
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Written to a temporary file first, so a crash never leaves half a key.</summary>
    public void Save(DatabaseKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var temp = Path + ".tmp";
        File.WriteAllBytes(temp, protector.Protect(key.ToBytes()));
        File.Move(temp, Path, overwrite: true);
    }
}
