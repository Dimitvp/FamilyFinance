using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Sync;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Two copies of the database ("devices") exchanging their change logs - stage 2 of the sync design.</summary>
public sealed class SyncTests : IAsyncLifetime
{
    private static readonly Currency Eur = new("EUR");
    private readonly Device _a = new(1_000_000);
    private readonly Device _b = new(1_000_000);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ff-sync-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        await _a.InitializeAsync();
        await _b.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _a.DisposeAsync();
        await _b.DisposeAsync();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task Capture_LogsEveryColumnOfANewRow_OnlyTheChangedOnesOfAnEdit_AndATombstoneForADeletion()
    {
        var id = await _a.AddMemberAsync("Иван");
        var created = await _a.LogAsync();
        Assert.Contains(created, e => e.ColumnName == "Name" && e.Value == "\"Иван\"");
        Assert.Contains(created, e => e.ColumnName == "Role" && e.Value == "\"Self\"");
        Assert.Single(created.Select(e => e.Clock).Distinct()); // one tick per save

        await _a.EditAsync<Member>(id, m => m.Rename("Иван П."));
        var edited = (await _a.LogAsync()).Where(e => e.Sequence > created.Max(c => c.Sequence)).ToList();
        Assert.Equal(["Name"], edited.Select(e => e.ColumnName));

        await _a.DeleteAsync<Member>(id);
        var deleted = (await _a.LogAsync()).Where(e => e.Sequence > edited.Max(c => c.Sequence)).ToList();
        Assert.Equal([ChangeEvent.Deleted], deleted.Select(e => e.ColumnName));
    }

    [Fact]
    public async Task ChangesTravelBothWays_ThroughTheSharedFolder()
    {
        var ivan = await _a.AddMemberAsync("Иван");
        var maria = await _b.AddMemberAsync("Мария");

        await SyncAsync(_a);
        await SyncAsync(_b);
        await SyncAsync(_a);

        Assert.Equal(["Иван", "Мария"], await _a.MemberNamesAsync());
        Assert.Equal(["Иван", "Мария"], await _b.MemberNamesAsync());
        Assert.NotEqual(ivan, maria);
    }

    [Fact]
    public async Task ARowWithValueObjects_ArrivesIdentical()
    {
        var accountId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        await using (var db = _a.Context())
        {
            var account = new Account(accountId, "Авариен фонд", AccountType.Savings, Eur, Ownership.Shared, new Money(1234.56m, Eur));
            account.MarkAsEmergencyFund(true);
            db.Accounts.Add(account);
            var goal = new Domain.Goals.Goal(goalId, "Авариен фонд", new Money(10000m, Eur), new DateOnly(2027, 12, 31), Ownership.Shared, DateTimeOffset.UnixEpoch);
            goal.FundFrom([accountId]);
            goal.SetAsideFrom([new Domain.Goals.GoalSetAside(Guid.Empty, new DateOnly(2026, 12, 1), accountId, 75.5m)]);
            goal.ExpectReturn(2.5m);
            db.Goals.Add(goal);
            var receipt = new Receipt(Guid.NewGuid(), "Пример", new DateTimeOffset(2026, 11, 29, 17, 42, 0, TimeSpan.FromHours(2)), new Money(4.47m, Eur), Ownership.Shared);
            receipt.AddLine("Мляко 1 л", 3m, QuantityUnit.Piece, new Money(1.49m, Eur), new Money(4.47m, Eur));
            db.Receipts.Add(receipt);
            await db.SaveChangesAsync();
        }

        await Exchange(_a, _b);

        await using var check = _b.Context();
        var copy = await check.Accounts.SingleAsync(a => a.Id == accountId);
        Assert.Equal(("Авариен фонд", AccountType.Savings, 1234.56m, true), (copy.Name, copy.Type, copy.OpeningBalance.Amount, copy.IsEmergencyFund));
        var goalCopy = await check.Goals.SingleAsync(g => g.Id == goalId);
        Assert.Equal((10000m, new DateOnly(2027, 12, 31), 2.5m), (goalCopy.Target.Amount, goalCopy.By, goalCopy.ExpectedReturnPercent));
        Assert.Equal([accountId], goalCopy.AccountIds);
        Assert.Equal([new Domain.Goals.GoalSetAside(Guid.Empty, new DateOnly(2026, 12, 1), accountId, 75.5m)], goalCopy.SetAsides);
        var copied = await check.Receipts.Include(r => r.Lines).SingleAsync();
        Assert.Equal(new DateTimeOffset(2026, 11, 29, 17, 42, 0, TimeSpan.FromHours(2)), copied.IssuedAt);
        Assert.Equal(("Мляко 1 л", 3m, 4.47m), (copied.Lines.Single().RawName, copied.Lines.Single().Quantity, copied.Lines.Single().LineTotal.Amount));
    }

