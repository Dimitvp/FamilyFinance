using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Relay.Tests;

/// <summary>
/// The order of a family's stream on PostgreSQL, where a batch gets its position before it is committed: a device
/// must never be able to read a later batch while an earlier one is still being saved, or it skips the earlier one.
/// </summary>
[Trait("Needs", "PostgreSql")]
public sealed class FamilyStreamTests : IDisposable
{
    private readonly RelayStore _store = RelayStore.PostgreSql();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Guid _family = Guid.NewGuid();
    private readonly Guid _space = Guid.NewGuid();
    private readonly MemberKeys _ivan = MemberKeys.Generate();
    private readonly MemberKeys _maria = MemberKeys.Generate();
    private readonly SpaceKey _key = SpaceKey.Generate();

    public FamilyStreamTests() =>
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(_store.Configure);

    public void Dispose()
    {
        _factory.Dispose();
        _ivan.Dispose();
        _maria.Dispose();
        _store.Dispose();
    }

    [Fact]
    public async Task ABatchSentWhileAnotherIsBeingSaved_WaitsForIt_SoReadersSeeThemInOrder()
    {
        var ivan = Client(_ivan);
        await ivan.CreateFamilyAsync(default);
        await ivan.AddDeviceAsync(_maria.Public, default);

        // Ivan's batch has its position but is not committed yet, as when two devices send at the same moment.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RelayDbContext>();
        await using var saving = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({FamilyStream.LockKey(_family)})");
        var sealedFirst = ChangeSealing.Seal(Changes(), _key, _family, _space, 1, _ivan);
        var first = new BatchRecord
        {
            FamilyId = _family, SpaceId = _space, KeyId = sealedFirst.KeyId, Version = sealedFirst.Version, Sequence = 1,
            Signer = Convert.ToBase64String(sealedFirst.Signer), Box = sealedFirst.Box, Signature = sealedFirst.Signature,
        };
        db.Batches.Add(first);
        await db.SaveChangesAsync();

        var second = Client(_maria).PushAsync(ChangeSealing.Seal(Changes(), _key, _family, _space, 2, _maria), default);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(second.IsCompleted); // Maria's batch waits instead of showing up ahead of Ivan's
        Assert.Empty((await Client(_maria).PullAsync(0, default)).Batches);

        await saving.CommitAsync();
        var secondPosition = await second;

        var page = await Client(_maria).PullAsync(0, default);
        Assert.Equal([first.Position, secondPosition], page.Batches.Select(b => b.Position));
    }

    private RelayClient Client(MemberKeys keys) => new(_factory.CreateClient(), keys, _family, TimeProvider.System);

    private static List<ChangeEvent> Changes() =>
        [new("Members", "[\"0f8fad5b-d9cb-469f-a165-70867728950e\"]", "Name", "\"Иван\"", new HlcTimestamp(1_764_700_000_000, 0, "a1"))];
}
