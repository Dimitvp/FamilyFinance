using System.Security.Cryptography;
using System.Text.Json;
using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// What this device needs to sync through the relay: the family, the member's keys (who signs the changes and
/// which spaces they can read) and the device's own key (how the relay knows this device; it can be revoked alone).
/// </summary>
/// <param name="LoginReady">The password login and its authenticator are set up, so another device can join.</param>
public sealed record SyncIdentity(Guid FamilyId, string Username, KeyRing Keys, MemberKeys Device, bool LoginReady)
{
    /// <summary>The family's shared space; its id is the family's.</summary>
    public Guid SpaceId => FamilyId;

    public SpaceKey FamilyKey => Keys.Spaces[0];
}

/// <summary>The identity on disk (<c>sync.identity</c>), locked to this Windows user like the database key.</summary>
public sealed class SyncIdentityFile(string path, IKeyProtector protector)
{
    public bool Exists => File.Exists(path);

    /// <summary>Null when there is none, or it cannot be unlocked here.</summary>
    public SyncIdentity? TryLoad()
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(protector.Unprotect(File.ReadAllBytes(path)))!;
            return new SyncIdentity(stored.FamilyId, stored.Username, KeyRing.Unwrap(stored.LocalKey, stored.Keys), MemberKeys.Unwrap(stored.LocalKey, stored.Device), stored.LoginReady);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(SyncIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var localKey = RandomNumberGenerator.GetBytes(SecretBox.KeySize);
        var stored = new Stored(identity.FamilyId, identity.Username, localKey, identity.Keys.WrapWith(localKey), identity.Device.WrapWith(localKey), identity.LoginReady);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, protector.Protect(JsonSerializer.SerializeToUtf8Bytes(stored)));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Disconnects this device. The family's data stays here and on the relay.</summary>
    public void Delete() => File.Delete(path);

    private sealed record Stored(Guid FamilyId, string Username, byte[] LocalKey, byte[] Keys, byte[] Device, bool LoginReady);
}

/// <summary>
/// Changes through the relay, sealed with the family's key and signed by the member: the relay only passes on what
/// it cannot read. A batch is opened only when its signer is a member this device trusts.
/// </summary>
public sealed class RelaySyncChannel(FinanceDbContext db, HttpClient http, SyncIdentity identity, SpaceRouter router, TimeProvider time) : ISyncChannel
{
    /// <summary>
    /// How far this device has read the family's stream. Until 17.12.2026 the relay could show a later batch before an
    /// earlier one was saved, and a device that read in between skipped the earlier one for good (a payment missing on
    /// the phone). The key was renamed so every device reads the whole stream once more; what it already has is ignored.
    /// </summary>
    internal const string PositionKey = "relay.position.2";
    internal const int BatchSize = 1000; // well under the relay's 1 MiB per request
    private long? _received;

    private RelayClient Client => new(http, identity.Device, identity.FamilyId, time);