    [Fact]
    public async Task AnOptionalValueObjectLeftEmpty_ArrivesEmpty()
    {
        var state = new Domain.Pensions.StatePensionData(new DateOnly(2026, 10, 1), 15, 6, 1.3m, 0.98m, 1100m, 1.35m);
        await using (var db = _a.Context())
        {
            db.PensionProfiles.Add(new Domain.Pensions.PensionProfile(Guid.NewGuid(), Ownership.Shared, new DateOnly(2052, 3, 15), 37, state, secondPillar: null));
            await db.SaveChangesAsync();
        }

        await Exchange(_a, _b);

        await using var check = _b.Context();
        var copy = await check.PensionProfiles.SingleAsync();
        Assert.Null(copy.SecondPillar);
        Assert.Equal(state, copy.State);
    }

    [Fact]
    public async Task OfflineEditsOfDifferentFields_AreBothKept()
    {
        var id = await _a.AddAccountAsync("Сметка");
        await Exchange(_a, _b);

        await _a.EditAsync<Account>(id, a => a.Rename("Разплащателна"));
        await _b.EditAsync<Account>(id, a => a.MarkAsEmergencyFund(true));
        await Exchange(_a, _b);
        await Exchange(_b, _a);

        foreach (var device in new[] { _a, _b })
        {
            var account = await device.FindAsync<Account>(id);
            Assert.Equal(("Разплащателна", true), (account!.Name, account.IsEmergencyFund));
        }
    }

    [Fact]
    public async Task OfflineEditsOfTheSameField_TheLaterOneWinsOnBothDevices_WhicheverSyncsFirst()
    {
        var id = await _a.AddMemberAsync("Иван");
        await Exchange(_a, _b);

        await _a.EditAsync<Member>(id, m => m.Rename("Иван (A)"));
        _b.Advance(TimeSpan.FromSeconds(5));
        await _b.EditAsync<Member>(id, m => m.Rename("Иван (B)"));

        await Exchange(_b, _a); // the later edit arrives first
        await Exchange(_a, _b);

        Assert.Equal(["Иван (B)"], await _a.MemberNamesAsync());
        Assert.Equal(["Иван (B)"], await _b.MemberNamesAsync());
    }

    [Fact]
    public async Task AnEditMadeAfterSeeingAnother_Wins_EvenWhenThatDevicesClockIsBehind()
    {
        var id = await _a.AddMemberAsync("Иван");
        _a.Advance(TimeSpan.FromHours(1)); // A's clock runs an hour ahead
        await _a.EditAsync<Member>(id, m => m.Rename("от A"));
        await Exchange(_a, _b);

        await _b.EditAsync<Member>(id, m => m.Rename("от B, след като видя A"));
        await Exchange(_b, _a);

        Assert.Equal(["от B, след като видя A"], await _a.MemberNamesAsync());
        Assert.Equal(["от B, след като видя A"], await _b.MemberNamesAsync());
    }

    [Fact]
    public async Task DeleteAgainstAnOfflineEdit_TheDeletionWins_AndTheRowDoesNotComeBack()
    {
        var id = await _a.AddMemberAsync("Иван");
        await Exchange(_a, _b);

        await _a.DeleteAsync<Member>(id);
        _b.Advance(TimeSpan.FromMinutes(1)); // the edit is even later than the deletion
        await _b.EditAsync<Member>(id, m => m.Rename("Иван П."));

        await Exchange(_a, _b);
        await Exchange(_b, _a);

        Assert.Empty(await _a.MemberNamesAsync());
        Assert.Empty(await _b.MemberNamesAsync());
    }

