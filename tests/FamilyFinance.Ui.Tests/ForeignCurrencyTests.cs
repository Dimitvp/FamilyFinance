using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Currencies;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests;

/// <summary>An account in another currency, and a euro card used abroad.</summary>
public sealed class ForeignCurrencyTests
{
    private static readonly CurrencyRates Rates = new(new Currency("EUR"),
    [
        new CurrencyRate(Guid.NewGuid(), new Currency("USD"), 1.10m, new DateOnly(2026, 12, 1)),
        new CurrencyRate(Guid.NewGuid(), new Currency("GBP"), 0.85m, new DateOnly(2026, 12, 1)),
    ]);

    [Fact]
    public void TheCurrenciesWithARate_AreOfferedForPayingAbroad_InOrder()
    {
        var currency = Loaded();

        Assert.Equal(["GBP", "USD"], currency.PaidCurrencies);
        Assert.Equal("GBP", currency.PaidCurrency);
    }

    [Fact]
    public void AnAccountInAnotherCurrency_AsksForTheBaseAmount_AndEstimatesIt()
    {
        var currency = Loaded();

        currency.Follow("USD", "110", isTransfer: false);

        Assert.True(currency.IsForeignAccount);
        Assert.False(currency.CanPayAbroad);
        Assert.Contains("по курса", currency.EuroEstimate, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAccountInACurrencyWithoutARate_SaysSo()
    {
        var currency = Loaded();

        currency.Follow("CHF", "10", isTransfer: false);

        Assert.StartsWith("няма курс за CHF", currency.EuroEstimate, StringComparison.Ordinal);
    }

    [Fact]
    public void ABaseCurrencyAccount_CanPayAbroad_ButNotInATransfer()
    {
        var currency = Loaded();

        currency.Follow("EUR", "10", isTransfer: false);
        Assert.True(currency.CanPayAbroad);
        Assert.False(currency.IsForeignAccount);

        currency.Follow("EUR", "10", isTransfer: true);
        Assert.False(currency.CanPayAbroad);
    }

    [Fact]
    public void PaidAbroadWithNoAmountYet_SuggestsTheAmountByTheRate()
    {
        var currency = Loaded();
        currency.Follow("EUR", string.Empty, isTransfer: false);
        currency.PaidCurrency = "USD";
        string? suggested = null;
        currency.AmountSuggested += (_, amount) => suggested = amount;

        currency.PaidAmount = "110";

        Assert.Equal("100.00", suggested);
    }

    [Fact]
    public void PaidAbroadWithAnAmountTyped_SuggestsNothing()
    {
        var currency = Loaded();
        currency.Follow("EUR", "98.50", isTransfer: false);
        var suggested = false;
        currency.AmountSuggested += (_, _) => suggested = true;

        currency.PaidAmount = "110";

        Assert.False(suggested);
    }

    [Fact]
    public void WhatIsSaved_DependsOnTheAccount()
    {
        var currency = Loaded();
        currency.AmountInBase = "95";
        currency.PaidAbroad = true;
        currency.PaidAmount = "120";

        currency.Follow("USD", "110", isTransfer: false);
        Assert.Equal(95m, currency.AmountInBaseValue);
        Assert.Null(currency.PaidAmountValue);
        Assert.Null(currency.PaidCurrencyValue);

        currency.Follow("EUR", "110", isTransfer: false);
        Assert.Null(currency.AmountInBaseValue);
        Assert.Equal(120m, currency.PaidAmountValue);
        Assert.Equal("GBP", currency.PaidCurrencyValue);
    }

    [Fact]
    public void ASavedPayment_InACurrencyNoLongerInTheSettings_IsStillShown()
    {
        var currency = Loaded();
        currency.Follow("EUR", "50", isTransfer: false);

        currency.Show(null, 5000m, "JPY");

        Assert.True(currency.PaidAbroad);
        Assert.Equal("5000", currency.PaidAmount);
        Assert.Equal("JPY", currency.PaidCurrency);
        Assert.Contains("JPY", currency.PaidCurrencies);
        Assert.Equal("Добави валутата и курса в Настройки → Валути.", currency.PaidNote);
    }

    private static ForeignCurrencyViewModel Loaded()
    {
        var currency = new ForeignCurrencyViewModel();
        currency.Load(Rates);
        return currency;
    }
}
