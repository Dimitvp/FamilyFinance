using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests;

/// <summary>Ticking the expense that paid a receipt, among the expenses around its date.</summary>
public sealed class ReceiptPaymentsTests
{
    private static readonly DateTimeOffset Saturday = new(2026, 12, 12, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    public void ThePaymentLinkedToTheReceipt_IsTickedAndFirst()
    {
        var payments = new ReceiptPaymentsViewModel();
        var other = Choice(12.50m);
        var linked = Choice(30m, isLinked: true);

        payments.Show([other, linked]);

        Assert.Equal([linked.Id, other.Id], payments.Rows.Select(r => r.Id));
        Assert.Equal([linked.Id], payments.ChosenIds);
        Assert.True(payments.HasRows);
    }

    [Fact]
    public void PaymentsRemembered_AreTickedWhenShown()
    {
        var payments = new ReceiptPaymentsViewModel();
        var paid = Choice(30m);
        payments.Remember([paid.Id]);

        payments.Show([Choice(10m), paid]);

        Assert.Equal([paid.Id], payments.ChosenIds);
        Assert.Equal(paid.Id, payments.Rows[0].Id);
    }

    [Fact]
    public void WhenTheDateMoves_WhatWasTicked_StaysTicked_AndWhatWasUnticked_StaysUnticked()
    {
        var payments = new ReceiptPaymentsViewModel();
        var first = Choice(10m);
        var second = Choice(20m);
        payments.Remember([second.Id]);
        payments.Show([first, second]);
        payments.Rows.Single(r => r.Id == first.Id).IsChosen = true;
        payments.Rows.Single(r => r.Id == second.Id).IsChosen = false;

        payments.Show([first, second, Choice(5m)]);

        Assert.Equal([first.Id], payments.ChosenIds);
    }

    [Fact]
    public void WithoutExpensesNearby_TheNoteSaysTheReceiptIsSavedWithoutAPayment()
    {
        var payments = new ReceiptPaymentsViewModel();

        payments.Show([]);

        Assert.False(payments.HasRows);
        Assert.Contains($"±{ReceiptPaymentsViewModel.WindowDays} дни", payments.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOnlyExpenseThatDayWithTheTotal_IsTicked()
    {
        var payments = new ReceiptPaymentsViewModel();
        var match = Choice(23.40m);
        payments.Show([Choice(10m), match, Choice(23.40m, daysLater: 1)]);

        payments.ChooseTheOnlyPaymentOf(23.40m, "EUR", DateOnly.FromDateTime(Saturday.DateTime));

        Assert.Equal([match.Id], payments.ChosenIds);
    }

    [Fact]
    public void TwoExpensesWithTheTotal_NeitherIsTicked()
    {
        var payments = new ReceiptPaymentsViewModel();
        payments.Show([Choice(23.40m), Choice(23.40m)]);

        payments.ChooseTheOnlyPaymentOf(23.40m, "EUR", DateOnly.FromDateTime(Saturday.DateTime));

        Assert.Empty(payments.ChosenIds);
    }

    [Fact]
    public void APaymentAlreadyTicked_IsNotReplaced()
    {
        var payments = new ReceiptPaymentsViewModel();
        var linked = Choice(5m, isLinked: true);
        payments.Show([linked, Choice(23.40m)]);

        payments.ChooseTheOnlyPaymentOf(23.40m, "EUR", DateOnly.FromDateTime(Saturday.DateTime));

        Assert.Equal([linked.Id], payments.ChosenIds);
    }

    [Fact]
    public void TheOnlyExpenseWithTheTotal_IsNotTakenFromAnotherReceipt()
    {
        var payments = new ReceiptPaymentsViewModel();
        payments.Show([Choice(23.40m, paysAnother: new ReceiptLabel("Аптека Лайка", Saturday, 23.40m, "EUR"))]);

        payments.ChooseTheOnlyPaymentOf(23.40m, "EUR", DateOnly.FromDateTime(Saturday.DateTime));

        Assert.Empty(payments.ChosenIds);
    }

    [Fact]
    public void AnExpenseWithTheSameNumber_InAnotherCurrency_IsNotTicked()
    {
        var payments = new ReceiptPaymentsViewModel();
        payments.Show([Choice(23.40m)]);

        payments.ChooseTheOnlyPaymentOf(23.40m, "RON", DateOnly.FromDateTime(Saturday.DateTime));

        Assert.Empty(payments.ChosenIds);
    }

    [Fact]
    public void AnExpenseFromAnAccountInAnotherCurrency_ShowsThatCurrency()
    {
        var payments = new ReceiptPaymentsViewModel();

        payments.Show([Choice(74m, currency: "RON")]);

        Assert.Equal("74,00 RON", payments.Rows[0].Amount);
    }

    [Fact]
    public void AnExpensePayingAnotherReceipt_SaysWhich()
    {
        var payments = new ReceiptPaymentsViewModel();
        payments.Show([Choice(23.40m, paysAnother: new ReceiptLabel("Аптека Лайка", Saturday, 23.40m, "EUR")), Choice(5m)]);

        Assert.True(payments.Rows[0].PaysAnother);
        Assert.Contains("„Аптека Лайка“ от 12.12.2026, 18:30", payments.Rows[0].PaysAnotherText, StringComparison.Ordinal);
        Assert.False(payments.Rows[1].PaysAnother);
        Assert.Empty(payments.Rows[1].PaysAnotherText);
    }

    private static ReceiptPaymentChoice Choice(decimal amount, bool isLinked = false, int daysLater = 0, ReceiptLabel? paysAnother = null, string currency = "EUR") =>
        new(Guid.NewGuid(), Saturday.AddDays(daysLater), "Карта", amount, currency, "Храна", null, isLinked, paysAnother);
}
