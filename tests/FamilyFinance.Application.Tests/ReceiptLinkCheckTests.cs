using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

/// <summary>When a receipt's linked payments look like another receipt's: the sum or the time is far off.</summary>
public sealed class ReceiptLinkCheckTests
{
    private static readonly DateTimeOffset Issued = new(2026, 11, 10, 18, 30, 0, TimeSpan.FromHours(2));
    private static readonly Money Total = Money.Eur(21.35m);

    private static LinkedPayment Paid(decimal? amount, TimeSpan? after = null) => new(Issued + (after ?? TimeSpan.Zero), amount);

    [Fact]
    public void OnePaymentOfTheSameSum_AtTheSameTime_IsFine() =>
        Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.35m, TimeSpan.FromSeconds(40))]));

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
    public void APaymentInACurrencyThatCantBeMatched_SkipsTheSum_ButNotTheTime()
    {
        var problem = Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(null, TimeSpan.FromDays(3))]));

        Assert.Equal(new PaymentOnAnotherDay(Issued.AddDays(3), Issued), problem);
    }

    [Fact]
    public void APaymentHoursAwayTheSameDay_IsAtAnotherTime() =>
        Assert.IsType<PaymentAtAnotherTime>(Assert.Single(ReceiptLinkCheck.Problems(Issued, Total, [Paid(21.35m, TimeSpan.FromHours(-5))])));

    [Fact]
    public void APaymentJustAfterMidnight_WithinTheTolerance_IsFine()
    {
        var lateReceipt = new DateTimeOffset(2026, 11, 10, 23, 50, 0, TimeSpan.FromHours(2));

        Assert.Empty(ReceiptLinkCheck.Problems(lateReceipt, Total, [new LinkedPayment(lateReceipt.AddMinutes(30), 21.35m)]));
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
    public void AFreePaymentOfTheSameAmount_NearTheReceipt_IsNamedAsTheLikelierOne()
    {
        var linked = new LinkedPayment(Issued.AddHours(-27), 21.35m, Guid.NewGuid(), "Card", "такса");
        var right = new LinkedPayment(Issued.AddMinutes(64), 21.35m, Guid.NewGuid(), "Revolut", "аптека");
        var tooFar = new LinkedPayment(Issued.AddDays(1), 21.35m, Guid.NewGuid(), "Cash");
        var otherSum = new LinkedPayment(Issued.AddMinutes(5), 9.99m, Guid.NewGuid(), "Cash");

        var problems = ReceiptLinkCheck.Problems(Issued, Total, [linked], [tooFar, otherSum, right]);

        Assert.Equal(new BetterPaymentExists(linked, right), problems[0]);
        Assert.IsType<PaymentOnAnotherDay>(Assert.Single(problems.Skip(1)));
    }

    [Fact]
    public void ALinkedPaymentNearTheReceipt_IsKept_EvenIfAnEqualOneIsNearer()
    {
        var linked = new LinkedPayment(Issued.AddHours(2), 21.35m, Guid.NewGuid());
        var nearer = new LinkedPayment(Issued.AddMinutes(1), 21.35m, Guid.NewGuid());

        Assert.Empty(ReceiptLinkCheck.Problems(Issued, Total, [linked], [nearer]));
    }

    [Fact]
    public void AFreePaymentFartherThanTheLinkedOne_IsNotLikelier()
    {
        var linked = new LinkedPayment(Issued.AddHours(-5), 21.35m, Guid.NewGuid());
        var farther = new LinkedPayment(Issued.AddHours(-6), 21.35m, Guid.NewGuid());

        Assert.DoesNotContain(ReceiptLinkCheck.Problems(Issued, Total, [linked], [farther]), p => p is BetterPaymentExists);
    }

    private static Transaction Expense(Money amount) =>
        Transaction.Expense(Guid.NewGuid(), Issued, amount, Guid.NewGuid(), Guid.NewGuid(), Ownership.Shared);
}