    [Fact]
    public async Task ALineAddedOffline_ToAReceiptDeletedElsewhere_IsNotCreated()
    {
        var receiptId = Guid.NewGuid();
        await using (var db = _a.Context())
        {
            db.Receipts.Add(new Receipt(receiptId, "Пример", DateTimeOffset.UnixEpoch.AddDays(20000), new Money(2m, Eur), Ownership.Shared));
            await db.SaveChangesAsync();
        }

        await Exchange(_a, _b);
        await _a.DeleteAsync<Receipt>(receiptId);
        await using (var db = _b.Context())
        {
            var receipt = await db.Receipts.Include(r => r.Lines).SingleAsync();
            receipt.AddLine("Хляб", 1m, QuantityUnit.Piece, new Money(2m, Eur), new Money(2m, Eur));
            await db.SaveChangesAsync();
        }

        await Exchange(_b, _a);
        await Exchange(_a, _b);

        foreach (var device in new[] { _a, _b })
        {
            await using var db = device.Context();
            Assert.Equal(0, await db.Receipts.CountAsync());
            Assert.Equal(0, await db.Set<ReceiptLine>().CountAsync());
        }
    }

    [Fact]
    public async Task ReceivingTheSameChangesAgain_ChangesNothing()
    {
        var id = await _a.AddMemberAsync("Иван");
        await _a.EditAsync<Member>(id, m => m.Rename("Иван П."));
        var events = await _a.UnpublishedAsync();

        var first = await _b.ApplyAsync(events);
        var second = await _b.ApplyAsync(events);
        var third = await _b.ApplyAsync([.. events, .. events]);

        Assert.True(first.Received > 0);
        Assert.Equal(new ApplyResult(0, 0, 0, 0, 0), second);
        Assert.Equal(second, third);
        Assert.Equal(["Иван П."], await _b.MemberNamesAsync());
    }

    [Fact]
    public async Task ChangesArrivingInAnyOrder_GiveTheSameResult()
    {
        var id = await _a.AddMemberAsync("Иван");
        var creation = await _a.UnpublishedAsync();
        await _a.MarkPublishedAsync(creation);
        await _a.EditAsync<Member>(id, m => m.Rename("Иван П."));
        var edit = await _a.UnpublishedAsync();

        var early = await _b.ApplyAsync(edit); // the edit before the row exists
        Assert.Equal(1, early.Pending);
        Assert.Empty(await _b.MemberNamesAsync());

        var late = await _b.ApplyAsync(creation);
        Assert.Equal(0, late.Pending);
        Assert.Equal(["Иван П."], await _b.MemberNamesAsync());
    }

    [Fact]
    public async Task AChildArrivingBeforeItsParent_WaitsForIt()
    {
        await using (var db = _a.Context())
        {
            var receipt = new Receipt(Guid.NewGuid(), "Пример", DateTimeOffset.UnixEpoch.AddDays(20000), new Money(2m, Eur), Ownership.Shared);
            receipt.AddLine("Хляб", 1m, QuantityUnit.Piece, new Money(2m, Eur), new Money(2m, Eur));
            db.Receipts.Add(receipt);
            await db.SaveChangesAsync();
        }

        var all = await _a.UnpublishedAsync();
        var lines = all.Where(e => e.Table == "ReceiptLines").ToList();
        Assert.Equal(1, (await _b.ApplyAsync(lines)).Pending);
        Assert.Equal(0, (await _b.ApplyAsync(all.Except(lines).ToList())).Pending);

        await using var check = _b.Context();
        Assert.Equal("Хляб", (await check.Receipts.Include(r => r.Lines).SingleAsync()).Lines.Single().RawName);
    }