    public async Task PublishAsync(string device, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var routed = await router.RouteAsync(events, cancellationToken).ConfigureAwait(false);
        await SendAsync(routed.Family, identity.FamilyKey, identity.SpaceId, cancellationToken).ConfigureAwait(false);
        var own = identity.Keys.Member.PrivateSpaceKey();
        await SendAsync(routed.Private, own, own.Id, cancellationToken).ConfigureAwait(false);
        await router.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SendAsync(IReadOnlyList<ChangeEvent> events, SpaceKey key, Guid spaceId, CancellationToken cancellationToken)
    {
        foreach (var chunk in events.Chunk(BatchSize))
        {
            // Every device of a member signs with the member's key, so numbers are random rather than counted.
            var sequence = RandomNumberGenerator.GetInt32(1, int.MaxValue) * (long)int.MaxValue + RandomNumberGenerator.GetInt32(int.MaxValue);
            var sealedChanges = ChangeSealing.Seal(chunk, key, identity.FamilyId, spaceId, sequence, identity.Keys.Member);
            await Client.PushAsync(sealedChanges, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<ChangeEvent>> ReceiveAsync(string device, CancellationToken cancellationToken)
    {
        var after = await PositionAsync(cancellationToken).ConfigureAwait(false);
        var trusted = InviteCodes.TrustedMembers(identity.FamilyId, identity.Keys.Member.Public, await Client.CertificatesAsync(cancellationToken).ConfigureAwait(false));
        bool IsTrusted(byte[] signer) => trusted.Any(m => m.SigningKey.AsSpan().SequenceEqual(signer));
        var keys = identity.Keys.Spaces.Append(identity.Keys.Member.PrivateSpaceKey()).ToList();
        var events = new List<ChangeEvent>();
        while (true)
        {
            var page = await Client.PullAsync(after, cancellationToken).ConfigureAwait(false);
            foreach (var batch in page.Batches)
            {
                if (keys.Find(k => k.Id == batch.KeyId) is { } key) // not for another member's "само моя", whose key we lack
                {
                    try
                    {
                        events.AddRange(ChangeSealing.Open(batch.ToSealed(), key, IsTrusted).Where(e => e.Clock.Device != device)); // not our own, sent back
                    }
                    catch (CryptographicException)
                    {
                        // Signed by a key no member vouched for, or damaged: never applied, and it must not stop the rest.
                    }
                }
            }

            if (page.Batches.Count == 0)
            {
                break;
            }

            after = page.Last;
        }

        _received = after;
        return events;
    }

    public async Task AcknowledgeAsync(CancellationToken cancellationToken)
    {
        if (_received is not { } position)
        {
            return;
        }

        var state = await db.Set<SyncStateRecord>().FirstOrDefaultAsync(s => s.Key == PositionKey, cancellationToken).ConfigureAwait(false);
        var text = position.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (state is null)
        {
            db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = PositionKey, Value = text });
        }
        else
        {
            state.Value = text;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<long> PositionAsync(CancellationToken cancellationToken) =>
        await db.Set<SyncStateRecord>().AsNoTracking().Where(s => s.Key == PositionKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } text
            ? long.Parse(text, System.Globalization.CultureInfo.InvariantCulture)
            : 0;
}

/// <summary>Holds this device's identity once it is loaded or made, and turns change logging on with it.</summary>
public sealed class SyncConnection : ISyncConnection
{
    private readonly SyncIdentityFile? _file;
    private readonly SyncSwitch _sync;
    private SyncIdentity? _identity;

    /// <summary>Loads the identity at once, so changes are logged from the first save after start.</summary>
    public SyncConnection(SyncIdentityFile? file, SyncSwitch sync)
    {
        (_file, _sync) = (file, sync);
        _identity = file?.TryLoad();
        sync.IsOn = _identity is not null;
    }

    /// <summary>False where identities cannot be kept safely (outside Windows for now).</summary>
    public bool IsAvailable => _file is not null;

    public SyncIdentity? Identity => _identity;

    SyncAccount? ISyncConnection.Account => _identity is { } identity ? new SyncAccount(identity.Username, identity.LoginReady) : null;

    public void Connect(SyncIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        (_file ?? throw new InvalidOperationException("Sync is not available on this system.")).Save(identity);
        _identity = identity;
        _sync.IsOn = true;
    }

    public void Disconnect()
    {
        _file?.Delete();
        _identity = null;
        _sync.IsOn = false;
    }
}

/// <summary>Connecting a device: making the family (first device) or joining it with password, recovery secret and code.</summary>
public sealed class RelaySetup(HttpClient http, SyncConnection connection, SyncSnapshot snapshot, TimeProvider time) : IFamilySetup
{
    /// <summary>
    /// The first device: makes the family on the relay, sets up the password login and starts the authenticator.
    /// The recovery secret is returned once, to be written down; it is needed with the password on any new device.
    /// </summary>
    public async Task<FamilyCreated> CreateFamilyAsync(string username, string password, CancellationToken cancellationToken)
    {
        var familyId = Guid.NewGuid();
        var keys = new KeyRing(MemberKeys.Generate(), [SpaceKey.Generate()]);
        var device = MemberKeys.Generate();
        var relay = new RelayClient(http, device, familyId, time);
        await relay.CreateFamilyAsync(cancellationToken).ConfigureAwait(false);
        await relay.AddMemberKeyAsync(keys.Member.Public, cancellationToken).ConfigureAwait(false); // the member signs the changes

        connection.Connect(new SyncIdentity(familyId, string.Empty, keys, device, LoginReady: false));
        var created = await SetUpLoginAsync(username, password, cancellationToken).ConfigureAwait(false);
        await snapshot.TakeOnceAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }

    /// <summary>
    /// The member's password login: the first device sets it up when making the family, an invited member right after
    /// joining. The recovery secret is returned once, to be written down; the authenticator starts here.
    /// </summary>
    public async Task<FamilyCreated> SetUpLoginAsync(string username, string password, CancellationToken cancellationToken)
    {
        var identity = connection.Identity ?? throw new InvalidOperationException("This device is not connected.");
        var secret = RecoverySecret.Generate();
        var kdf = KdfParameters.NewDefault();
        var setup = await Task.Run(() =>
        {
            using var passwordKeys = PasswordKeys.Derive(password, secret, kdf); // Argon2id: a second or two
            return passwordKeys.SetupFor(username, kdf, identity.Keys);
        }, cancellationToken).ConfigureAwait(false);
        var relay = new RelayClient(http, identity.Device, identity.FamilyId, time);
        await relay.SetUpLoginAsync(setup, cancellationToken).ConfigureAwait(false);
        var totp = await relay.StartTotpAsync(username, cancellationToken).ConfigureAwait(false);
        connection.Connect(identity with { Username = Srp.NormalizeUsername(username), LoginReady = false });
        return new FamilyCreated(secret, totp);
    }

    /// <summary>A new authenticator secret, when the first one was not confirmed (the window was closed, the phone lost).</summary>
    public Task<TotpSetupResponse> StartAuthenticatorAsync(CancellationToken cancellationToken)
    {
        var identity = connection.Identity ?? throw new InvalidOperationException("This device is not connected.");
        return new RelayClient(http, identity.Device, identity.FamilyId, time).StartTotpAsync(identity.Username, cancellationToken);
    }

    /// <summary>The first code from the authenticator app; after it, other devices can join.</summary>
    public async Task ConfirmAuthenticatorAsync(string code, CancellationToken cancellationToken)
    {
        var identity = connection.Identity ?? throw new InvalidOperationException("This device is not connected.");
        await new RelayClient(http, identity.Device, identity.FamilyId, time).ConfirmTotpAsync(identity.Username, code, cancellationToken).ConfigureAwait(false);
        connection.Connect(identity with { LoginReady = true });
    }

    /// <summary>
    /// Deletes the whole family from the relay (every member's devices, logins and the stored changes) and disconnects
    /// this device. The data on the devices stays; the others find they are no longer let in.
    /// </summary>
    public async Task DeleteFamilyAsync(CancellationToken cancellationToken)
    {
        var identity = connection.Identity ?? throw new InvalidOperationException("This device is not connected.");
        await new RelayClient(http, identity.Device, identity.FamilyId, time).DeleteFamilyAsync(cancellationToken).ConfigureAwait(false);
        connection.Disconnect();
    }

    /// <summary>Another device of the family: only into an empty database, so nothing is doubled.</summary>
    /// <exception cref="InvalidOperationException">This database already has data.</exception>
    public async Task JoinAsync(string username, string password, RecoverySecret secret, string code, CancellationToken cancellationToken)
    {
        if (!await snapshot.IsEmptyAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("This database already has data.");
        }

        var device = MemberKeys.Generate();
        var signedIn = await new PasswordLoginClient(http, device, time).SignInAsync(username, password, secret, code, cancellationToken).ConfigureAwait(false);
        connection.Connect(new SyncIdentity(signedIn.FamilyId, Srp.NormalizeUsername(username), signedIn.Keys, device, LoginReady: true));
        await snapshot.MarkTakenAsync(cancellationToken).ConfigureAwait(false); // the family's copy comes from the relay
    }

    async Task<NewLogin> IFamilySetup.CreateFamilyAsync(string username, string password, CancellationToken cancellationToken) =>
        (await CreateFamilyAsync(username, password, cancellationToken).ConfigureAwait(false)).ToNewLogin();

    async Task<NewLogin> IFamilySetup.SetUpLoginAsync(string username, string password, CancellationToken cancellationToken) =>
        (await SetUpLoginAsync(username, password, cancellationToken).ConfigureAwait(false)).ToNewLogin();

    async Task<AuthenticatorSetup> IFamilySetup.StartAuthenticatorAsync(CancellationToken cancellationToken) =>
        (await StartAuthenticatorAsync(cancellationToken).ConfigureAwait(false)).ToAuthenticatorSetup();

    Task IFamilySetup.JoinAsync(string username, string password, string recoveryKitText, string code, CancellationToken cancellationToken) =>
        JoinAsync(username, password, RecoverySecret.Parse(recoveryKitText), code, cancellationToken);
}

/// <param name="RecoverySecret">Shown once, to be written down.</param>
public sealed record FamilyCreated(RecoverySecret RecoverySecret, TotpSetupResponse Authenticator)
{
    public NewLogin ToNewLogin() => new(RecoverySecret.ToKitText(), Authenticator.ToAuthenticatorSetup());
}

/// <summary>The HTTP client for the relay, as its own type so it is not mistaken for any other HttpClient.</summary>
/// <param name="Handler">For tests: how the notification connection reaches an in-memory relay.</param>
public sealed record RelayHttp(HttpClient Client, Func<HttpMessageHandler>? Handler = null);
