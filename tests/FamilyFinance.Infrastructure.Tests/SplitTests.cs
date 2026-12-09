using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>An invented 50 € Lidl receipt: food, clothes and household goods.</summary>
public sealed class SplitTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Guid _food;
    private Guid _clothes;
    private Guid _home;
    private Transaction _receipt = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        var account = new Account(Guid.NewGuid(), "Карта", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        var food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense);
        var clothes = new Category(Guid.NewGuid(), "Дрехи", CategoryKind.Expense);
        var home = new Category(Guid.NewGuid(), "Домакински", CategoryKind.Expense);
        _receipt = Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.FromHours(2)), Money.Eur(50m), account.Id, food.Id, Ownership.Shared, "Лидл");
        _receipt.RecordBaseAmount(Money.Eur(50m));
        _receipt.Attach("photo.jpg");
        _db.AddRange(account, food, clothes, home, _receipt);
        await _db.SaveChangesAsync();
        (_food, _clothes, _home) = (food.Id, clothes.Id, home.Id);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private TransactionSplitService Service() => new(new TransactionRepository(_db), new CategoryRepository(_db), _db);

    private async Task<List<Transaction>> AllAsync() =>
        await _db.Transactions.AsNoTracking().OrderByDescending(t => t.Id == _receipt.Id).ToListAsync();

    [Fact]
    public async Task Save_SplitsIntoCategories_ThatAddUpToThePayment()
    {
        await Service().SaveAsync(_receipt.Id, [new(_food, 31.20m), new(_clothes, 12.99m), new(_home, 5.81m)], default);

        var all = await AllAsync();
        Assert.Equal([31.20m, 12.99m, 5.81m], all.Select(t => t.Amount.Amount).OrderByDescending(a => a));
        Assert.All(all, t => Assert.Equal(_receipt.Id, t.SplitGroupId));
        Assert.Equal(50m, all.Sum(t => t.AmountInBaseCurrency!.Value.Amount));
        Assert.Equal(["photo.jpg"], all[0].Attachments); // the photo stays on the original
        Assert.Equal(["Лидл"], all.Select(t => t.Note).Distinct());
        var details = await Service().GetAsync(all[2].Id, default); // opened from any part
        Assert.Equal((_receipt.Id, 50m, 3), (details.MainId, details.Total, details.Parts.Count));
    }

    [Fact]
    public async Task Save_ChangesOrUndoesASplit()
    {
        await Service().SaveAsync(_receipt.Id, [new(_food, 30m), new(_clothes, 20m)], default);
        await Service().SaveAsync(_receipt.Id, [new(_home, 10m), new(_food, 25m), new(_clothes, 15m)], default);
        Assert.Equal([_home, _food, _clothes], (await Service().GetAsync(_receipt.Id, default)).Parts.Select(p => p.CategoryId));

        await Service().SaveAsync(_receipt.Id, [new(_food, 50m)], default);

        var single = Assert.Single(await AllAsync());
        Assert.Equal((50m, _food, (Guid?)null), (single.Amount.Amount, single.CategoryId!.Value, single.SplitGroupId));
    }

    [Fact]
    public async Task Save_RejectsPartsThatDontAddUp_OrTheWrongKindOfCategory()
    {
        var income = new Category(Guid.NewGuid(), "Заплата", CategoryKind.Income);
        _db.Categories.Add(income);
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<DomainException>(() => Service().SaveAsync(_receipt.Id, [new(_food, 30m), new(_clothes, 19m)], default));
        await Assert.ThrowsAsync<DomainException>(() => Service().SaveAsync(_receipt.Id, [new(_food, 30m), new(income.Id, 20m)], default));
        Assert.Single(await AllAsync());
    }
}