    [Fact]
    public async Task APaymentArrivingAfterItsReceiptWasDeleted_IsKept_WithoutTheReceipt()
    {
        // 17.12: the fuel paid by card stayed on the computer (deleting a receipt only unlinks its payment there)
        // but the phone, which got the receipt's deletion first, dropped the payment with it.
        var account = await _a.AddAccountAsync("Алианц");
        await Exchange(_a, _b);
        var (receipt, fuel) = await _a.AddFuelWithReceiptAsync(account);

        var created = await _a.UnpublishedAsync();
        await _a.MarkPublishedAsync(created);
        await _a.DeleteAsync<Receipt>(receipt);
        await _b.ApplyAsync([.. created.Where(e => e.Table == "Receipts"), .. await _a.UnpublishedAsync()]);
        await _b.ApplyAsync([.. created.Where(e => e.Table != "Receipts")]);

        var copy = await _b.FindAsync<Domain.Transactions.Transaction>(fuel);
        Assert.NotNull(copy);
        Assert.Null(copy.ReceiptId);
        Assert.Null((await _a.FindAsync<Domain.Transactions.Transaction>(fuel))?.ReceiptId);
    }

    [Fact]
    public async Task APaymentDroppedBeforeTheFix_IsBroughtBackByTheCheck()
    {
        var account = await _a.AddAccountAsync("Алианц");
        await Exchange(_a, _b);
        var (receipt, fuel) = await _a.AddFuelWithReceiptAsync(account);

        await Exchange(_a, _b);
        await using (var off = _b.Context(new SyncSwitch { IsOn = false }))
        {
            off.Remove(await off.Transactions.SingleAsync(t => t.Id == fuel));
            await off.SaveChangesAsync(); // as the old rule did: gone, and nothing logged
        }

        await _a.DeleteAsync<Receipt>(receipt);
        await Exchange(_a, _b);
        await using (var db = _b.Context())
        {
            var store = new EfSyncStore(db, _b.Clock);
            Assert.Empty(await store.KeptAwayAsync(default));
            Assert.Equal("Transactions", Assert.Single(await store.QueueMissingAsync(default)).Table);
        }

        await _b.ApplyAsync([]);
        Assert.Equal("Бензин", (await _b.FindAsync<Domain.Transactions.Transaction>(fuel))?.Note);
    }

