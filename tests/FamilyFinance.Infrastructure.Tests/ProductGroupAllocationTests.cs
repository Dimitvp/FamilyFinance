using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>
/// Variant „В“ on an invented receipt: a payment of 8,00 in „Храна“ for milk 1,00, bread 2,00, water 1,00, eggs 1,00
/// and cheese 3,00. With „напитки“ counted as „Напитки“ and „млечни“ as „Млечни“, the reports count 1,00 and 3,00
/// there and 4,00 in „Храна“; the payment stays one record of 8,00.
/// </summary>
public sealed class ProductGroupAllocationTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;
    private Category _food = null!;
    private Category _drinks = null!;
    private Category _dairy = null!;
    private Transaction _payment = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();

        var card = new Account(Guid.NewGuid(), "Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(0m));
        _food = new Category(Guid.NewGuid(), "Храна", CategoryKind.Expense, budgetGroup: BudgetGroup.Food);
        _drinks = new Category(Guid.NewGuid(), "Напитки", CategoryKind.Expense, budgetGroup: BudgetGroup.DailySpending);
        _dairy = new Category(Guid.NewGuid(), "Млечни", CategoryKind.Expense, budgetGroup: BudgetGroup.Food);
        var paidAt = new DateTime(2026, 5, 10, 12, 30, 15);
        _payment = Transaction.Expense(Guid.NewGuid(), new DateTimeOffset(paidAt, TimeSpan.Zero), Money.Eur(8.00m), card.Id, _food.Id, Ownership.Shared, "Lidl");
        _db.AddRange(card, _food, _drinks, _dairy, _payment);
        await _db.SaveChangesAsync();

        await new ReceiptImportService(
                new ReceiptRepository(_db), new ProductRepository(_db), new MerchantRepository(_db), new TransactionRepository(_db),
                new AccountRepository(_db), new MemberRepository(_db), TimeZoneInfo.Utc, _db)
            .ImportAsync(new ReceiptsData([], [new ReceiptData(
                "a.jpg", "lidl", "Lidl", new DateOnly(2026, 5, 10), "12:00:00", "EUR", 8.00m, false, [new PaymentData(paidAt, 8.00m, "Card")],
                [
                    new("МЛЯКО", "Мляко 1 л", "мляко", 1, "бр", 1.00m, 1.00m),
                    new("ХЛЯБ", "Хляб 500 г", "хляб", 2, "бр", 1.00m, 2.00m),
                    new("ВОДА", "Вода 1.5 л", "напитки", 1, "бр", 1.00m, 1.00m),
                    new("ЯЙЦА", "Яйца 10 бр", "яйца", 1, "бр", 1.00m, 1.00m),
                    new("СИРЕНЕ", "Сирене 400 г", "млечни", 1, "бр", 3.00m, 3.00m),
                ])]), default);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private ProductGroupService Groups() => new(
        new ProductRepository(_db), new ProductGroupRepository(_db),
        new EfReceiptQueries(_db, TimeZoneInfo.Utc, new PersonalInflationCalculator(), new StorePriceComparer(), new BaseCurrency()), _db);

    private EfTransactionQueries Transactions() => new(_db, TimeZoneInfo.Utc, new BaseCurrency());

    [Fact]
    public async Task WithoutGroupCategories_ThePaymentCountsInItsOwnCategory()
    {
        var spending = await Transactions().GetByCategoryAsync(2026, 5, TransactionKind.Expense, OwnerFilter.Everyone, default);

        var food = Assert.Single(spending);
        Assert.Equal(("Храна", 8.00m), (food.Category, food.AmountEur));
        Assert.False(Assert.Single(food.Entries).ReceiptPart);
    }

    [Fact]
    public async Task GroupsThatCountElsewhere_SpreadThePayment_InStatisticsAndTheReport()
    {
        await Groups().SetBudgetAsync("напитки", _drinks.Id, default);
        await Groups().SetBudgetAsync("млечни", _dairy.Id, default);
        _db.ChangeTracker.Clear();

        var spending = await Transactions().GetByCategoryAsync(2026, 5, TransactionKind.Expense, OwnerFilter.Everyone, default);
        Assert.Equal(
            [("Храна", 4.00m), ("Млечни", 3.00m), ("Напитки", 1.00m)],
            spending.Select(c => (c.Category, c.AmountEur)).ToArray());
        Assert.All(spending, c => Assert.True(Assert.Single(c.Entries).ReceiptPart));

        var report = await new EfReportQueries(_db, TimeZoneInfo.Utc, new BaseCurrency()).IncomeStatementAsync(2026, 5, OwnerFilter.Everyone, default);
        Assert.Equal(8.00m, report.TotalExpenses);
        Assert.Equal(7.00m, report.Expenses.Single(l => l.Group == BudgetGroup.Food).AmountEur);
        Assert.Equal(1.00m, report.Expenses.Single(l => l.Group == BudgetGroup.DailySpending).AmountEur);

        // The payment itself is untouched: one record, its own category, its whole amount.
        var payment = await _db.Transactions.SingleAsync();
        Assert.Equal((_food.Id, 8.00m, false), (payment.CategoryId, payment.Amount.Amount, payment.IsSplit));
    }

    [Fact]
    public async Task APaymentSplitByHand_KeepsItsSplit()
    {
        await Groups().SetBudgetAsync("напитки", _drinks.Id, default);
        var payment = await _db.Transactions.SingleAsync();
        var part = payment.SplitOff(Guid.NewGuid(), Money.Eur(2.00m), _dairy.Id);
        _db.Add(part);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var spending = await Transactions().GetByCategoryAsync(2026, 5, TransactionKind.Expense, OwnerFilter.Everyone, default);

        Assert.Equal([("Храна", 6.00m), ("Млечни", 2.00m)], spending.Select(c => (c.Category, c.AmountEur)).ToArray());
    }

    [Fact]
    public async Task RenameToAnotherGroup_MergesThem_AndKeepsTheCategory()
    {
        var groups = Groups();
        await groups.SetBudgetAsync("млечни", _dairy.Id, default);
        await groups.MoveAsync(new Dictionary<Guid, string> { [(await _db.Products.SingleAsync(p => p.Name == "Мляко 1 л")).Id] = "мляко и сирене" }, default);
        await groups.RenameAsync("млечни", "Мляко и сирене", default);

        var all = await groups.GroupsAsync(default);
        Assert.DoesNotContain(all, g => g.Name == "млечни");
        var merged = all.Single(g => g.Name.Equals("мляко и сирене", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((2, _dairy.Id), (merged.Products, merged.BudgetCategoryId));
    }

    [Fact]
    public async Task ANewProduct_IsOther_WithASuggestion_OnlyWhenSafe()
    {
        await Groups().CreateAsync("бира", default);
        _db.Add(Product.ForLine(Guid.NewGuid(), "Бира Апостол 0.5 л", ProductGroupInfo.Other, QuantityUnit.Piece));
        _db.Add(Product.ForLine(Guid.NewGuid(), "Препарат за съдове", ProductGroupInfo.Other, QuantityUnit.Piece));
        await _db.SaveChangesAsync();

        var hints = await Groups().HintsAsync(default);

        Assert.Equal(("бира", true), hints.For("Бира Загорка 0.5 л"));
        Assert.Equal(("хляб", false), hints.For("Хляб 500 г"));
        Assert.Equal(((string?)null, false), hints.For("Гъби печурки"));
    }
}
