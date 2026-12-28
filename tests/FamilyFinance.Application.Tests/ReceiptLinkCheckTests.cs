using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

/// <summary>When a receipt's linked payments look like another receipt's: another sum or another day. Times are not compared.</summary>
public sealed class ReceiptLinkCheckTests
{
    private static readonly DateTimeOffset Issued = new(2026, 11, 10, 18, 30, 0, TimeSpan.FromHours(2));
    private static readonly Money Total = Money.Eur(21.35m);

    private static LinkedPayment Paid(decimal? amount, TimeSpan? after = null) => new(Issued + (after ?? TimeSpan.Zero), amount);

    [Fact]
    public void OnePaymentOfTheSameSum_TheSameDay_IsFine_WhateverItsTime() =>
        Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.35m, TimeSpan.FromHours(-9))]));

    [Fact]
    public void TwoPaymentsFromTwoAccounts_ThatAddUp_AreFine() =>
        Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [Paid(20m), Paid(1.35m)]));

    [Fact]
    public void NoPayment_IsNotThisCheck() => Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, []));

    [Fact]
    public void ACentOfRounding_IsFine() => Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.34m)]));

    [Fact]
    public void ExtraPayments_SayHowManyAndHowMuch()
    {
        var problem = Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.35m), Paid(8.10m), Paid(12.00m)]));

        Assert.Equal(new PaymentsDoNotAddUp(3, 41.45m, 21.35m, "EUR"), problem);
    }

    [Fact]
    public void APaymentOfAnotherSum_IsReported() =>
        Assert.Equal(new PaymentsDoNotAddUp(1, 23.72m, 21.35m, "EUR"), Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(23.72m)])));

    [Fact]
    public void APaymentInACurrencyThatCantBeMatched_SkipsTheSum_ButNotTheDay()
    {
        var problem = Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(null, TimeSpan.FromDays(3))]));

        Assert.Equal(new PaymentOnAnotherDay(Issued.AddDays(3), Issued), problem);
    }

    [Fact]
    public void APaymentFromTheDayBefore_IsOnAnotherDay_EvenMinutesAway()
    {
        var justAfterMidnight = new DateTimeOffset(2026, 11, 11, 0, 10, 0, TimeSpan.FromHours(2));

        Assert.Equal(
            new PaymentOnAnotherDay(justAfterMidnight.AddMinutes(-20), justAfterMidnight),
            Assert.Single(ReceiptLinkCheck.Problems(justAfterMidnight, Total, [new LinkedPayment(justAfterMidnight.AddMinutes(-20), 21.35m)])));
    }

    [Fact]
    public void ValueIn_AddsUpTheSplitParts_InTheReceiptsCurrency()
    {
        var whole = Expense(Money.Eur(21.35m));
        var part = whole.SplitOff(Guid.NewGuid(), Money.Eur(5m), Guid.NewGuid());

        Assert.Equal(21.35m, ReceiptLinkCheck.ValueIn(Currency.Eur, [whole, part]));
    }

    [Fact]
    public void ValueIn_UsesTheAmountPaidAbroad_WhenTheReceiptIsInThatCurrency()
    {
        var ron = new Currency("RON");
        var payment = Expense(Money.Eur(10m));
        payment.RecordOriginalAmount(new Money(50.80m, ron));

        Assert.Equal(50.80m, ReceiptLinkCheck.ValueIn(ron, [payment]));
    }

    [Fact]
    public void ValueIn_TurnsEuroIntoLev_ForAnOldReceipt() =>
        Assert.Equal(19.56m, ReceiptLinkCheck.ValueIn(Currency.Bgn, [Expense(Money.Eur(10m))]));

    [Fact]
    public void ValueIn_IsNull_WhenTheCurrenciesCantBeMatched() =>
        Assert.Null(ReceiptLinkCheck.ValueIn(new Currency("USD"), [Expense(Money.Eur(10m))]));

    [Fact]
    public void AFreePaymentOfTheSameAmount_FromTheReceiptsDay_IsNamedAsTheLikelierOne()
    {
        var linked = new LinkedPayment(Issued.AddDays(-1), 21.35m, Guid.NewGuid(), "Card", "такса");
        var right = new LinkedPayment(Issued.AddHours(-10), 21.35m, Guid.NewGuid(), "Revolut", "аптека");
        var nextDay = new LinkedPayment(Issued.AddDays(1), 21.35m, Guid.NewGuid(), "Cash");
        var otherSum = new LinkedPayment(Issued, 9.99m, Guid.NewGuid(), "Cash");

        var problem = Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [linked], [nextDay, otherSum, right]));

        Assert.Equal(new BetterPaymentExists(linked, right), problem);
        Assert.True(ReceiptLinkCheck.IsLikelyWrong(problem));
    }

    [Fact]
    public void ALinkedPaymentFromTheReceiptsDay_IsKept_EvenIfAnEqualFreeOneIsThere()
    {
        var linked = new LinkedPayment(Issued.AddHours(-8), 21.35m, Guid.NewGuid());
        var alsoThatDay = new LinkedPayment(Issued, 21.35m, Guid.NewGuid());

        Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [linked], [alsoThatDay]));
    }

    [Fact]
    public void TwoReceiptsOfTheSameAmount_PaidCrosswise_AreSwapped()
    {
        var mine = new LinkedPayment(Issued.AddDays(-1), 21.35m, Guid.NewGuid(), "Card");
        var theirs = new TakenPayment(new LinkedPayment(Issued.AddHours(1), 21.35m, Guid.NewGuid(), "Revolut"), Guid.NewGuid(), Issued.AddDays(-1), "Аптека");
        var notCrosswise = new TakenPayment(new LinkedPayment(Issued, 21.35m, Guid.NewGuid()), Guid.NewGuid(), Issued.AddDays(1), "Друга");

        var problem = Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [mine], takenPayments: [notCrosswise, theirs]));

        Assert.Equal(new PaymentsSwapped(mine, theirs), problem);
        Assert.True(ReceiptLinkCheck.IsLikelyWrong(problem));
    }

    [Fact]
    public void APaymentFromAnotherDay_WithNothingThatFitsBetter_IsJustOnAnotherDay() =>
        Assert.False(ReceiptLinkCheck.IsLikelyWrong(Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.35m, TimeSpan.FromDays(2))]))));

    private static Transaction Expense(Money amount) =>
        Transaction.Expense(Guid.NewGuid(), Issued, amount, Guid.NewGuid(), Guid.NewGuid(), Ownership.Shared);
}
