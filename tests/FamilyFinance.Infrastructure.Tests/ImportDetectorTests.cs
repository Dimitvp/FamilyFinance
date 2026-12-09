using System.Text;
using ClosedXML.Excel;
using FamilyFinance.Application.Import;
using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Domain.BankFiles;
using FamilyFinance.Infrastructure.Import;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>One "Внеси файл" button: each kind of file is recognised by its content.</summary>
public sealed class ImportDetectorTests : IAsyncLifetime
{
    private const string BankCsv = "Дата;Основание;Дебит;Кредит\n02.11.2026;Кафе;3,20;\n05.11.2026;Заплата;;1850,00\n";
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private ImportDetector Detector() =>
        new(new TableFileReader(new ClosedXmlSpreadsheetReader()), new ImportProfileRepository(_db), [new RevolutStatementFormat()], new FamilyFinance.Application.Currencies.BaseCurrency());

    private Task<DetectedFile> Detect(byte[] content, string name = "file") => Detector().DetectAsync(content, name, default);

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Xlsx(params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Sheet1");
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 1, c + 1).Value = rows[r][c];
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData("{\"merchants\":[],\"receipts\":[]}", ImportKind.Receipts)]
    [InlineData("﻿{\"members\":[],\"accounts\":[]}", ImportKind.Setup)]
    [InlineData("{\"something\":1}", ImportKind.Unknown)]
    [InlineData("Statement,Header,Field Name,Field Value\nStatement,Data,Title,Activity Statement\n", ImportKind.Broker)]
    [InlineData("Action,Time,ISIN,Ticker,Name,No. of shares,Price / share\nMarket buy,2026-01-06 15:31:02,IE00B5BMR087,CSPX,iShares,1,520\n", ImportKind.Broker)]
    public async Task TextFiles_AreRecognisedByContent(string content, ImportKind expected) =>
        Assert.Equal(expected, (await Detect(Utf8(content))).Kind);

    [Fact]
    public async Task MoneyManagerExport_IsRecognisedByItsColumns()
    {
        var file = Xlsx(["Date", "Account", "Category", "Subcategory", "Note", "EUR", "Income/Expense", "Description", "Amount", "Currency", "Account"]);

        Assert.Equal(ImportKind.MoneyManager, (await Detect(file, "export.xlsx")).Kind);
    }

    [Fact]
    public async Task RevolutStatement_GoesToTheRevolutFormat()
    {
        var file = Xlsx(
            ["Personal Account (EUR)"],
            ["Date", "Description", "Category", "Money in/out", "Balance"],
            ["Jan 2, 2026", "Coffee", "Restaurants", "-€3.20", "€96.80"]);

        var detected = await Detect(file, "statement.xlsx");

        Assert.Equal((ImportKind.BankStatement, "Revolut"), (detected.Kind, detected.Format?.Name));
        Assert.Single(detected.Format!.Read(detected.Table!));
    }

    [Fact]
    public async Task UnknownBank_NeedsTheMapping_ThenIsRecognisedByTheSavedProfile()
    {
        var first = await Detect(Utf8(BankCsv), "dsk.csv");
        Assert.Equal(ImportKind.UnknownTable, first.Kind);
        Assert.NotNull(first.Guess);

        _db.Add(new ImportProfile(Guid.NewGuid(), "ДСК", MappedStatementFormat.SignatureOf(first.Table![first.Guess!.HeaderRow]), first.Guess with { FixedCurrency = "BGN" }));
        await _db.SaveChangesAsync();

        var next = await Detect(Utf8("Извлечение за ноември\n" + BankCsv), "dsk-november.csv");

        Assert.Equal((ImportKind.BankStatement, "ДСК"), (next.Kind, next.Format?.Name));
        Assert.Equal([-3.20m, 1850m], next.Format!.Read(next.Table!).Select(r => r.Amount));
    }

    [Fact]
    public async Task Windows1251Csv_IsReadAsCyrillic()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var detected = await Detect(Encoding.GetEncoding(1251).GetBytes(BankCsv), "old-bank.csv");

        Assert.Equal("Основание", detected.Table![0][1]);
    }

    [Fact]
    public async Task ProfileMapping_SurvivesTheDatabase()
    {
        var mapping = new ColumnMapping(0, 0, "dd.MM.yyyy", [1, 2], null, 3, 4, null, "BGN");
        _db.Add(new ImportProfile(Guid.NewGuid(), "Fibank", "a|b", mapping));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var saved = await _db.ImportProfiles.SingleAsync();

        Assert.Equal(("Fibank", 3, 4), (saved.Name, saved.Mapping.MoneyIn, saved.Mapping.MoneyOut));
        Assert.Equal([1, 2], saved.Mapping.Description);
    }
}
