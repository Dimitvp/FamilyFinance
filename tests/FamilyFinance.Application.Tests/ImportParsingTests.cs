using FamilyFinance.Application.Import;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Application.Tests;

public sealed class ImportParsingTests
{
    private readonly KeywordAccountTypeClassifier _classifier = new(["SXR8"]);

    [Theory]
    [InlineData("При курс 5.178 =518", 100, 518)]
    [InlineData("курс 5,178", 100, 517.80)]
    public void ExchangeNote_ReceivedAmountIsParsed(string note, decimal given, decimal expected)
    {
        Assert.True(ExchangeNoteParser.TryParseReceivedAmount(note, given, out var received));
        Assert.Equal(expected, received);
    }

    [Fact]
    public void ExchangeNote_WithoutNumbers_IsNotParsed()
    {
        Assert.False(ExchangeNoteParser.TryParseReceivedAmount("Смяна в лей", 100m, out _));
    }

    [Theory]
    [InlineData("TBI bank", AccountType.BankCurrent)]
    [InlineData("TBI bank ваканция", AccountType.SavingsPot)]
    [InlineData("TBI телефон кредит", AccountType.Loan)]
    [InlineData("Bulstrad", AccountType.InsuranceInvestment)]
    [InlineData("Edenred+", AccountType.Voucher)]
    [InlineData("SXR8", AccountType.Brokerage)]
    [InlineData("Cash Lei", AccountType.Cash)]
    public void Classifier_RecognisesUsersAccounts(string name, AccountType expected)
    {
        Assert.Equal(expected, _classifier.Classify(name).Type);
    }

    [Fact]
    public void Classifier_EmergencyFundIsFlagged()
    {
        Assert.True(_classifier.Classify("TBI bank авариен фонд").IsEmergencyFund);
    }

    [Theory]
    [InlineData("🍜 Food", "Food", "🍜")]
    [InlineData("✈️Vacation", "Vacation", "✈️")]
    [InlineData("🧘🏼 Health", "Health", "🧘🏼")]
    [InlineData("Petty cash", "Petty cash", null)]
    public void CategoryName_IconIsSeparated(string raw, string name, string? icon)
    {
        var parsed = CategoryNameParser.Parse(raw);

        Assert.Equal(name, parsed.Name);
        Assert.Equal(icon, parsed.Icon);
    }

    [Theory]
    [InlineData("Food", BudgetGroup.Food)]
    [InlineData("Bills", BudgetGroup.Utilities)]
    [InlineData("Petty cash", BudgetGroup.Other)]
    public void BudgetGroup_IsMappedToStoyneTable(string category, BudgetGroup expected)
    {
        Assert.Equal(expected, BudgetGroupMapper.Map(category));
    }
}