    [Fact]
    public async Task AReceivedRowThatWaits_SaysWhatItWaitsFor()
    {
        Guid receiptId;
        await using (var db = _a.Context())
        {
            var receipt = new Receipt(Guid.NewGuid(), "Пример", DateTimeOffset.UnixEpoch.AddDays(20000), new Money(2m, Eur), Ownership.Shared);
            receipt.AddLine("Хляб", 1m, QuantityUnit.Piece, new Money(2m, Eur), new Money(2m, Eur));
            db.Receipts.Add(receipt);
            await db.SaveChangesAsync();
            receiptId = receipt.Id;
        }

        await _b.ApplyAsync([.. (await _a.UnpublishedAsync()).Where(e => e.Table == "ReceiptLines")]);

        await using var check = _b.Context();
        var waiting = Assert.Single(await new EfSyncStore(check, _b.Clock).WaitingAsync(default));
        Assert.Equal("ReceiptLines", waiting.Table);
        Assert.Contains($"не е тук: Receipts [\"{receiptId}\"]", waiting.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARowSavedWhileSyncWasOff_IsLoggedByTheCheck_ButBuiltInRowsAreNot()
    {
        var ivan = await _a.AddMemberAsync("Иван");
        Guid account;
        await using (var off = _a.Context(new SyncSwitch { IsOn = false }))
        {
            var saved = new Account(Guid.NewGuid(), "Карта", AccountType.Card, Eur, Ownership.Shared, new Money(10m, Eur));
            off.Accounts.Add(saved);
            await off.SaveChangesAsync();
            account = saved.Id;
        }

        int logged;
        await using (var db = _a.Context())
        {
            logged = await new SyncSnapshot(db, _a.Clock).LogNeverLoggedAsync(default);
        }

        Assert.Equal(1, logged); // the account; not Иван (logged when saved), not the built-in categories
        var rows = (await _a.UnpublishedAsync()).Select(e => e.RowKey).Distinct().ToList();
        Assert.Equal([$"[\"{ivan}\"]", $"[\"{account}\"]"], rows);

        await SyncAsync(_a);
        await SyncAsync(_b);
        Assert.Equal("Карта", (await _b.FindAsync<Account>(account))?.Name);
    }

    [Fact]
    public async Task ARowLostWithoutATrace_IsQueuedByTheCheck_AndWrittenAgainByTheNextSync()
    {
        var card = await _a.AddAccountAsync("Карта");
        await SyncAsync(_a);
        await SyncAsync(_b);
        await using (var off = _b.Context(new SyncSwitch { IsOn = false }))
        {
            off.Remove(await off.Accounts.SingleAsync(a => a.Id == card));
            await off.SaveChangesAsync(); // gone here, and nothing says so to anyone
        }

        IReadOnlyList<SyncRecord> queued;
        await using (var db = _b.Context())
        {
            queued = await new EfSyncStore(db, _b.Clock).QueueMissingAsync(default);
        }

        Assert.Equal("Accounts", Assert.Single(queued).Table);
        Assert.Contains("Карта", queued[0].Row, StringComparison.Ordinal);
        Assert.Null(await _b.FindAsync<Account>(card));
        await _b.ApplyAsync([]);
        Assert.Equal("Карта", (await _b.FindAsync<Account>(card))?.Name);
    }

    [Fact]
    public async Task WhatWasDeleted_IsListedWithWhatItWas_AndWhetherItWasDeletedHere()
    {
        var ivan = await _a.AddMemberAsync("Иван");
        await Exchange(_a, _b);
        await _a.DeleteAsync<Member>(ivan);
        await Exchange(_a, _b);

        await using (var db = _a.Context())
        {
            var deleted = Assert.Single(await new EfSyncStore(db, _a.Clock).DeletedAsync(DateTimeOffset.UnixEpoch, default));
            Assert.Equal("Members", deleted.Table);
            Assert.Contains("Иван", deleted.Row, StringComparison.Ordinal);
            Assert.True(deleted.Here);
            Assert.Empty(await new EfSyncStore(db, _a.Clock).DeletedAsync(DateTimeOffset.MaxValue, default));
        }

        await using var other = _b.Context();
        Assert.False(Assert.Single(await new EfSyncStore(other, _b.Clock).DeletedAsync(DateTimeOffset.UnixEpoch, default)).Here);
    }

    [Fact]
    public async Task ARowThatIsNotHereAndCannotComeBack_IsListedByTheCheck_WithTheReason()
    {
        var card = await _a.AddAccountAsync("Карта");
        await _a.MarkPublishedAsync(await _a.UnpublishedAsync()); // its creation never reaches B
        await _a.EditAsync<Account>(card, a => a.Rename("Карта Алианц"));
        await Exchange(_a, _b);
        await using (var db = _b.Context())
        {
            db.Set<SyncPendingRow>().RemoveRange(db.Set<SyncPendingRow>()); // as before 09.12, when such rows were not kept waiting
            await db.SaveChangesAsync();
        }

        await using var check = _b.Context();
        var store = new EfSyncStore(check, _b.Clock);
        Assert.Empty(await store.QueueMissingAsync(default));
        var kept = Assert.Single(await store.KeptAwayAsync(default));
        Assert.Equal("Accounts", kept.Table);
        Assert.Contains("Карта Алианц", kept.Row, StringComparison.Ordinal);
        Assert.StartsWith("създаването му не е пристигнало", kept.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARowThatIsHere_IsNotListedAsKeptAway()
    {
        await _a.AddAccountAsync("Карта");
        await Exchange(_a, _b);

        await using var db = _b.Context();
        Assert.Empty(await new EfSyncStore(db, _b.Clock).KeptAwayAsync(default));
    }

    [Fact]
    public async Task TheCheck_OpensTheDatabaseItself_AsInTheApp()
    {
        // The app's context opens its connection only for a query; the other tests keep one open all the time.
        var file = Path.Combine(Path.GetTempPath(), "ff-check-" + Guid.NewGuid().ToString("N") + ".db");
        var clock = new SyncClock(TimeProvider.System);
        FinanceDbContext Context() =>
            new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite($"Data Source={file};Pooling=False").AddInterceptors(new ChangeCaptureInterceptor(clock, null)).Options);
        try
        {
            await using (var db = Context())
            {
                await db.Database.EnsureCreatedAsync();
                var maria = new Member(Guid.NewGuid(), "Мария", MemberRole.Spouse);
                db.Members.AddRange(new Member(Guid.NewGuid(), "Иван", MemberRole.Self), maria);
                await db.SaveChangesAsync();
                db.Members.Remove(maria);
                await db.SaveChangesAsync();
            }

            await using var check = Context();
            var store = new EfSyncStore(check, clock);
            Assert.Empty(await store.WaitingAsync(default));
            Assert.Empty(await store.QueueMissingAsync(default));
            Assert.Contains("Мария", Assert.Single(await store.DeletedAsync(DateTimeOffset.UnixEpoch, default)).Row, StringComparison.Ordinal);
            Assert.Equal(System.Data.ConnectionState.Closed, check.Database.GetDbConnection().State);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task MergedStores_AreOneOnTheOtherDevice_AndAReceiptEnteredThereMeanwhileStays()
    {
        var (keep, other) = (new Merchant(Guid.NewGuid(), "Ябълка"), new Merchant(Guid.NewGuid(), "Ябалка"));
        await AddReceiptAsync(_a, other.Id, 2m, keep, other);
        await Exchange(_a, _b);

        await using (var db = _a.Context())
        {
            await new StoreNameService(new MerchantRepository(db), new ReceiptRepository(db), db).UseNameAsync([keep.Id, other.Id], "Ябълка", default);
        }

        await AddReceiptAsync(_b, other.Id, 5m);
        await Exchange(_a, _b);
        await Exchange(_b, _a);

        foreach (var device in new[] { _a, _b })
        {
            await using var check = device.Context();
            Assert.True((await check.Merchants.SingleAsync()).IsNamed("Ябалка"));
            var merchants = (await check.Receipts.ToListAsync()).OrderBy(r => r.Total.Amount).Select(r => r.MerchantId);
            Assert.Equal([keep.Id, null], merchants);
        }
    }

    private static async Task AddReceiptAsync(Device device, Guid merchantId, decimal total, params Merchant[] newMerchants)
    {
        await using var db = device.Context();
        db.Merchants.AddRange(newMerchants);
        var receipt = new Receipt(Guid.NewGuid(), "Ябалка", DateTimeOffset.UnixEpoch.AddDays(20000), new Money(total, Eur), Ownership.Shared);
        receipt.AssignMerchant(merchantId);
        db.Receipts.Add(receipt);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ChangesAppliedFromAnotherDevice_AreNotSentBackAsLocalChanges()
    {
        await _a.AddMemberAsync("Иван");
        await Exchange(_a, _b);

        Assert.Empty(await _b.UnpublishedAsync());
    }

    [Fact]
    public async Task PayslipLines_FollowTheirPayslip_AlsoWhenReplaced()
    {
        var id = Guid.NewGuid();
        Domain.Payroll.PayslipLine Line(string name, decimal amount) => new(101, name, Domain.Payroll.PayslipLineKind.Earning, Domain.Payroll.PayPurpose.None, amount);
        await using (var db = _a.Context())
        {
            var slip = new Domain.Payroll.Payslip(id, Ownership.Shared, "Пример ООД", 2026, 11, Eur);
            slip.ReplaceLines([Line("Заплата", 2000m), Line("Бонус", 300m)]);
            db.Payslips.Add(slip);
            await db.SaveChangesAsync();
        }

        await Exchange(_a, _b);
        await _a.EditAsync<Domain.Payroll.Payslip>(id, p => p.ReplaceLines([Line("Заплата", 2100m)]));
        await Exchange(_a, _b);

        await using var check = _b.Context();
        var copy = await check.Payslips.SingleAsync();
        Assert.Equal([("Заплата", 2100m)], copy.Lines.Select(l => (l.Name, l.Amount)));
    }

    [Fact]
    public async Task EveryTableIsSynced()
    {
        await using var db = _a.Context();
        Assert.Empty(SyncModel.For(db.Model).Excluded);
    }

    private async Task SyncAsync(Device device)
    {
        await using var db = device.Context();
        await new SyncService(new EfSyncStore(db, device.Clock), new FolderSyncChannel(_folder)).SyncAsync(default);
    }

    private static async Task Exchange(Device from, Device to)
    {
        var events = await from.UnpublishedAsync();
        await from.MarkPublishedAsync(events);
        await to.ApplyAsync(events);
    }

    /// <summary>One copy of the database with its own clock.</summary>
    private sealed class Device(long startMilliseconds) : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly ManualTime _time = new(DateTimeOffset.FromUnixTimeMilliseconds(startMilliseconds));

        public SyncClock Clock { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            Clock = new SyncClock(_time);
            await _connection.OpenAsync();
            await using var db = Context();
            await db.Database.EnsureCreatedAsync();
        }

        public FinanceDbContext Context(SyncSwitch? sync = null) =>
            new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).AddInterceptors(new ChangeCaptureInterceptor(Clock, sync)).Options);

        public void Advance(TimeSpan by) => _time.Now += by;

        public async Task<Guid> AddMemberAsync(string name)
        {
            await using var db = Context();
            var member = new Member(Guid.NewGuid(), name, MemberRole.Self);
            db.Members.Add(member);
            await db.SaveChangesAsync();
            _time.Now += TimeSpan.FromMilliseconds(10);
            return member.Id;
        }

        public async Task<Guid> AddAccountAsync(string name)
        {
            await using var db = Context();
            var account = new Account(Guid.NewGuid(), name, AccountType.BankCurrent, Eur, Ownership.Shared, Money.Zero(Eur));
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            _time.Now += TimeSpan.FromMilliseconds(10);
            return account.Id;
        }

        public async Task<(Guid Receipt, Guid Payment)> AddFuelWithReceiptAsync(Guid accountId)
        {
            await using var db = Context();
            var car = new Domain.Transactions.Category(Guid.NewGuid(), "Кола", Domain.Transactions.CategoryKind.Expense);
            var receipt = new Receipt(Guid.NewGuid(), "OMV", _time.Now, new Money(83.68m, Eur), Ownership.Shared);
            var payment = Domain.Transactions.Transaction.Expense(Guid.NewGuid(), receipt.IssuedAt, new Money(83.68m, Eur), accountId, car.Id, Ownership.Shared, "Бензин");
            payment.AttachReceipt(receipt.Id);
            db.AddRange(car, receipt, payment);
            await db.SaveChangesAsync();
            _time.Now += TimeSpan.FromMilliseconds(10);
            return (receipt.Id, payment.Id);
        }

        public async Task EditAsync<T>(Guid id, Action<T> edit)
            where T : Entity
        {
            await using var db = Context();
            edit(await db.Set<T>().SingleAsync(e => e.Id == id));
            await db.SaveChangesAsync();
            _time.Now += TimeSpan.FromMilliseconds(10);
        }

        public async Task DeleteAsync<T>(Guid id)
            where T : Entity
        {
            await using var db = Context();
            db.Remove(await db.Set<T>().SingleAsync(e => e.Id == id));
            await db.SaveChangesAsync();
            _time.Now += TimeSpan.FromMilliseconds(10);
        }

        public async Task<T?> FindAsync<T>(Guid id)
            where T : Entity
        {
            await using var db = Context();
            return await db.Set<T>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id);
        }

        public async Task<List<string>> MemberNamesAsync()
        {
            await using var db = Context();
            return [.. (await db.Members.Select(m => m.Name).ToListAsync()).Order(StringComparer.Ordinal)];
        }

        public async Task<List<SyncEventRecord>> LogAsync()
        {
            await using var db = Context();
            return await db.Set<SyncEventRecord>().AsNoTracking().OrderBy(e => e.Sequence).ToListAsync();
        }

        public async Task<IReadOnlyList<ChangeEvent>> UnpublishedAsync()
        {
            await using var db = Context();
            return await new EfSyncStore(db, Clock).UnpublishedAsync(default);
        }

        public async Task MarkPublishedAsync(IReadOnlyList<ChangeEvent> events)
        {
            await using var db = Context();
            await new EfSyncStore(db, Clock).MarkPublishedAsync(events, default);
        }

        public async Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeEvent> events)
        {
            await using var db = Context();
            return await new EfSyncStore(db, Clock).ApplyAsync(events, default);
        }

        public async ValueTask DisposeAsync()
        {
            Clock.Dispose();
            await _connection.DisposeAsync();
        }
    }

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
