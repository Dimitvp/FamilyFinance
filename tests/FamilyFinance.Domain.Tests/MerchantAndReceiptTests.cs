using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Domain.Tests;

public sealed class MerchantAndReceiptTests
{
    [Fact]
    public void Merchant_IsKnownByAnyOfItsNames()
    {
        var shop = new Merchant(Guid.NewGuid(), "Патрончето", "Веницвет 22 ЕООД", "207073412");
        shop.AddAlias("VETCLINIC 7", MerchantAliasSource.BankStatement);
        shop.AddAlias("Магазин хранителни стоки (Веницвет 22)", MerchantAliasSource.Receipt);

        Assert.True(shop.IsKnownAs("411111***0000#VETCLINIC 7 Sofiya"));
        Assert.True(shop.IsKnownAs("ЕИК 207073412"));
        Assert.True(shop.IsKnownAs("патрончето"));
        Assert.False(shop.IsKnownAs("FANTASTICO GROUP LTD"));
    }

    [Fact]
    public void Merchant_DuplicateAlias_IsIgnored()
    {
        var shop = new Merchant(Guid.NewGuid(), "Лидл");
        shop.AddAlias("LIDL BULGARIA", MerchantAliasSource.BankStatement);
        shop.AddAlias("lidl bulgaria", MerchantAliasSource.BankStatement);

        Assert.Single(shop.Aliases);
    }

    [Fact]
    public void Merchant_Renamed_IsStillKnownByItsFormerName()
    {
        var shop = new Merchant(Guid.NewGuid(), "Патеончето");

        shop.Rename("Патрончето");

        Assert.Equal("Патрончето", shop.DisplayName);
        Assert.True(shop.IsNamed("патеончето"));
    }

    [Fact]
    public void Merchant_RenamedOnlyInCase_GetsNoAlias()
    {
        var shop = new Merchant(Guid.NewGuid(), "хеликон");

        shop.Rename("Хеликон");

        Assert.Equal("Хеликон", shop.DisplayName);
        Assert.Empty(shop.Aliases);
    }

    [Fact]
    public void Merchant_Absorb_TakesTheOthersNames_AndOnlyTheDataItLacks()
    {
        var category = Guid.NewGuid();
        var keep = new Merchant(Guid.NewGuid(), "Ябълка", "Ябълка ЕООД");
        var other = new Merchant(Guid.NewGuid(), "Ябалка", "Круша ООД", "123456789");
        other.AddAlias("YABALKA SOFIA", MerchantAliasSource.BankStatement);
        other.SetDefaultCategory(category);

        keep.Absorb(other);

        Assert.All(["Ябалка", "Круша ООД", "YABALKA SOFIA"], name => Assert.True(keep.IsNamed(name)));
        Assert.Equal(("Ябълка", "Ябълка ЕООД", "123456789", category), (keep.DisplayName, keep.LegalName, keep.Eik, keep.DefaultCategoryId));
    }

    [Fact]
    public void FindKnownAs_PrefersTheExactName_OverAnAliasInsideTheText()
    {
        var chain = new Merchant(Guid.NewGuid(), "Ягода");
        chain.AddAlias("Ягода", MerchantAliasSource.Receipt);
        var corner = new Merchant(Guid.NewGuid(), "Магазин Ягода");
        Merchant[] all = [chain, corner];

        Assert.Same(corner, all.FindKnownAs("магазин ягода "));
        Assert.Same(chain, all.FindKnownAs("Ягода (Младост)"));
        Assert.Null(all.FindKnownAs("Малина"));
    }

    [Fact]
    public void Receipt_TotalInAnotherCurrencyThanItsLines_IsRejected()
    {
        var receipt = new Receipt(Guid.NewGuid(), "Кафене", DateTimeOffset.Now, Money.Eur(23m), Ownership.Shared);
        receipt.AddLine("Лате", 1m, QuantityUnit.Piece, Money.Eur(23m), Money.Eur(23m));
        var lei = new Money(23m, Currency.Ron);

        Assert.Throws<CurrencyMismatchException>(() => receipt.CorrectTotal(lei));

        receipt.ClearLines();
        receipt.CorrectTotal(lei);
        Assert.Equal(lei, receipt.Total);
    }

    [Fact]
    public void Receipt_PaidFromTwoAccounts_IsLinkedToBothExpenses()
    {
        // Lidl 10.11: 112.61 paid as 75.00 meal vouchers + 37.61 card.
        var receipt = new Receipt(Guid.NewGuid(), "Lidl", DateTimeOffset.Now, Money.Eur(112.61m), Ownership.Shared);
        receipt.AttachImage("7e0206b1.jpg");
        receipt.AttachImage("56efce12.jpg");
        var vouchers = Transaction.Expense(Guid.NewGuid(), DateTimeOffset.Now, Money.Eur(75m), Guid.NewGuid(), Guid.NewGuid(), Ownership.Shared);
        var card = Transaction.Expense(Guid.NewGuid(), DateTimeOffset.Now, Money.Eur(37.61m), Guid.NewGuid(), Guid.NewGuid(), Ownership.Shared);

        vouchers.AttachReceipt(receipt.Id);
        card.AttachReceipt(receipt.Id);

        Assert.Equal(receipt.Total, vouchers.Amount + card.Amount);
        Assert.Equal(2, receipt.Images.Count);
    }

    [Fact]
    public void Transaction_ForeignCardPayment_ExposesBankRate()
    {
        var dinner = Transaction.Expense(Guid.NewGuid(), DateTimeOffset.Now, Money.Eur(39.09m), Guid.NewGuid(), Guid.NewGuid(), Ownership.Shared);
        dinner.RecordOriginalAmount(new Money(208m, Currency.Ron));

        Assert.Equal(5.321054m, dinner.ExchangeRate);
    }
}
