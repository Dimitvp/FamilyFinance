using System.Net;
using System.Net.Http.Json;
using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FamilyFinance.Relay.Tests;

/// <summary>The relay end to end: real HTTP, signed requests, sealed batches it cannot read.</summary>
public abstract class RelayTests : IDisposable
{
    private readonly RelayStore _store;
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Guid _family = Guid.NewGuid();
    private readonly Guid _space = Guid.NewGuid();
    private readonly MemberKeys _ivan = MemberKeys.Generate();
    private readonly MemberKeys _maria = MemberKeys.Generate();
    private readonly MemberKeys _stranger = MemberKeys.Generate();
    private readonly SpaceKey _key = SpaceKey.Generate();

    protected RelayTests(RelayStore store)
    {
        _store = store;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            store.Configure(web);
            web.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_time)));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        _ivan.Dispose();
        _maria.Dispose();
        _stranger.Dispose();
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task AFamilysDevices_ExchangeSealedBatches_ThatOnlyTheyCanOpen()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddDeviceAsync(_maria.Public, default);

        var batch = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan);
        var position = await ivan.PushAsync(batch, default);

        var page = await Client(_maria).PullAsync(0, default);
        var received = Assert.Single(page.Batches);
        Assert.Equal((position, position), (received.Position, page.Last));
        Assert.Equal(Changes(), ChangeSealing.Open(received.ToSealed(), _key, k => k.AsSpan().SequenceEqual(_ivan.Public.SigningKey)));
        Assert.Empty((await Client(_maria).PullAsync(page.Last, default)).Batches);
    }

    [Fact]
    public async Task SendingTheSameBatchAgain_ChangesNothing_ButReusingItsNumber_IsRefused()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        var batch = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan);

        Assert.Equal(await ivan.PushAsync(batch, default), await ivan.PushAsync(batch, default));
        var other = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<RelayException>(() => ivan.PushAsync(other, default))).Status);
        Assert.Single((await ivan.PullAsync(0, default)).Batches);
    }

    [Fact]
    public async Task Strangers_AndRevokedDevices_CannotReadOrWrite()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddDeviceAsync(_maria.Public, default);
        await ivan.RemoveDeviceAsync(_maria.Public, default);

        foreach (var outsider in new[] { _stranger, _maria })
        {
            var client = Client(outsider);
            Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => client.PullAsync(0, default))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => client.PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, 1, outsider), default))).Status);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<RelayException>(() => Client(_stranger).CreateFamilyAsync(default))).Status);
    }

    [Fact]
    public async Task AMembersKey_SignsBatches_ButNeverARequest_AndOnceRevokedNotEvenBatches()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddMemberKeyAsync(_maria.Public, default);

        await ivan.PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _maria), default); // the device sends what the member signed
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => Client(_maria).PullAsync(0, default))).Status); // a lost phone's member key alone reads nothing

        await ivan.RemoveKeyAsync(_maria.Public.SigningKey, default);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => ivan.PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, 2, _maria), default))).Status);
        Assert.Single((await ivan.PullAsync(0, default)).Batches); // what the member wrote before stays
    }

    [Fact]
    public async Task DeletingTheFamily_RemovesEverything_AndOnlyTheFamilyCanDoIt()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddDeviceAsync(_maria.Public, default);
        await ivan.PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan), default);
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => Client(_stranger).DeleteFamilyAsync(default))).Status);

        await Client(_maria).DeleteFamilyAsync(default);

        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => ivan.PullAsync(0, default))).Status);
        await Client(_stranger).CreateFamilyAsync(default); // the id is free again: nothing of the family is left
    }

    [Fact]
    public async Task ThePrivacyPage_IsPublic_WithTheConfiguredContact()
    {
        using var http = _factory.WithWebHostBuilder(web => web.UseSetting("Relay:ContactEmail", "a<b@example.com")).CreateClient();

        var page = await http.GetStringAsync("/privacy");

        Assert.Contains("политика за поверителност", page, StringComparison.Ordinal);
        Assert.Contains("mailto:a&lt;b@example.com", page, StringComparison.Ordinal);
        Assert.DoesNotContain("CONTACT_EMAIL", page, StringComparison.Ordinal);
        Assert.DoesNotContain("CONTACT_EMAIL", PublicPages.Privacy(null), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABatchSignedOutsideTheFamily_OrChanged_OrForAnotherFamily_IsRefused()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddDeviceAsync(_maria.Public, default);
        var good = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan);
        var flipped = good.Box.ToArray();
        flipped[0] ^= 1;

        var byStranger = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _stranger); // signed by a key outside the family
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(() => Client(_maria).PushAsync(byStranger, default))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<RelayException>(() => ivan.PushAsync(good with { Box = flipped }, default))).Status);
        var elsewhere = ChangeSealing.Seal(Changes(), _key, Guid.NewGuid(), _space, 2, _ivan);
        Assert.Equal(HttpStatusCode.BadRequest, (await Assert.ThrowsAsync<RelayException>(() => ivan.PushAsync(elsewhere, default))).Status);
    }

    [Fact]
    public async Task UnsignedOrStaleRequests_AreRefused()
    {
        using var http = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/v1/families", new CreateFamilyRequest(_family))).StatusCode);

        var late = new RelayClient(_factory.CreateClient(), _ivan, _family, new ManualTime(_time.Now.AddMinutes(-10)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<RelayException>(() => late.CreateFamilyAsync(default))).Status);
    }

    [Fact]
    public async Task ALongStream_ComesInPages()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        for (var i = 1; i <= RelayEndpoints.PageSize + 5; i++)
        {
            await ivan.PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, i, _ivan), default);
        }

        var first = await ivan.PullAsync(0, default);
        var second = await ivan.PullAsync(first.Last, default);

        Assert.Equal((RelayEndpoints.PageSize, 5), (first.Batches.Count, second.Batches.Count));
        Assert.Equal(Enumerable.Range(1, RelayEndpoints.PageSize + 5).Select(i => (long)i), first.Batches.Concat(second.Batches).Select(b => b.Sequence));
    }

    private RelayClient Client(MemberKeys keys) => new(_factory.CreateClient(), keys, _family, _time);

    private static List<ChangeEvent> Changes() =>
        [new("Members", "[\"0f8fad5b-d9cb-469f-a165-70867728950e\"]", "Name", "\"Иван\"", new HlcTimestamp(1_764_700_000_000, 0, "a1"))];

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

public sealed class RelayOnSqliteTests() : RelayTests(RelayStore.Sqlite());

[Trait("Needs", "PostgreSql")]
public sealed class RelayOnPostgreSqlTests() : RelayTests(RelayStore.PostgreSql());
