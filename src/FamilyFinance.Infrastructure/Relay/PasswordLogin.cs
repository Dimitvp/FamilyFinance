using System.Security.Cryptography;
using System.Text;
using FamilyFinance.Infrastructure.Crypto;
using Org.BouncyCastle.Crypto.Agreement.Srp;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace FamilyFinance.Infrastructure.Relay;

/// <summary>Set up (or change) a member's password login, sent by one of the family's devices.</summary>
/// <param name="KeyBundle">The member's <see cref="KeyRing"/> wrapped with the wrapping key (base64); the relay cannot open it.</param>
public sealed record LoginSetupRequest(string Username, KdfParameters Kdf, string SrpSalt, string Verifier, string KeyBundle);

public sealed record TotpSetupRequest(string Username);

/// <param name="Uri">An <c>otpauth://</c> link for a QR code; <paramref name="Secret"/> is the same, for typing.</param>
public sealed record TotpSetupResponse(string Secret, string Uri)
{
    public Application.Sync.AuthenticatorSetup ToAuthenticatorSetup() => new(Secret, Uri);
}

public sealed record TotpConfirmRequest(string Username, string Code);

public sealed record LoginStartRequest(string Username);

public sealed record LoginStartResponse(Guid Session, KdfParameters Kdf, string SrpSalt, string B);

/// <summary>Signed with the new device's key, which the relay adds to the family when the login succeeds.</summary>
public sealed record LoginFinishRequest(Guid Session, string A, string M1, string Code);

/// <param name="M2">The relay's proof that it knows the verifier, so a fake relay cannot pretend the login worked.</param>
public sealed record LoginFinishResponse(Guid FamilyId, string M2, string KeyBundle);

/// <summary>
/// SRP-6a (RFC 5054 group 3072, SHA-256), from Bouncy Castle: the relay stores a verifier and checks the login
/// without ever receiving the password or anything that could stand in for it. The "password" here is not the
/// typed one but the login key (<see cref="KeyDerivation.LoginKey"/>), which also needs the recovery-kit secret.
/// </summary>
public static class Srp
{
    public static Org.BouncyCastle.Crypto.Parameters.Srp6GroupParameters Group => Srp6StandardGroups.rfc5054_3072;

    public const int SaltSize = 32;

    /// <summary>Usernames match whatever the case, spacing or Unicode form they were typed in.</summary>
    public static string NormalizeUsername(string username)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        return username.Trim().Normalize(NormalizationForm.FormKC).ToLowerInvariant();
    }

    public static byte[] Verifier(string username, ReadOnlySpan<byte> loginKey, byte[] salt)
    {
        var generator = new Srp6VerifierGenerator();
        generator.Init(Group, new Sha256Digest());
        return generator.GenerateVerifier(salt, Encoding.UTF8.GetBytes(NormalizeUsername(username)), loginKey.ToArray()).ToByteArrayUnsigned();
    }

    public static string ToText(BigInteger value) => Convert.ToBase64String(value.ToByteArrayUnsigned());

    /// <exception cref="FormatException">Not base64.</exception>
    public static BigInteger FromText(string text) => new(1, Convert.FromBase64String(text));

    /// <summary>The client's half of one login attempt.</summary>
    public static (string A, string M1, Func<string, bool> VerifyServer) Respond(string username, ReadOnlySpan<byte> loginKey, byte[] salt, string serverB)
    {
        var client = new Srp6Client();
        client.Init(Group, new Sha256Digest(), new SecureRandom());
        var a = client.GenerateClientCredentials(salt, Encoding.UTF8.GetBytes(NormalizeUsername(username)), loginKey.ToArray());
        client.CalculateSecret(FromText(serverB)); // throws on a malicious B (0 mod N)
        var m1 = client.CalculateClientEvidenceMessage();
        return (ToText(a), ToText(m1), m2 =>
        {
            try
            {
                return client.VerifyServerEvidenceMessage(FromText(m2));
            }
            catch (Exception ex) when (ex is FormatException or Org.BouncyCastle.Crypto.CryptoException)
            {
                return false;
            }
        });
    }
}

/// <summary>Keys from the password and the recovery secret: one wraps the member's keys, one logs in. Zeroed on dispose.</summary>
public sealed class PasswordKeys : IDisposable
{
    private PasswordKeys(byte[] wrappingKey, byte[] loginKey)
    {
        WrappingKey = wrappingKey;
        LoginKey = loginKey;
    }

    public byte[] WrappingKey { get; }

    public byte[] LoginKey { get; }

    public static PasswordKeys Derive(string password, RecoverySecret secret, KdfParameters kdf)
    {
        var master = KeyDerivation.MasterKey(password, secret, kdf);
        try
        {
            return new PasswordKeys(KeyDerivation.WrappingKey(master), KeyDerivation.LoginKey(master));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
        }
    }

    /// <summary>What a device sends to set up the login: the relay gets the verifier and the wrapped keys, nothing else.</summary>
    public LoginSetupRequest SetupFor(string username, KdfParameters kdf, KeyRing keys)
    {
        ArgumentNullException.ThrowIfNull(kdf);
        ArgumentNullException.ThrowIfNull(keys);
        var salt = RandomNumberGenerator.GetBytes(Srp.SaltSize);
        return new LoginSetupRequest(
            Srp.NormalizeUsername(username),
            kdf,
            Convert.ToBase64String(salt),
            Convert.ToBase64String(Srp.Verifier(username, LoginKey, salt)),
            Convert.ToBase64String(keys.WrapWith(WrappingKey)));
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(WrappingKey);
        CryptographicOperations.ZeroMemory(LoginKey);
    }
}

/// <summary>
/// Signing in on a new device with password + recovery secret + code from the authenticator app. On success the
/// relay adds <paramref name="newDevice"/> to the family and returns the member's keys, still wrapped.
/// </summary>
public sealed class PasswordLoginClient(HttpClient http, MemberKeys newDevice, TimeProvider time)
{
    public async Task<SignedIn> SignInAsync(string username, string password, RecoverySecret secret, string code, CancellationToken cancellationToken)
    {
        var anonymous = new RelayClient(http, newDevice, Guid.Empty, time);
        var start = await anonymous.SendAsync<LoginStartResponse>(HttpMethod.Post, "/v1/login/start", new LoginStartRequest(Srp.NormalizeUsername(username)), cancellationToken).ConfigureAwait(false);
        using var keys = PasswordKeys.Derive(password, secret, start.Kdf);
        var (a, m1, verifyServer) = Srp.Respond(username, keys.LoginKey, Convert.FromBase64String(start.SrpSalt), start.B);
        var finish = await anonymous.SendAsync<LoginFinishResponse>(HttpMethod.Post, "/v1/login/finish", new LoginFinishRequest(start.Session, a, m1, code.Trim()), cancellationToken).ConfigureAwait(false);
        if (!verifyServer(finish.M2))
        {
            throw new RelayException(System.Net.HttpStatusCode.Unauthorized, "The relay could not prove it knows this login; it may not be the real relay.");
        }

        return new SignedIn(finish.FamilyId, KeyRing.Unwrap(keys.WrappingKey, Convert.FromBase64String(finish.KeyBundle)));
    }
}

/// <param name="Keys">The member's keys, unwrapped on this device.</param>
public sealed record SignedIn(Guid FamilyId, KeyRing Keys);
