using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// "Раздели по категории": one payment as several categories (a Lidl receipt: food + clothes + household) that add
/// up to the paid amount. One row undoes the split.
/// </summary>
public sealed partial class SplitEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid _id;

    [ObservableProperty] private string _remaining = string.Empty;
    [ObservableProperty] private bool _isBalanced;
    [ObservableProperty] private bool _hasReceipt;
    [ObservableProperty] private string _receiptNote = string.Empty;

    public override string Title => "Раздели по категории";

    public override double Width => 620;

    public string TotalText { get; private set; } = string.Empty;

    public decimal Total { get; private set; }

    public string Currency { get; private set; } = Formats.BaseCurrency;

    public ObservableCollection<CategoryOption> Categories { get; } = [];

    public ObservableCollection<SplitRowViewModel> Rows { get; } = [];

    public async Task InitializeAsync(Guid transactionId)
    {
        _id = transactionId;
        var (details, categories, byReceipt) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<TransactionSplitService>().GetAsync(transactionId, CancellationToken.None),
            await sp.GetRequiredService<ILookupQueries>().CategoriesAsync(CancellationToken.None),
            await sp.GetRequiredService<Application.Receipts.ReceiptSplitService>().ProposeAsync(transactionId, CancellationToken.None)));
        HasReceipt = byReceipt.HasReceipt;
        var kind = details.Kind == TransactionKind.Expense ? CategoryKind.Expense : CategoryKind.Income;
        foreach (var c in categories.Where(c => c.Kind == kind).OrderBy(c => c.Name, StringComparer.CurrentCulture))
        {
            Categories.Add(c);
        }

        Total = details.Total;
        Currency = details.Currency;
        TotalText = Formats.Money(details.Total, details.Currency);
        foreach (var part in details.Parts)
        {
            AddRow(Categories.FirstOrDefault(c => c.Id == part.CategoryId), part.Amount);
        }

        if (Rows.Count == 1)
        {
            AddRow(null, null);
        }

        OnPropertyChanged(nameof(TotalText));
        Recalculate();
    }

    [RelayCommand]
    private void Add() => AddRow(null, null);

    /// <summary>Fills the parts from the receipt: each product in its budget category, the rest in the payment's.</summary>
    [RelayCommand]
    private async Task FromReceiptAsync()
    {
        Error = null;
        ReceiptNote = string.Empty;
        var proposal = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Receipts.ReceiptSplitService>().ProposeAsync(_id, CancellationToken.None));
        if (proposal.Problem is { } problem)
        {
            Error = problem;
            return;
        }

        if (!proposal.SplitsAnything)
        {
            ReceiptNote = "Продуктите от бележката нямат друга категория за бюджета. Задава се по желание от Цени → „Продукти в бюджета“.";
            return;
        }

        Rows.Clear();
        foreach (var part in proposal.Parts)
        {
            AddRow(Categories.FirstOrDefault(c => c.Id == part.CategoryId), part.Amount);
        }

        ReceiptNote = proposal.Unassigned.Count == 0
            ? "Попълнено от бележката. Провери и натисни „Запази“."
            : $"Попълнено от бележката. В категорията на плащането останаха: {string.Join(", ", proposal.Unassigned)}.";
        Recalculate();
    }

    /// <summary>Puts what's left of the payment into the row (or takes the excess out of it).</summary>
    internal void FillRemaining(SplitRowViewModel row)
    {
        var rest = Total - Rows.Where(r => r != row).Sum(r => r.Value ?? 0m);
        row.Amount = rest > 0m ? rest.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;
    }

    internal void Remove(SplitRowViewModel row)
    {
        if (Rows.Count > 1)
        {
            Rows.Remove(row);
            Recalculate();
        }
    }

    internal void Recalculate()
    {
        var rest = Total - Rows.Sum(r => r.Value ?? 0m);
        IsBalanced = rest == 0m;
        Remaining = rest switch
        {
            0m => "Частите са точно колкото плащането.",
            > 0m => $"Остават {Formats.Money(rest, Currency)} за разпределяне.",
            _ => $"Частите са с {Formats.Money(-rest, Currency)} повече от плащането.",
        };
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        var parts = Rows.Where(r => r.Value is > 0m || r.Category is not null).ToList();
        if (parts.Any(r => r.Category is null || r.Value is not > 0m))
        {
            Error = "Всеки ред трябва да има категория и сума (празните редове махни).";
            return;
        }

        try
        {
            await scopes.RunAsync(sp => sp.GetRequiredService<TransactionSplitService>()
                .SaveAsync(_id, parts.Select(r => new SplitPart(r.Category!.Id, r.Value!.Value)).ToList(), CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }

    private void AddRow(CategoryOption? category, decimal? amount) =>
        Rows.Add(new SplitRowViewModel(this, category, amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty));
}

/// <summary>One part: a category and its share of the payment.</summary>
public sealed partial class SplitRowViewModel : ObservableObject
{
    private readonly SplitEditorViewModel _owner;

    [ObservableProperty] private CategoryOption? _category;
    [ObservableProperty] private string _amount;

    public SplitRowViewModel(SplitEditorViewModel owner, CategoryOption? category, string amount)
    {
        _owner = owner;
        _category = category;
        _amount = amount;
    }

    public decimal? Value => Numbers.Parse(Amount);

    partial void OnAmountChanged(string value) => _owner.Recalculate();

    [RelayCommand]
    private void FillRemaining() => _owner.FillRemaining(this);

    [RelayCommand]
    private void Remove() => _owner.Remove(this);
}
