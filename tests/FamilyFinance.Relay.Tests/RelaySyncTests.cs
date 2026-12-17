using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Sync;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Persistence.Encryption;
using FamilyFinance.Infrastructure.Relay;
using FamilyFinance.Infrastructure.Sync;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OtpNet;

namespace FamilyFinance.Relay.Tests;

/// <summary>
/// The family's devices - a computer, phones - each with its own database and services as the app has them, kept in
/// step through a real relay: the closest the tests come to people using the app on several devices at once.
/// </summary>
public abstract partial class RelaySyncTests : IDisposable
{
    private const string Username = "ivan@example.com";
    private const string Password = "дълга парола за тест";

    private readonly string _folder = Directory.CreateTempSubdirectory("ff-relaysync-").FullName;
    private readonly MovingTime _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Program> _relay;
    private readonly RelayStore _store;

    protected RelaySyncTests(RelayStore store)
    {
        _store = store;
        _relay = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            store.Configure(web);
            web.UseSetting("Relay:LoginsPerMinute", "1000");
            web.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_time)));
        });
    }

    public void Dispose()
    {
        _relay.Dispose();
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task TheSecondComputer_GetsEverything_AndTheirEditsMeet()
    {
        await using var desktop = await ComputerAsync("desktop");
        var accountId = Guid.NewGuid();
        await desktop.WriteAsync(db => { db.Add(new Account(accountId, "Заплатна", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(100m))); });

        var created = await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await desktop.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        Assert.True((await desktop.SyncAsync()).Published > 0); // the existing data went out as the first copy

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var laptop = await ComputerAsync("laptop");
        await laptop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, RecoverySecret.Parse(created.RecoverySecret.ToKitText()), Code(authenticator), default));
        await laptop.SyncAsync();
        Assert.Equal("Заплатна", await laptop.ReadAsync(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Name).SingleAsync()));

        await laptop.WriteAsync(async db => (await db.Accounts.SingleAsync(a => a.Id == accountId)).Rename("Заплатна (ДСК)"));
        await laptop.SyncAsync();
        await desktop.SyncAsync();
        Assert.Equal("Заплатна (ДСК)", await desktop.ReadAsync(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Name).SingleAsync()));

        var again = await desktop.SyncAsync(); // nothing new either way
        Assert.Equal((0, 0), (again.Published, again.Pulled.Applied));
    }

    [Fact]
    public async Task AComputerWithItsOwnData_CannotJoin()
    {
        await using var desktop = await ComputerAsync("desktop");
        var created = await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await desktop.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));

        await using var laptop = await ComputerAsync("laptop");
        await laptop.WriteAsync(db => { db.Add(new Account(Guid.NewGuid(), "Своя", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });
        _time.Advance(TimeSpan.FromSeconds(30));

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => laptop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default)));
        Assert.Contains("already has data", refused.Message, StringComparison.Ordinal);
        Assert.Null(laptop.Services.GetRequiredService<SyncConnection>().Identity);
    }

    [Fact]
    public async Task AnInvitedMember_ComparesTheSafetyCode_Joins_AndBothSeeEachOthersChanges()
    {
        await using var ivan = await ComputerAsync("ivan");
        var ivansAccount = Guid.NewGuid();
        await ivan.WriteAsync(db => { db.Add(new Account(ivansAccount, "Заплатна", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(10m))); });
        await ivan.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        await ivan.SyncAsync();
        var code = await ivan.RunAsync<MemberInvitations, string>(i => i.InviteAsync(default));

        await using var maria = await ComputerAsync("maria");
        var joining = await maria.RunAsync<MemberInvitations, JoinInProgress>(i => i.StartJoinAsync(code, default));
        var waiting = Assert.Single(await ivan.RunAsync<MemberInvitations, IReadOnlyList<InviteeWaiting>>(i => i.WaitingAsync(default)));
        Assert.Equal(waiting.SafetyCode, joining.SafetyCode); // what the two compare in person
        Assert.False(await maria.RunAsync<MemberInvitations, bool>(i => i.FinishJoinAsync(default))); // not accepted yet

        await ivan.RunAsync<MemberInvitations>(i => i.AcceptAsync(waiting, default));
        Assert.True(await maria.RunAsync<MemberInvitations, bool>(i => i.FinishJoinAsync(default)));
        await maria.SyncAsync();
        Assert.Equal("Заплатна", await maria.ReadAsync(db => db.Accounts.Where(a => a.Id == ivansAccount).Select(a => a.Name).SingleAsync()));

        var mariasAccount = Guid.NewGuid();
        await maria.WriteAsync(db => { db.Add(new Account(mariasAccount, "Revolut", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });
        await maria.SyncAsync();
        await ivan.SyncAsync();
        Assert.Equal("Revolut", await ivan.ReadAsync(db => db.Accounts.Where(a => a.Id == mariasAccount).Select(a => a.Name).SingleAsync()));

        // Maria's own login, so she can add her own devices later.
        var hers = await maria.RunAsync<RelaySetup, FamilyCreated>(s => s.SetUpLoginAsync("maria@example.com", "още една дълга парола", default));
        Assert.Equal("maria@example.com", maria.Services.GetRequiredService<SyncConnection>().Identity!.Username);
        Assert.StartsWith("FF1-", hers.RecoverySecret.ToKitText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APrivateAccount_ReachesOnlyItsOwnersDevices_UntilItIsShared()
    {
        await using var ivan = await ComputerAsync("ivan");
        var (shared, mine, transfer, own) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await ivan.WriteAsync(db =>
        {
            db.Add(new Account(shared, "Обща", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(0m)));
            var account = new Account(mine, "Лична", AccountType.Brokerage, Currency.Eur, Ownership.Shared, Money.Eur(0m));
            account.MarkAsPrivate(true);
            db.Add(account);
            db.Add(Transaction.Transfer(transfer, at, Money.Eur(100m), shared, mine, Ownership.Shared));
            db.Add(Transaction.Adjustment(own, at, Money.Eur(5m), mine, Ownership.Shared));
        });
        var created = await ivan.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await ivan.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        await ivan.SyncAsync();

        await using var maria = await JoinByInvitationAsync(ivan, "maria");
        await maria.SyncAsync();
        Assert.Equal(["Обща"], await maria.ReadAsync(db => db.Accounts.Select(a => a.Name).ToListAsync()));
        Assert.Equal(0, await maria.ReadAsync(db => db.Transactions.CountAsync())); // the transfer touches the private account

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var laptop = await ComputerAsync("laptop");
        await laptop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await laptop.SyncAsync();
        Assert.Equal(2, await laptop.ReadAsync(db => db.Accounts.CountAsync())); // Ivan's own devices get everything
        Assert.Equal(2, await laptop.ReadAsync(db => db.Transactions.CountAsync()));

        await ivan.WriteAsync(async db => (await db.Accounts.SingleAsync(a => a.Id == mine)).MarkAsPrivate(false));
        await ivan.SyncAsync();
        await maria.SyncAsync();
        Assert.Equal(2, await maria.ReadAsync(db => db.Accounts.CountAsync()));
        Assert.Equal(2, await maria.ReadAsync(db => db.Transactions.CountAsync()));
    }

    [Fact]
    public void APrivateSpaceKey_BelongsToItsMember_AndIsTheSameOnEveryDevice()
    {
        using var ivan = MemberKeys.Generate();
        using var maria = MemberKeys.Generate();
        var wrapping = new byte[32];
        using var again = MemberKeys.Unwrap(wrapping, ivan.WrapWith(wrapping));

        Assert.Equal(ivan.PrivateSpaceKey().Id, again.PrivateSpaceKey().Id);
        Assert.NotEqual(ivan.PrivateSpaceKey().Id, maria.PrivateSpaceKey().Id);
        var sealedChanges = ChangeSealing.Seal([new ChangeEvent("T", "[1]", "C", "1", new HlcTimestamp(1, 0, "d"))], ivan.PrivateSpaceKey(), Guid.NewGuid(), Guid.NewGuid(), 1, ivan);
        Assert.Single(ChangeSealing.Open(sealedChanges, again.PrivateSpaceKey(), _ => true));
    }

    [Fact]
    public async Task AnOpenApp_HearsAtOnce_WhenAnotherDeviceSendsChanges()
    {
        await using var desktop = await ComputerAsync("desktop");
        var created = await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await desktop.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        await desktop.SyncAsync();
        _time.Advance(TimeSpan.FromSeconds(30));
        await using var laptop = await ComputerAsync("laptop");
        await laptop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));

        var notifications = laptop.Services.GetRequiredService<RelayNotifications>();
        var heard = new TaskCompletionSource();
        notifications.Changed += (_, _) => heard.TrySetResult();
        await notifications.EnsureStartedAsync(default);
        Assert.True(notifications.IsListening);

        await desktop.WriteAsync(db => { db.Add(new Account(Guid.NewGuid(), "Нова", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });
        await desktop.SyncAsync();

        await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The laptop's own changes do not wake the laptop: that would only start another round.
        var echoed = new TaskCompletionSource();
        notifications.Changed += (_, _) => echoed.TrySetResult();
        await laptop.WriteAsync(db => { db.Add(new Account(Guid.NewGuid(), "От лаптопа", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });
        await laptop.SyncAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => echoed.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        await notifications.StopAsync();
    }

    [Fact]
    public async Task AnInvitationCode_WorksOnce()
    {
        await using var ivan = await ComputerAsync("ivan");
        await ivan.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var code = await ivan.RunAsync<MemberInvitations, string>(i => i.InviteAsync(default));
        await using var maria = await ComputerAsync("maria");
        await maria.RunAsync<MemberInvitations, JoinInProgress>(i => i.StartJoinAsync(code, default));

        await using var stranger = await ComputerAsync("stranger");
        var refused = await Assert.ThrowsAsync<RelayException>(() => stranger.RunAsync<MemberInvitations, JoinInProgress>(i => i.StartJoinAsync(code, default)));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, refused.Status);
    }

    [Fact]
    public async Task ChangesSignedByAKeyNoMemberVouchedFor_AreIgnored()
    {
        await using var desktop = await ComputerAsync("desktop");
        await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        await desktop.SyncAsync();
        var identity = desktop.Services.GetRequiredService<SyncConnection>().Identity!;

        // As if the relay slipped in a key of its own: a family device, but nobody vouched for it.
        using var intruder = MemberKeys.Generate();
        var relay = new RelayClient(_relay.CreateClient(), identity.Device, identity.FamilyId, _time);
        await relay.AddDeviceAsync(intruder.Public, default);
        var forged = new ChangeEvent("Accounts", Guid.NewGuid().ToString(), "Name", "\"фалшива\"", new HlcTimestamp(_time.GetUtcNow().ToUnixTimeMilliseconds(), 0, "intruder"));
        await relay.PushAsync(ChangeSealing.Seal([forged], identity.FamilyKey, identity.FamilyId, identity.SpaceId, 99, intruder), default);

        var report = await desktop.SyncAsync();
        Assert.Equal(0, report.Pulled.Received);
    }

    [Fact]
    public void TheSafetyCode_ChangesWhenAKeyIsSwapped_AndAnAcceptanceMustBeTheInvitersOwn()
    {
        using var ivan = MemberKeys.Generate();
        using var maria = MemberKeys.Generate();
        using var swapped = MemberKeys.Generate();
        var family = Guid.NewGuid();

        Assert.Equal(InviteCodes.SafetyCode(ivan.Public, maria.Public), InviteCodes.SafetyCode(maria.Public, ivan.Public));
        Assert.NotEqual(InviteCodes.SafetyCode(ivan.Public, maria.Public), InviteCodes.SafetyCode(ivan.Public, swapped.Public));
        Assert.Matches(@"^\d{4} \d{4} \d{4}$", InviteCodes.SafetyCode(ivan.Public, maria.Public));

        var acceptance = InviteAcceptance.Create(family, Guid.NewGuid(), swapped, maria.Public, [SpaceKey.Generate()]);
        Assert.False(acceptance.IsSignedBy(ivan.Public, maria.Public));
        Assert.True(acceptance.IsSignedBy(swapped.Public, maria.Public));
    }

    [Fact]
    public async Task BeforeConnecting_NothingIsLogged()
    {
        await using var desktop = await ComputerAsync("desktop");
        await desktop.WriteAsync(db => { db.Add(new Account(Guid.NewGuid(), "Без връзка", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });

        Assert.Equal(0, await desktop.ReadAsync(db => db.Set<SyncEventRecord>().CountAsync()));
    }

    [Fact]
    public async Task ALostDevice_IsRevokedFromAnother_AndCanNoLongerSync()
    {
        await using var desktop = await ComputerAsync("desktop");
        var created = await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await desktop.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        _time.Advance(TimeSpan.FromSeconds(30));
        await using var phone = await ComputerAsync("phone");
        await phone.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        foreach (var device in new[] { desktop, phone, desktop })
        {
            await device.RunAsync<DeviceRegistry>(r => r.RegisterThisDeviceAsync(default));
            await device.SyncAsync();
        }

        var you = Assert.Single(await desktop.RunAsync<DeviceRegistry, IReadOnlyList<FamilyMemberView>>(r => r.MembersAsync(default)));
        Assert.True(you.IsYou);
        Assert.Equal(Username, you.Username);
        Assert.Equal(["desktop", "phone"], you.Devices.Select(d => d.Name));
        var thisOne = you.Devices.Single(d => d.IsThisDevice);
        await Assert.ThrowsAsync<InvalidOperationException>(() => desktop.RunAsync<DeviceRegistry>(r => r.RevokeDeviceAsync(thisOne.Id, default)));

        await desktop.RunAsync<DeviceRegistry>(r => r.RevokeDeviceAsync(you.Devices.Single(d => d.Name == "phone").Id, default));

        var refused = await Assert.ThrowsAsync<RelayException>(phone.SyncAsync);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, refused.Status);
        Assert.Equal(["desktop"], (await desktop.RunAsync<DeviceRegistry, IReadOnlyList<FamilyMemberView>>(r => r.MembersAsync(default))).Single().Devices.Select(d => d.Name));
        await desktop.SyncAsync(); // the desktop goes on
    }

    [Fact]
    public async Task ARemovedMember_LosesEveryDevice_ButWhatTheyWroteStays()
    {
        await using var ivan = await ComputerAsync("ivan");
        await ivan.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        await ivan.SyncAsync();
        await using var maria = await JoinByInvitationAsync(ivan, "maria");
        await maria.RunAsync<RelaySetup, FamilyCreated>(s => s.SetUpLoginAsync("maria@example.com", "още една дълга парола", default));
        var hers = Guid.NewGuid();
        await maria.WriteAsync(db => { db.Add(new Account(hers, "Revolut", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m))); });
        foreach (var device in new[] { ivan, maria, ivan })
        {
            await device.RunAsync<DeviceRegistry>(r => r.RegisterThisDeviceAsync(default));
            await device.SyncAsync();
        }

        var members = await ivan.RunAsync<DeviceRegistry, IReadOnlyList<FamilyMemberView>>(r => r.MembersAsync(default));
        Assert.Equal([Username, "maria@example.com"], members.Select(m => m.Username));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ivan.RunAsync<DeviceRegistry>(r => r.RemoveMemberAsync(members[0].MemberKey, default)));

        await ivan.RunAsync<DeviceRegistry>(r => r.RemoveMemberAsync(members[1].MemberKey, default));

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(maria.SyncAsync)).Status);
        Assert.Single(await ivan.RunAsync<DeviceRegistry, IReadOnlyList<FamilyMemberView>>(r => r.MembersAsync(default)));
        Assert.Equal("Revolut", await ivan.ReadAsync(db => db.Accounts.Where(a => a.Id == hers).Select(a => a.Name).SingleAsync()));
    }

    [Fact]
    public async Task DeletingTheFamily_DisconnectsThisDevice_AndShutsOutTheOthers_ButKeepsTheData()
    {
        await using var desktop = await ComputerAsync("desktop");
        var accountId = Guid.NewGuid();
        await desktop.WriteAsync(db => { db.Add(new Account(accountId, "Заплатна", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(1m))); });
        await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        await desktop.SyncAsync();
        await using var maria = await JoinByInvitationAsync(desktop, "maria");
        await maria.SyncAsync();

        await desktop.RunAsync<RelaySetup>(s => s.DeleteFamilyAsync(default));

        Assert.Null(desktop.Services.GetRequiredService<SyncConnection>().Identity);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<RelayException>(maria.SyncAsync)).Status);
        Assert.Equal("Заплатна", await desktop.ReadAsync(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Name).SingleAsync()));
        Assert.Equal("Заплатна", await maria.ReadAsync(db => db.Accounts.Where(a => a.Id == accountId).Select(a => a.Name).SingleAsync()));
    }

    [Fact]
    public async Task APhotoTakenOnOneDevice_IsBroughtToTheOther_AndLeavesTheServerWhenRemoved()
    {
        await using var phone = await ComputerAsync("phone");
        var (account, payment) = (Guid.NewGuid(), Guid.NewGuid());
        await phone.WriteAsync(db =>
        {
            db.Add(new Account(account, "Карта", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m)));
            db.Add(Transaction.Adjustment(payment, new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), Money.Eur(-12m), account, Ownership.Shared));
        });
        var created = await phone.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await phone.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        var photo = Path.Combine(_folder, "бон.jpg");
        var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes((FilePart.PlainBytes * 2) + 1000); // three parts
        await File.WriteAllBytesAsync(photo, content);
        var key = await phone.RunAsync<AttachmentService, string>(a => a.AttachAsync(payment, photo, default));

        var shared = await phone.RunAsync<AttachmentCopies, ShareReport>(c => c.ShareAsync(TimeSpan.FromMinutes(1), default));
        Assert.Equal((1, 0), (shared.Uploaded, shared.Left));
        Assert.Equal(0, (await phone.RunAsync<AttachmentCopies, ShareReport>(c => c.ShareAsync(TimeSpan.FromMinutes(1), default))).Uploaded); // once
        await phone.SyncAsync();

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var desktop = await ComputerAsync("desktop");
        await desktop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await desktop.SyncAsync();
        var store = desktop.Services.GetRequiredService<FamilyFinance.Application.Abstractions.IAttachmentStore>();
        Assert.False(store.Exists(key)); // only when shown
        Assert.Contains(key, await desktop.RunAsync<IAttachmentCopies, IReadOnlySet<string>>(c => c.FetchAsync([key], default)));
        Assert.Equal(content, await File.ReadAllBytesAsync(store.PathOf(key)!));
        Assert.Equal(0, (await desktop.RunAsync<AttachmentCopies, ShareReport>(c => c.ShareAsync(TimeSpan.FromMinutes(1), default))).Uploaded); // already shared

        await desktop.RunAsync<AttachmentService>(a => a.DetachAsync(payment, key, default));
        Assert.Equal(1, (await desktop.RunAsync<AttachmentCopies, ShareReport>(c => c.ShareAsync(TimeSpan.FromMinutes(1), default))).Removed);
        Assert.Equal(0, await RelayFilePartsAsync());
        await desktop.SyncAsync();
        await phone.SyncAsync();
        Assert.Equal(0, await phone.ReadAsync(db => db.Set<AttachmentCopy>().CountAsync()));
    }

    [Fact]
    public async Task ThePhotoOfAPrivatePayment_OpensOnlyOnItsOwnersDevices()
    {
        await using var ivan = await ComputerAsync("ivan");
        var (mine, payment) = (Guid.NewGuid(), Guid.NewGuid());
        await ivan.WriteAsync(db =>
        {
            db.Add(new Account(Guid.NewGuid(), "Обща", AccountType.BankCurrent, Currency.Eur, Ownership.Shared, Money.Eur(0m)));
            var account = new Account(mine, "Лична", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
            account.MarkAsPrivate(true);
            db.Add(account);
            db.Add(Transaction.Adjustment(payment, new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), Money.Eur(-3m), mine, Ownership.Shared));
        });
        var created = await ivan.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await ivan.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        var photo = Path.Combine(_folder, "лично.jpg");
        await File.WriteAllBytesAsync(photo, [1, 2, 3]);
        var key = await ivan.RunAsync<AttachmentService, string>(a => a.AttachAsync(payment, photo, default));
        await ivan.RunAsync<AttachmentCopies, ShareReport>(c => c.ShareAsync(TimeSpan.FromMinutes(1), default));
        await ivan.SyncAsync();

        await using var maria = await JoinByInvitationAsync(ivan, "maria");
        await maria.SyncAsync();
        Assert.Equal(0, await maria.ReadAsync(db => db.Set<AttachmentCopy>().CountAsync())); // no key, so nothing to open
        Assert.Empty(await maria.RunAsync<IAttachmentCopies, IReadOnlySet<string>>(c => c.FetchAsync([key], default)));

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var laptop = await ComputerAsync("laptop");
        await laptop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await laptop.SyncAsync();
        Assert.Contains(key, await laptop.RunAsync<IAttachmentCopies, IReadOnlySet<string>>(c => c.FetchAsync([key], default)));
    }

    [Fact]
    public async Task ShoppingGroupsMadeOnThePhone_ReachTheComputer()
    {
        await using var phone = await ComputerAsync("phone");
        var created = await phone.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await phone.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        var list = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, Guid>(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var cabbage = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, Guid>(s => s.AddItemAsync(list, "зеле", null, default));
        await phone.SyncAsync();

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var desktop = await ComputerAsync("desktop");
        await desktop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await desktop.SyncAsync();

        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingGroupService, int>(g => g.AddUsualAsync(default));
        var greens = (await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingGroupService, IReadOnlyList<FamilyFinance.Application.Shopping.ShoppingGroupView>>(g => g.ListAsync(default)))[0].Id;
        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService>(s => s.SetGroupAsync(list, cabbage, greens, default));
        await phone.SyncAsync();
        await desktop.SyncAsync();

        var lists = await desktop.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, IReadOnlyList<FamilyFinance.Application.Shopping.ShoppingListView>>(s => s.ListAsync(FamilyFinance.Application.Queries.OwnerFilter.Everyone, default));
        Assert.Equal(6, (await desktop.RunAsync<FamilyFinance.Application.Shopping.ShoppingGroupService, IReadOnlyList<FamilyFinance.Application.Shopping.ShoppingGroupView>>(g => g.ListAsync(default))).Count);
        Assert.Equal(greens, lists.SelectMany(l => l.Items).Single(i => i.Id == cabbage).GroupId);
    }

    [Fact]
    public async Task AFieldAVersionCouldNotWriteYet_IsFilledFromTheLogAfterTheUpdate()
    {
        await using var phone = await ComputerAsync("phone");
        var created = await phone.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await phone.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingGroupService, int>(g => g.AddUsualAsync(default));
        var groups = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingGroupService, IReadOnlyList<FamilyFinance.Application.Shopping.ShoppingGroupView>>(g => g.ListAsync(default));
        var list = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, Guid>(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var cabbage = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, Guid>(s => s.AddItemAsync(list, "зеле", null, default));
        var soap = await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, Guid>(s => s.AddItemAsync(list, "сапун", null, default));
        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService>(s => s.SetGroupAsync(list, cabbage, groups[0].Id, default));
        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService>(s => s.SetGroupAsync(list, soap, groups[5].Id, default));
        await phone.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService>(s => s.SetGroupAsync(list, soap, null, default)); // then among "Други"
        await phone.SyncAsync();

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var desktop = await ComputerAsync("desktop");
        await desktop.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await desktop.SyncAsync();

        // As on a computer that received the change before it knew the column: the row is there, the field empty.
        await desktop.WriteAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE ShoppingItems SET GroupId = NULL");
            await db.Database.ExecuteSqlRawAsync("DELETE FROM SyncState WHERE Key = 'sync.schema'");
        });
        await desktop.SyncAsync(); // the first sync of the updated version

        var items = (await desktop.RunAsync<FamilyFinance.Application.Shopping.ShoppingListService, IReadOnlyList<FamilyFinance.Application.Shopping.ShoppingListView>>(s => s.ListAsync(FamilyFinance.Application.Queries.OwnerFilter.Everyone, default)))
            .SelectMany(l => l.Items).ToDictionary(i => i.Id);
        Assert.Equal(groups[0].Id, items[cabbage].GroupId);
        Assert.Null(items[soap].GroupId); // its latest logged value is empty
    }

    [Fact]
    public async Task APaymentEnteredOnThePhone_ShowsInTheComputersBalance()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var card = await desktop.RunAsync<FamilyFinance.Application.Accounts.AccountService, Guid>(a => a.CreateAsync(
                new FamilyFinance.Application.Accounts.AccountInput("Карта", AccountType.Card, "EUR", null, 100m, false), default));
            await desktop.SyncAsync();
            await phone.SyncAsync();

            await phone.RunAsync<FamilyFinance.Application.Transactions.TransactionService, Guid>(t => t.CreateAsync(
                new FamilyFinance.Application.Transactions.TransactionInput(TransactionKind.BalanceAdjustment, _time.GetUtcNow(), -12.40m, card, null, null, null, null, "Кафе", null), default));
            await phone.SyncAsync();
            await desktop.SyncAsync();

            var balances = await desktop.RunAsync<FamilyFinance.Application.Queries.IAccountQueries, IReadOnlyList<FamilyFinance.Application.Queries.AccountBalance>>(
                q => q.GetBalancesAsync(FamilyFinance.Application.Queries.OwnerFilter.Everyone, default));
            Assert.Equal(87.60m, balances.Single(b => b.Id == card).Balance);
        }
    }

    [Fact]
    public async Task APaymentThePhoneSkippedBeforeTheFix_ArrivesAfterTheUpdate()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var card = await desktop.RunAsync<FamilyFinance.Application.Accounts.AccountService, Guid>(a => a.CreateAsync(
                new FamilyFinance.Application.Accounts.AccountInput("Карта", AccountType.Card, "EUR", null, 100m, false), default));
            await desktop.SyncAsync();
            await phone.SyncAsync();
            await desktop.RunAsync<FamilyFinance.Application.Transactions.TransactionService, Guid>(t => t.CreateAsync(
                new FamilyFinance.Application.Transactions.TransactionInput(TransactionKind.BalanceAdjustment, _time.GetUtcNow(), -83.68m, card, null, null, null, null, "Пазар", null), default));
            await desktop.SyncAsync();

            // The phone as an older version left it: its position already past the payment's batch, the payment not there.
            long end;
            using (var scope = _relay.Services.CreateScope())
            {
                end = await scope.ServiceProvider.GetRequiredService<RelayDbContext>().Batches.MaxAsync(b => b.Position);
            }

            await phone.WriteAsync(db =>
            {
                db.Set<SyncStateRecord>().RemoveRange(db.Set<SyncStateRecord>().Where(r => r.Key.StartsWith("relay.position")));
                db.Set<SyncStateRecord>().Add(new SyncStateRecord { Key = "relay.position", Value = end.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            });

            await phone.SyncAsync();

            var balances = await phone.RunAsync<FamilyFinance.Application.Queries.IAccountQueries, IReadOnlyList<FamilyFinance.Application.Queries.AccountBalance>>(
                q => q.GetBalancesAsync(FamilyFinance.Application.Queries.OwnerFilter.Everyone, default));
            Assert.Equal(16.32m, balances.Single(b => b.Id == card).Balance);
        }
    }

    [Fact]
    public async Task TwoDevicesThatNameAnAccountTheSame_WhileApart_EndUpWithTheSameAccounts()
    {
        var (desktop, phone) = await DesktopAndPhoneAsync();
        await using (desktop)
        await using (phone)
        {
            var input = new FamilyFinance.Application.Accounts.AccountInput("Спестовна", AccountType.Savings, "EUR", null, 0m, false);
            await desktop.RunAsync<FamilyFinance.Application.Accounts.AccountService, Guid>(a => a.CreateAsync(input, default));
            await phone.RunAsync<FamilyFinance.Application.Accounts.AccountService, Guid>(a => a.CreateAsync(input, default));

            await desktop.SyncAsync();
            await phone.SyncAsync();
            await desktop.SyncAsync();

            var onDesktop = await desktop.ReadAsync(db => db.Accounts.Select(a => a.Id).OrderBy(i => i).ToListAsync());
            var onPhone = await phone.ReadAsync(db => db.Accounts.Select(a => a.Id).OrderBy(i => i).ToListAsync());
            Assert.Equal(onDesktop, onPhone);
            Assert.Equal(2, onDesktop.Count); // neither device's account is lost
        }
    }

    /// <summary>A computer that made the family and a phone of the same member, both in step.</summary>
    private async Task<(Computer Desktop, Computer Phone)> DesktopAndPhoneAsync()
    {
        var desktop = await ComputerAsync("desktop");
        var created = await desktop.RunAsync<RelaySetup, FamilyCreated>(s => s.CreateFamilyAsync(Username, Password, default));
        var authenticator = Base32Encoding.ToBytes(created.Authenticator.Secret);
        await desktop.RunAsync<RelaySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        await desktop.SyncAsync();
        _time.Advance(TimeSpan.FromSeconds(30));
        var phone = await ComputerAsync("phone");
        await phone.RunAsync<RelaySetup>(s => s.JoinAsync(Username, Password, created.RecoverySecret, Code(authenticator), default));
        await phone.SyncAsync();
        return (desktop, phone);
    }

    private async Task<int> RelayFilePartsAsync()
    {
        using var scope = _relay.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<RelayDbContext>().FileParts.CountAsync();
    }

    private async Task<Computer> JoinByInvitationAsync(Computer inviter, string name)
    {
        var code = await inviter.RunAsync<MemberInvitations, string>(i => i.InviteAsync(default));
        var joiner = await ComputerAsync(name);
        await joiner.RunAsync<MemberInvitations, JoinInProgress>(i => i.StartJoinAsync(code, default));
        var waiting = Assert.Single(await inviter.RunAsync<MemberInvitations, IReadOnlyList<InviteeWaiting>>(i => i.WaitingAsync(default)));
        await inviter.RunAsync<MemberInvitations>(i => i.AcceptAsync(waiting, default));
        Assert.True(await joiner.RunAsync<MemberInvitations, bool>(i => i.FinishJoinAsync(default)));
        return joiner;
    }

    private string Code(byte[] secret) => new Totp(secret).ComputeTotp(_time.GetUtcNow().UtcDateTime);

    private async Task<Computer> ComputerAsync(string name)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_time);
        services.AddFamilyFinanceInfrastructure(DatabaseProvider.Sqlite, $"Data Source={Path.Combine(_folder, name + ".db")}", Path.Combine(_folder, name + "-attachments"));
        services.AddFamilyFinanceSync(new Uri("http://relay"), new SyncIdentityFile(Path.Combine(_folder, name + ".identity"), new FakeProtector()), deviceName: name);
        services.Replace(ServiceDescriptor.Singleton(new RelayHttp(_relay.CreateClient(), () => _relay.Server.CreateHandler())));
        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            await DatabaseInitializer.MigrateAsync(scope.ServiceProvider.GetRequiredService<FinanceDbContext>(), default);
        }

        return new Computer(provider);
    }

    private sealed class Computer(ServiceProvider services) : IAsyncDisposable
    {
        public ServiceProvider Services => services;

        public Task WriteAsync(Action<FinanceDbContext> change) => WriteAsync(db =>
        {
            change(db);
            return Task.CompletedTask;
        });

        public async Task WriteAsync(Func<FinanceDbContext, Task> change)
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            await change(db);
            await db.SaveChangesAsync();
        }

        public async Task<T> ReadAsync<T>(Func<FinanceDbContext, Task<T>> read)
        {
            using var scope = services.CreateScope();
            return await read(scope.ServiceProvider.GetRequiredService<FinanceDbContext>());
        }

        public async Task RunAsync<TService>(Func<TService, Task> run)
            where TService : notnull
        {
            using var scope = services.CreateScope();
            await run(scope.ServiceProvider.GetRequiredService<TService>());
        }

        public async Task<TResult> RunAsync<TService, TResult>(Func<TService, Task<TResult>> run)
            where TService : notnull
        {
            using var scope = services.CreateScope();
            return await run(scope.ServiceProvider.GetRequiredService<TService>());
        }

        public async Task<SyncReport> SyncAsync()
        {
            using var scope = services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<SyncService>().SyncAsync(default);
        }

        public ValueTask DisposeAsync() => services.DisposeAsync();
    }

    private sealed class FakeProtector : IKeyProtector
    {
        public byte[] Protect(byte[] secret) => secret;

        public byte[] Unprotect(byte[] protectedSecret) => protectedSecret;
    }

    private sealed class MovingTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}

public sealed class RelaySyncOnSqliteTests() : RelaySyncTests(RelayStore.Sqlite());

[Trait("Needs", "PostgreSql")]
public sealed class RelaySyncOnPostgreSqlTests() : RelaySyncTests(RelayStore.PostgreSql());
