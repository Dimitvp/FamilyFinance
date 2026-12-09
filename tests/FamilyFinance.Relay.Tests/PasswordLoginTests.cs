using System.Net;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OtpNet;

namespace FamilyFinance.Relay.Tests;

/// <summary>A new device signs in with password + recovery secret + authenticator code, over real HTTP.</summary>
public abstract class PasswordLoginTests : IDisposable
{
    private const string Username = "Ivan@Example.com";
    private const string Password = "дълга парола за тест";

    // The lightest settings the relay accepts, to keep the tests quick.
    private static readonly KdfParameters Kdf = KdfParameters.NewDefault() with { Passes = 1, MemoryKiB = 19 * 1024 };

    private readonly RelayStore _store;
    private readonly MovingTime _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Guid _family = Guid.NewGuid();
    private readonly MemberKeys _ivan = MemberKeys.Generate();
    private readonly MemberKeys _laptop = MemberKeys.Generate();
    private readonly RecoverySecret _secret = RecoverySecret.Generate();
    private readonly SpaceKey _space = SpaceKey.Generate();

    protected PasswordLoginTests(RelayStore store)
    {
        _store = store;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            store.Configure(web);
            web.UseSetting("Relay:LoginsPerMinute", "1000");
            web.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_time)));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        _ivan.Dispose();
        _laptop.Dispose();
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task ANewDevice_SignsIn_GetsTheMembersKeys_AndJoinsTheFamily()
    {
        var totp = await SetUpLoginAsync();

        var signedIn = await SignInAsync(Password, _secret, Code(totp));

        Assert.Equal(_family, signedIn.FamilyId);
        Assert.Equal(_ivan.Public.SigningKey, signedIn.Keys.Member.Public.SigningKey);
        Assert.Equal(_space.Id, Assert.Single(signedIn.Keys.Spaces).Id);
        var laptop = new RelayClient(_factory.CreateClient(), _laptop, _family, _time);
        Assert.Empty((await laptop.PullAsync(0, default)).Batches); // the laptop's own key now reads the family's stream
    }

    [Fact]
    public async Task WithoutAConfirmedAuthenticator_PasswordLoginDoesNotWork()
    {
        var ivan = await CreateFamilyAsync();
        using (var keys = PasswordKeys.Derive(Password, _secret, Kdf))
        {
            await ivan.SetUpLoginAsync(keys.SetupFor(Username, Kdf, new KeyRing(_ivan, [_space])), default);
        }

        await ivan.StartTotpAsync(Username, default); // started, never confirmed

        await AssertRefusedAsync(SignInAsync(Password, _secret, "000000"));
    }

    [Fact]
    public async Task AWrongPassword_RecoverySecret_OrCode_IsRefused_AndACodeWorksOnlyOnce()
    {
        var totp = await SetUpLoginAsync();

        await AssertRefusedAsync(SignInAsync("друга парола", _secret, Code(totp)));
        await AssertRefusedAsync(SignInAsync(Password, RecoverySecret.Generate(), Code(totp)));
        await AssertRefusedAsync(SignInAsync(Password, _secret, WrongCode(totp)));

        var code = Code(totp);
        await SignInAsync(Password, _secret, code);
        await AssertRefusedAsync(SignInAsync(Password, _secret, code)); // seen once already
    }

    [Fact]
    public async Task FiveWrongTries_LockTheLogin_ForAQuarterOfAnHour()
    {
        var totp = await SetUpLoginAsync();
        for (var i = 0; i < PasswordLoginEndpoints.MaxFailedAttempts; i++)
        {
            await AssertRefusedAsync(SignInAsync("грешна", _secret, Code(totp)));
        }

        await AssertRefusedAsync(SignInAsync(Password, _secret, Code(totp))); // right this time, but locked

        _time.Advance(PasswordLoginEndpoints.LockFor);
        Assert.Equal(_family, (await SignInAsync(Password, _secret, Code(totp))).FamilyId);
    }

    [Fact]
    public async Task AnUnknownUsername_LooksLikeARealOne_AndFails()
    {
        await SetUpLoginAsync();
        var anonymous = new RelayClient(_factory.CreateClient(), _laptop, Guid.Empty, _time);

        var real = await anonymous.SendAsync<LoginStartResponse>(HttpMethod.Post, "/v1/login/start", new LoginStartRequest(Username), default);
        var first = await anonymous.SendAsync<LoginStartResponse>(HttpMethod.Post, "/v1/login/start", new LoginStartRequest("nobody@example.com"), default);
        var again = await anonymous.SendAsync<LoginStartResponse>(HttpMethod.Post, "/v1/login/start", new LoginStartRequest("NOBODY@example.com "), default);

        Assert.Equal(first.SrpSalt, again.SrpSalt);
        Assert.Equal(first.Kdf.Salt, again.Kdf.Salt);
        Assert.Equal(Convert.FromBase64String(real.SrpSalt).Length, Convert.FromBase64String(first.SrpSalt).Length);
        await AssertRefusedAsync(new PasswordLoginClient(_factory.CreateClient(), _laptop, _time).SignInAsync("nobody@example.com", Password, _secret, "123456", default));
    }

    [Fact]
    public async Task OnlyTheFamilysDevices_SetUpItsLogins_AndAUsernameBelongsToOneFamily()
    {
        await SetUpLoginAsync();
        using var keys = PasswordKeys.Derive(Password, _secret, Kdf);

        var stranger = new RelayClient(_factory.CreateClient(), _laptop, _family, _time);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => stranger.SetUpLoginAsync(keys.SetupFor(Username, Kdf, new KeyRing(_laptop, [_space])), default))).Status);

        var otherFamily = new RelayClient(_factory.CreateClient(), _laptop, Guid.NewGuid(), _time);
        await otherFamily.CreateFamilyAsync(default);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<RelayException>(() => otherFamily.SetUpLoginAsync(keys.SetupFor(Username, Kdf, new KeyRing(_laptop, [_space])), default))).Status);
    }

    [Fact]
    public async Task ARemovedLogin_CannotBringInANewDevice_AndOnlyTheFamilyRemovesIt()
    {
        var totp = await SetUpLoginAsync();
        var stranger = new RelayClient(_factory.CreateClient(), _laptop, _family, _time);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => stranger.RemoveLoginAsync(Username, default))).Status);

        await new RelayClient(_factory.CreateClient(), _ivan, _family, _time).RemoveLoginAsync(Username, default);

        await AssertRefusedAsync(SignInAsync(Password, _secret, Code(totp)));
    }

    [Fact]
    public void TheClient_RejectsARelayThatCannotProveItKnowsTheLogin()
    {
        var loginKey = new byte[32];
        var salt = new byte[Srp.SaltSize];
        var server = new Org.BouncyCastle.Crypto.Agreement.Srp.Srp6Server();
        server.Init(Srp.Group, new Org.BouncyCastle.Math.BigInteger(1, Srp.Verifier("a", [1, 2, 3], salt)), new Org.BouncyCastle.Crypto.Digests.Sha256Digest(), new Org.BouncyCastle.Security.SecureRandom());
        var b = Srp.ToText(server.GenerateServerCredentials());

        var (a, m1, verifyServer) = Srp.Respond("a", loginKey, salt, b); // the client's key differs from the verifier's
        server.CalculateSecret(Srp.FromText(a));

        Assert.False(server.VerifyClientEvidenceMessage(Srp.FromText(m1)));
        Assert.False(verifyServer(Srp.ToText(new Org.BouncyCastle.Math.BigInteger(1, new byte[] { 42 }))));
    }

    private async Task<RelayClient> CreateFamilyAsync()
    {
        var ivan = new RelayClient(_factory.CreateClient(), _ivan, _family, _time);
        await ivan.CreateFamilyAsync(default);
        return ivan;
    }

    /// <summary>Ivan's phone sets up his login and the authenticator app; returns the app's secret.</summary>
    private async Task<byte[]> SetUpLoginAsync()
    {
        var ivan = await CreateFamilyAsync();
        using (var keys = PasswordKeys.Derive(Password, _secret, Kdf))
        {
            await ivan.SetUpLoginAsync(keys.SetupFor(Username, Kdf, new KeyRing(_ivan, [_space])), default);
        }

        var totp = await ivan.StartTotpAsync(Username, default);
        Assert.StartsWith("otpauth://totp/FamilyFinance%3Aivan%40example.com?secret=", totp.Uri, StringComparison.Ordinal);
        var secret = Base32Encoding.ToBytes(totp.Secret);
        await ivan.ConfirmTotpAsync(Username, Code(secret), default);
        _time.Advance(TimeSpan.FromSeconds(30)); // the next code is a new one
        return secret;
    }

    private async Task<SignedIn> SignInAsync(string password, RecoverySecret secret, string code)
    {
        try
        {
            return await new PasswordLoginClient(_factory.CreateClient(), _laptop, _time).SignInAsync(Username, password, secret, code, default);
        }
        finally
        {
            _time.Advance(TimeSpan.FromSeconds(30));
        }
    }

    private string Code(byte[] totpSecret) => new Totp(totpSecret).ComputeTotp(_time.GetUtcNow().UtcDateTime);

    private string WrongCode(byte[] totpSecret) => ((int.Parse(Code(totpSecret), System.Globalization.CultureInfo.InvariantCulture) + 1) % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task AssertRefusedAsync(Task signIn) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<RelayException>(() => signIn)).Status);

    private sealed class MovingTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}

public sealed class PasswordLoginOnSqliteTests() : PasswordLoginTests(RelayStore.Sqlite());

[Trait("Needs", "PostgreSql")]
public sealed class PasswordLoginOnPostgreSqlTests() : PasswordLoginTests(RelayStore.PostgreSql());
