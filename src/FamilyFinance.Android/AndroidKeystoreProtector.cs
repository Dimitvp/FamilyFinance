using System.Security.Cryptography;
using Android.Security.Keystore;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using CipherMode = Javax.Crypto.CipherMode;

namespace FamilyFinance.Android;

/// <summary>
/// The phone's counterpart of Windows DPAPI: an AES-256-GCM key made inside the Android Keystore, which never leaves
/// it (on most phones it lives in secure hardware). It locks the database key and the sync identity to this app on
/// this phone; uninstalling the app deletes it.
/// </summary>
public sealed class AndroidKeystoreProtector : IKeyProtector
{
    private const string Store = "AndroidKeyStore";
    private const string Alias = "FamilyFinance.LocalKeys.v1";
    private const string Transformation = "AES/GCM/NoPadding";
    private const byte Version = 1;
    private const int TagBits = 128;

    public byte[] Protect(byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key());
        var iv = cipher.GetIV()!;
        var sealedBytes = cipher.DoFinal(secret)!;
        return [Version, (byte)iv.Length, .. iv, .. sealedBytes];
    }

    public byte[] Unprotect(byte[] protectedSecret)
    {
        ArgumentNullException.ThrowIfNull(protectedSecret);
        if (protectedSecret.Length < 2 || protectedSecret[0] != Version || protectedSecret.Length < 2 + protectedSecret[1])
        {
            throw new CryptographicException("Not a key protected on this phone.");
        }

        var iv = protectedSecret[2..(2 + protectedSecret[1])];
        try
        {
            using var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(TagBits, iv));
            return cipher.DoFinal(protectedSecret[(2 + iv.Length)..])!;
        }
        catch (Java.Lang.Exception ex)
        {
            throw new CryptographicException("The key cannot be unlocked on this phone.", ex);
        }
    }

    private static IKey Key()
    {
        var keyStore = KeyStore.GetInstance(Store)!;
        keyStore.Load(null);
        if (keyStore.GetKey(Alias, null) is { } existing)
        {
            return existing;
        }

        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
        generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return generator.GenerateKey()!;
    }
}
