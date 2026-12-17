using FamilyFinance.Application.Sync;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The sync check in words: what it found, and each waiting record with its reason, the long tail only counted.</summary>
public sealed class SyncCheckupTextTests
{
    private static readonly DateTime CheckedAt = new(2026, 12, 17, 16, 5, 0);

    [Fact]
    public void NothingFound_SaysSo()
    {
        var text = SyncCheckupText.Format(new SyncCheckupResult(0, [], 0, [], [], [], []), CheckedAt);

        Assert.Equal(
            "Проверено в 16:05." + Environment.NewLine
            + "Записи с неизпратени промени: 0." + Environment.NewLine
            + "Записи, които никога не са пращани: няма." + Environment.NewLine
            + "Получени записи, които чакат: няма." + Environment.NewLine
            + "Записи, които липсваха тук без следа: няма." + Environment.NewLine
            + "Записи, които липсват тук и не могат да се върнат: няма." + Environment.NewLine
            + "Изтрити на това устройство за последните 30 дни: няма." + Environment.NewLine
            + "Плащания, изтрити на други устройства за последните 30 дни: няма.",
            text);
    }

    [Fact]
    public void WaitingRecords_AreListedWithTheirReason_TheRestCounted()
    {
        var waiting = Enumerable.Range(1, SyncCheckupText.Listed + 2)
            .Select(i => new WaitingRecord("Transactions", $"-{i} EUR", "записът, към който сочи, не е тук: Receipts [\"x\"]"))
            .ToList();

        var text = SyncCheckupText.Format(new SyncCheckupResult(3, waiting, 1, [], [], [], []), CheckedAt);

        Assert.Contains("Записи, които никога не са пращани: 1. Пращат се сега.", text, StringComparison.Ordinal);
        Assert.Contains("Получени записи, които чакат: 12.", text, StringComparison.Ordinal);
        Assert.Contains("• Transactions: -1 EUR. записът, към който сочи, не е тук: Receipts [\"x\"].", text, StringComparison.Ordinal);
        Assert.DoesNotContain("-11 EUR", text, StringComparison.Ordinal);
        Assert.Contains("…и още 2.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LostKeptAwayAndDeletedRecords_AreListed()
    {
        var deletedAt = new DateTimeOffset(2026, 12, 15, 12, 30, 0, TimeSpan.Zero);
        var text = SyncCheckupText.Format(
            new SyncCheckupResult(
                0,
                [],
                0,
                [new SyncRecord("Transactions", "-83.68 EUR Бензин")],
                [new DeletedRecord("Transactions", "-83.68 EUR Бензин", deletedAt)],
                [new WaitingRecord("Transactions", "-12.00 EUR Кафе", "записът, към който сочи, е изтрит: Receipts [\"x\"]")],
                [new DeletedRecord("Transactions", "-5.00 EUR Хляб", deletedAt, Here: false)]),
            CheckedAt);

        Assert.Contains("Записи, които липсваха тук без следа: 1. Връщат се сега.", text, StringComparison.Ordinal);
        Assert.Contains("• Transactions: -83.68 EUR Бензин.", text, StringComparison.Ordinal);
        Assert.Contains($"• {deletedAt.ToLocalTime():dd.MM HH:mm} Transactions: -83.68 EUR Бензин.", text, StringComparison.Ordinal);
        Assert.Contains("Записи, които липсват тук и не могат да се върнат: 1.", text, StringComparison.Ordinal);
        Assert.Contains("• Transactions: -12.00 EUR Кафе. записът, към който сочи, е изтрит: Receipts [\"x\"].", text, StringComparison.Ordinal);
        Assert.Contains("Плащания, изтрити на други устройства за последните 30 дни: 1.", text, StringComparison.Ordinal);
        Assert.Contains($"• {deletedAt.ToLocalTime():dd.MM HH:mm} -5.00 EUR Хляб.", text, StringComparison.Ordinal);
    }
}
