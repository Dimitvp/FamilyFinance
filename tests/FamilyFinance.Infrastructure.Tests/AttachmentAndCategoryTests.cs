using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Categories;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class AttachmentAndCategoryTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Nov21 = new(2026, 11, 21, 17, 5, 0, TimeSpan.FromHours(2));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ff-tests", Guid.NewGuid().ToString("N"));
    private FinanceDbContext _db = null!;
    private FileAttachmentStore _store = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _store = new FileAttachmentStore(Path.Combine(_root, "store"));
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Attach_StoresCopy_AndListShowsIt_DetachDeletesFile()
    {
        var (expense, _) = await NewExpenseAsync("Food");
        var photo = await WriteFileAsync("бон.JPG");

        var key = await Attachments().AttachAsync(expense, photo, default);

        var item = Assert.Single(await Attachments().ListAsync(expense, default));
        Assert.EndsWith(".jpg", key, StringComparison.Ordinal);
        Assert.False(item.FromReceipt);
        Assert.True(File.Exists(item.Path));
        Assert.True(File.Exists(photo), "The user's original stays where it was.");

        await Attachments().DetachAsync(expense, key, default);
        Assert.Empty(await Attachments().ListAsync(expense, default));
        Assert.False(_store.Exists(key));
    }

    [Fact]
    public async Task List_IncludesPhotosOfTheLinkedReceipt()
    {
        var (expense, _) = await NewExpenseAsync("Food");
        var receipt = new Receipt(Guid.NewGuid(), "Kaufland", Nov21, Money.Eur(19m), Ownership.Shared);
        receipt.AttachImage("mm-1.jpg");
        _db.Receipts.Add(receipt);
        (await _db.Transactions.SingleAsync(t => t.Id == expense)).AttachReceipt(receipt.Id);
        await _db.SaveChangesAsync();

        var item = Assert.Single(await Attachments().ListAsync(expense, default));
        Assert.True(item.FromReceipt);
        Assert.True(item.IsMissing, "Photo not imported yet.");

        await Attachments().ImportReceiptPhotosAsync([await WriteFileAsync("mm-1.jpg")], default);
        Assert.False(Assert.Single(await Attachments().ListAsync(expense, default)).IsMissing);
    }

    [Fact]
    public async Task Rotate_IsRemembered_AndShownInTheList()
    {
        var (expense, _) = await NewExpenseAsync("Food");
        var key = await Attachments().AttachAsync(expense, await WriteFileAsync("sideways.jpg"), default);

        await Attachments().RotateAsync(key, default);
        var degrees = await Attachments().RotateAsync(key, default);

        Assert.Equal(180, degrees);
        Assert.Equal(180, Assert.Single(await Attachments().ListAsync(expense, default)).Degrees);
    }

    [Fact]
    public async Task ImportReceiptPhotos_CopiesOnlyNamedPhotos_AndIsRepeatable()
    {
        var receipt = new Receipt(Guid.NewGuid(), "Billa", Nov21, Money.Eur(5m), Ownership.Shared);
        receipt.AttachImage("a.jpg");
        receipt.AttachImage("b.jpg");
        _db.Receipts.Add(receipt);
        await _db.SaveChangesAsync();
        string[] files = [await WriteFileAsync("a.jpg"), await WriteFileAsync("portfolio.jpg"), await WriteFileAsync("notes.txt")];

        var first = await Attachments().ImportReceiptPhotosAsync(files, default);
        var second = await Attachments().ImportReceiptPhotosAsync(files, default);

        Assert.Equal(new PhotoImportResult(1, 0, 1, 1), first);
        Assert.Equal(new PhotoImportResult(0, 1, 1, 1), second);
    }

    [Fact]
    public async Task DeletingTransaction_RemovesItsOwnFiles()
    {
        var (expense, _) = await NewExpenseAsync("Food");
        var key = await Attachments().AttachAsync(expense, await WriteFileAsync("x.png"), default);

        await new TransactionService(new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db), _store, new CurrencyRateRepository(_db), _db, new FamilyFinance.Application.Currencies.BaseCurrency(), Copies()).DeleteAsync(expense, default);

        Assert.False(_store.Exists(key));
    }

    [Fact]
    public async Task APaymentAlreadyEnteredInThatMinute_IsFoundBeforeEnteringItAgain()
    {
        var account = new Account(Guid.NewGuid(), "Allianz Card", AccountType.Card, Currency.Eur, Ownership.Shared, Money.Eur(400m));
        var car = new Category(Guid.NewGuid(), "Car", CategoryKind.Expense);
        _db.AddRange(account, car, Transaction.Expense(Guid.NewGuid(), Nov21.AddSeconds(40), Money.Eur(83.68m), account.Id, car.Id, Ownership.Shared, "Бензин"));
        await _db.SaveChangesAsync();
        var service = new TransactionService(new TransactionRepository(_db), new AccountRepository(_db), new CategoryRepository(_db), _store, new CurrencyRateRepository(_db), _db, new FamilyFinance.Application.Currencies.BaseCurrency(), Copies());
        TransactionInput Fuel(DateTimeOffset at, decimal amount) => new(TransactionKind.Expense, at, amount, account.Id, null, null, car.Id, null, null, null);

        var twin = await service.FindLookalikeAsync(Fuel(Nov21, 83.68m), default);

        Assert.Equal((83.68m, "EUR", "Бензин"), (twin?.Amount, twin?.Currency, twin?.Note));
        Assert.Null(await service.FindLookalikeAsync(Fuel(Nov21.AddMinutes(1), 83.68m), default));
        Assert.Null(await service.FindLookalikeAsync(Fuel(Nov21, 8.36m), default));
    }

    [Fact]
    public void Store_RejectsKeysWithAPath()
    {
        Assert.Throws<ArgumentException>(() => _store.PathOf("..\\finance.db"));
        Assert.Throws<ArgumentException>(() => _store.PathOf("../finance.db"));
    }

    [Fact]
    public async Task Category_CreateEdit_AsSubcategoryWithLook()
    {
        var food = await Categories().CreateAsync(new CategoryInput("Храна", CategoryKind.Expense, null, null, null, BudgetGroup.Food), default);
        var id = await Categories().CreateAsync(new CategoryInput("Ресторант", CategoryKind.Expense, food, "Silverware", "#e69f00", BudgetGroup.Entertainment), default);

        var created = await _db.Categories.AsNoTracking().SingleAsync(c => c.Id == id);
        Assert.Equal(food, created.ParentId);
        Assert.Equal("#E69F00", created.Color);

        await Categories().UpdateAsync(id, new CategoryInput("Ресторанти", CategoryKind.Income, null, null, null, BudgetGroup.Entertainment), default);
        var edited = await _db.Categories.AsNoTracking().SingleAsync(c => c.Id == id);
        Assert.Equal("Ресторанти", edited.Name);
        Assert.Null(edited.ParentId);
        Assert.Equal(CategoryKind.Expense, edited.Kind);
        Assert.Null(edited.Icon);
    }

    [Fact]
    public async Task Category_RejectsThirdLevel_OtherKindParent_AndDuplicateName()
    {
        var food = await Categories().CreateAsync(new CategoryInput("Храна", CategoryKind.Expense, null, null, null, BudgetGroup.Food), default);
        var sub = await Categories().CreateAsync(new CategoryInput("Ресторант", CategoryKind.Expense, food, null, null, BudgetGroup.Food), default);
        var salary = await Categories().CreateAsync(new CategoryInput("Заплата", CategoryKind.Income, null, null, null, BudgetGroup.Salary), default);

        await Assert.ThrowsAsync<DomainException>(() => Categories().CreateAsync(new CategoryInput("Пица", CategoryKind.Expense, sub, null, null, BudgetGroup.Food), default));
        await Assert.ThrowsAsync<DomainException>(() => Categories().CreateAsync(new CategoryInput("Бонус", CategoryKind.Income, food, null, null, BudgetGroup.Bonus), default));
        await Assert.ThrowsAsync<DomainException>(() => Categories().CreateAsync(new CategoryInput("храна", CategoryKind.Expense, null, null, null, BudgetGroup.Food), default));
        await Assert.ThrowsAsync<DomainException>(() => Categories().UpdateAsync(food, new CategoryInput("Храна", CategoryKind.Expense, salary, null, null, BudgetGroup.Food), default));
    }

    [Fact]
    public async Task DeleteUsedCategory_NeedsReplacement_ThenMovesEverything()
    {
        var (expense, old) = await NewExpenseAsync("Other");
        var gift = new Category(Guid.NewGuid(), "Gift", CategoryKind.Expense);
        var salary = new Category(Guid.NewGuid(), "Salary", CategoryKind.Income);
        var merchant = new Merchant(Guid.NewGuid(), "Lidl");
        merchant.SetDefaultCategory(old);
        _db.AddRange(gift, salary, merchant);
        await _db.SaveChangesAsync();

        Assert.Equal(1, (await Categories().UsageAsync(old, default)).Transactions);
        await Assert.ThrowsAsync<DomainException>(() => Categories().DeleteAsync(old, null, default));
        await Assert.ThrowsAsync<DomainException>(() => Categories().DeleteAsync(old, salary.Id, default));

        await Categories().DeleteAsync(old, gift.Id, default);

        Assert.False(await _db.Categories.AnyAsync(c => c.Id == old));
        Assert.Equal(gift.Id, (await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == expense)).CategoryId);
        Assert.Equal(gift.Id, (await _db.Merchants.AsNoTracking().SingleAsync()).DefaultCategoryId);
    }

    [Fact]
    public async Task DeleteCategoryWithSubcategories_IsRefused_UnusedOneNeedsNoReplacement()
    {
        var food = await Categories().CreateAsync(new CategoryInput("Храна", CategoryKind.Expense, null, null, null, BudgetGroup.Food), default);
        var sub = await Categories().CreateAsync(new CategoryInput("Ресторант", CategoryKind.Expense, food, null, null, BudgetGroup.Food), default);

        await Assert.ThrowsAsync<DomainException>(() => Categories().DeleteAsync(food, null, default));
        await Categories().DeleteAsync(sub, null, default);
        await Categories().DeleteAsync(food, null, default);

        Assert.Empty(await _db.Categories.ToListAsync());
    }

    private AttachmentService Attachments() => new(new TransactionRepository(_db), new ReceiptRepository(_db), _store, new AttachmentOrientationRepository(_db), Copies(), _db);

    private FamilyFinance.Infrastructure.Sync.AttachmentCopies Copies() => new(_db, _store, null, null, TimeProvider.System);

    private CategoryService Categories() =>
        new(new CategoryRepository(_db), new TransactionRepository(_db), new ScheduledPaymentRepository(_db), new MerchantRepository(_db), _db);

    private async Task<(Guid Transaction, Guid Category)> NewExpenseAsync(string category)
    {
        var account = new Account(Guid.NewGuid(), "Cash", AccountType.Cash, Currency.Eur, Ownership.Shared, Money.Eur(100m));
        var c = new Category(Guid.NewGuid(), category, CategoryKind.Expense);
        var t = Transaction.Expense(Guid.NewGuid(), Nov21, Money.Eur(19m), account.Id, c.Id, Ownership.Shared, "Риба");
        _db.AddRange(account, c, t);
        await _db.SaveChangesAsync();
        return (t.Id, c.Id);
    }

    private async Task<string> WriteFileAsync(string name)
    {
        var folder = Path.Combine(_root, "camera");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        await File.WriteAllBytesAsync(path, [0xFF, 0xD8, 0xFF, 0x00]);
        return path;
    }
}
