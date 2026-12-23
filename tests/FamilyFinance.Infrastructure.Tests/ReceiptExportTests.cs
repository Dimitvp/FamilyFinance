using System.Text;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Inflation;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Export;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Receipts to a file, from the database to the text: invented shops and products.</summary>
public sealed class ReceiptExportTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo TwoHoursAhead = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test");
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Product _milk = new(Guid.NewGuid(), "Мляко 0.5 л", "мляко", QuantityUnit.Litre, 0.5m);
    private readonly Product _tomatoes = new(Guid.NewGuid(), "Домати", "зеленчуци", QuantityUnit.Kilogram);
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _db.AddRange(_milk, _tomatoes);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Receipt> ReceiptAsync(DateTimeOffset at, decimal total, Currency? currency = null, Ownership? owner = null)
    {
        var receipt = new Receipt(Guid.NewGuid(), "Магазин Ябълка", at, new Money(total, currency ?? Currency.Eur), owner ?? Ownership.Shared);
        _db.Add(receipt);
        await _db.SaveChangesAsync();
        return receipt;
    }

    private async Task AddLineAsync(Receipt receipt, string rawName, decimal quantity, QuantityUnit unit, decimal unitPrice, decimal total, Product? product)
    {
        var currency = receipt.Total.Currency;
        _db.Add(receipt.AddLine(rawName, quantity, unit, new Money(unitPrice, currency), new Money(total, currency), product?.Id));
        await _db.SaveChangesAsync();
    }

    private ReceiptExportService Service() => new(
        new EfReceiptQueries(_db, TwoHoursAhead, new PersonalInflationCalculator(), new StorePriceComparer(), new BaseCurrency()),
        [new CsvTableWriter(), new XlsxTableWriter()]);

    private async Task<(int Count, string[] Rows)> CsvAsync(ExportPeriod? period = null, OwnerFilter? filter = null)
    {
        using var file = new MemoryStream();
        var count = await Service().ExportAsync(period ?? ExportPeriod.All, filter ?? OwnerFilter.Everyone, ExportFormat.Csv, file, default);
        var lines = Encoding.UTF8.GetString(file.ToArray()).TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(';', ReceiptExportService.Columns), lines[0]);
        return (count, lines[1..]);
    }

    private static DateTimeOffset At(int month, int day, int hour) => new(2026, month, day, hour, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task EachLine_IsARow_WithExactQuantity_AndThePriceItIsComparedBy()
    {
        var receipt = await ReceiptAsync(At(11, 10, 12), 3.14m);
        await AddLineAsync(receipt, "МЛЯКО КРАВЕ", 2m, QuantityUnit.Piece, 1m, 2m, _milk);
        await AddLineAsync(receipt, "ДОМАТИ БГ", 0.356m, QuantityUnit.Kilogram, 3.20m, 1.14m, _tomatoes);

        var (count, rows) = await CsvAsync();

        Assert.Equal(1, count);
        Assert.Equal(
            [
                "1;10.11.2026;14:30;Магазин Ябълка;Магазин Ябълка;Мляко 0.5 л;МЛЯКО КРАВЕ;мляко;2,00;бр.;1,00;2,00;2,00;л;0,50;EUR;3,14;не",
                "1;10.11.2026;14:30;Магазин Ябълка;Магазин Ябълка;Домати;ДОМАТИ БГ;зеленчуци;0,356;кг;3,20;1,14;3,2022;кг;1,00;EUR;3,14;не",
            ],
            rows);
    }

    [Fact]
    public async Task ALineThatPricesLeaveOut_HasNoComparedPrice()
    {
        var home = await ReceiptAsync(At(11, 1, 10), 1.50m);
        await AddLineAsync(home, "НЕПОЗНАТ", 1m, QuantityUnit.Piece, 2m, 2m, null);
        await AddLineAsync(home, "ОТСТЪПКА", 1m, QuantityUnit.Piece, -0.50m, -0.50m, _milk);
        var abroad = await ReceiptAsync(At(11, 2, 10), 5m, Currency.Usd);
        await AddLineAsync(abroad, "MILK", 1m, QuantityUnit.Piece, 5m, 5m, _milk);

        var (_, rows) = await CsvAsync();

        Assert.Equal(3, rows.Length);
        Assert.All(rows, row => Assert.Empty(row.Split(';')[12]));
    }

    [Fact]
    public async Task AReceiptWithoutProducts_StillHasARow()
    {
        await ReceiptAsync(At(11, 10, 12), 7m);

        var (count, rows) = await CsvAsync();

        Assert.Equal(1, count);
        Assert.Equal("1;10.11.2026;14:30;Магазин Ябълка;Магазин Ябълка;;;;;;;;;;;EUR;7,00;не", Assert.Single(rows));
    }

    [Fact]
    public async Task ThePeriod_IncludesBothEnds_ByLocalDay_OldestFirst()
    {
        await ReceiptAsync(At(12, 1, 10), 4m);
        await ReceiptAsync(At(11, 30, 21), 3m); // 23:30 local, still 30.11
        await ReceiptAsync(At(11, 30, 23), 9m); // 01:30 on 1.12 local
        await ReceiptAsync(At(10, 31, 23), 2m); // 01:30 on 1.11 local
        await ReceiptAsync(At(10, 31, 12), 1m);

        var (count, rows) = await CsvAsync(new ExportPeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)));

        Assert.Equal(2, count);
        Assert.Equal(["2,00", "3,00"], rows.Select(r => r.Split(';')[^2]));
    }

    [Fact]
    public async Task OnlyTheChosenMembersReceipts_AreWritten()
    {
        var member = Guid.NewGuid();
        await ReceiptAsync(At(11, 1, 10), 1m, owner: Ownership.Of(member));
        await ReceiptAsync(At(11, 2, 10), 2m, owner: Ownership.Of(Guid.NewGuid()));

        var (count, _) = await CsvAsync(filter: OwnerFilter.Of(member));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Excel_KeepsNumbersAsNumbers()
    {
        var receipt = await ReceiptAsync(At(11, 10, 12), 1.14m);
        await AddLineAsync(receipt, "ДОМАТИ БГ", 0.356m, QuantityUnit.Kilogram, 3.20m, 1.14m, _tomatoes);

        using var file = new MemoryStream();
        await Service().ExportAsync(ExportPeriod.All, OwnerFilter.Everyone, ExportFormat.Excel, file, default);

        file.Position = 0;
        using var book = new ClosedXML.Excel.XLWorkbook(file);
        var sheet = book.Worksheet("Бележки");
        Assert.Equal(1d, sheet.Cell(2, 1).GetDouble());
        Assert.Equal(0.356, sheet.Cell(2, 9).GetDouble());
        Assert.Equal(3.2022, sheet.Cell(2, 13).GetDouble());
    }
}
