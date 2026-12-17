using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Domain.Tests;

public sealed class TransactionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 10, 0, 0, TimeSpan.FromHours(2));
    private static readonly Guid Card = Guid.NewGuid();
    private static readonly Guid Cash = Guid.NewGuid();

    [Fact]
    public void Expense_ReducesAccountBalance()
    {
        var expense = Transaction.Expense(Guid.NewGuid(), Now, Money.Eur(20.22m), Card, Guid.NewGuid(), Ownership.Shared);

        Assert.Equal(Money.Eur(-20.22m), expense.EffectOn(Card));
        Assert.Equal(Money.Eur(0m), expense.EffectOn(Cash));
    }

    [Fact]
    public void ThePaymentEnteredTwice_InTheSameMinute_LooksLikeItself_ButNotAnotherAmountOrMinute()
    {
        var fuel = Transaction.Expense(Guid.NewGuid(), Now.AddSeconds(53), Money.Eur(83.68m), Card, Guid.NewGuid(), Ownership.Shared, "Бензин");
        var again = Transaction.Expense(Guid.NewGuid(), Now.AddSeconds(5), Money.Eur(83.68m), Card, Guid.NewGuid(), Ownership.Shared);

        Assert.True(again.LooksLike(fuel)); // the category and note may differ: the money is what counts twice
        Assert.False(Transaction.Expense(Guid.NewGuid(), Now.AddMinutes(1), Money.Eur(83.68m), Card, Guid.NewGuid(), Ownership.Shared).LooksLike(fuel));
        Assert.False(Transaction.Expense(Guid.NewGuid(), Now, Money.Eur(83.69m), Card, Guid.NewGuid(), Ownership.Shared).LooksLike(fuel));
        Assert.False(Transaction.Expense(Guid.NewGuid(), Now, Money.Eur(83.68m), Cash, Guid.NewGuid(), Ownership.Shared).LooksLike(fuel));
        Assert.False(Transaction.Income(Guid.NewGuid(), Now, Money.Eur(83.68m), Card, Guid.NewGuid(), Ownership.Shared).LooksLike(fuel));
    }

    [Fact]
    public void Transfer_MovesMoneyBetweenAccounts()
    {
        var atm = Transaction.Transfer(Guid.NewGuid(), Now, Money.Eur(20m), Card, Cash, Ownership.Shared);

        Assert.Equal(Money.Eur(-20m), atm.EffectOn(Card));
        Assert.Equal(Money.Eur(20m), atm.EffectOn(Cash));
    }

    [Fact]
    public void Transfer_WithExchange_CreditsTargetAmount()
    {
        var lei = Guid.NewGuid();
        var exchange = Transaction.Transfer(Guid.NewGuid(), Now, Money.Eur(100.04m), Cash, lei, Ownership.Shared, targetAmount: new Money(518m, Currency.Ron));

        Assert.Equal(new Money(518m, Currency.Ron), exchange.EffectOn(lei));
    }

    [Fact]
    public void Transfer_ToSameAccount_Throws()
    {
        Assert.Throws<DomainException>(() => Transaction.Transfer(Guid.NewGuid(), Now, Money.Eur(1m), Card, Card, Ownership.Shared));
    }

    [Fact]
    public void Expense_NonPositiveAmount_Throws()
    {
        Assert.Throws<DomainException>(() => Transaction.Expense(Guid.NewGuid(), Now, Money.Eur(0m), Card, Guid.NewGuid(), Ownership.Shared));
    }

    [Fact]
    public void Adjustment_AllowsNegativeDelta()
    {
        var adjustment = Transaction.Adjustment(Guid.NewGuid(), Now, Money.Eur(-3.5m), Card, Ownership.Shared);

        Assert.Equal(Money.Eur(-3.5m), adjustment.EffectOn(Card));
    }

    [Fact]
    public void Recategorize_Transfer_Throws()
    {
        var transfer = Transaction.Transfer(Guid.NewGuid(), Now, Money.Eur(1m), Card, Cash, Ownership.Shared);

        Assert.Throws<DomainException>(() => transfer.Recategorize(Guid.NewGuid()));
    }
}
