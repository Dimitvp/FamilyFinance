using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.IncomeReview;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Review of recorded incomes: each one gets a suggestion (income, refund, other people's money, loan)
/// and nothing changes until "Приложи".
/// </summary>
public sealed partial class IncomeReviewViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    [ObservableProperty]
    private string _summary = string.Empty;

    public override string Title => "Подреди постъпленията";

    public override double Width => 1180;

    public ObservableCollection<IncomeReviewItem> Rows { get; } = [];

    public async Task InitializeAsync()
    {
        var (rows, categories, accounts) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (
                await sp.GetRequiredService<IncomeReviewService>().ListAsync(CancellationToken.None),
                await lookups.CategoriesAsync(CancellationToken.None),
                await lookups.AccountsAsync(CancellationToken.None));
        });

        var targets = new TargetLists(categories, accounts);
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new IncomeReviewItem(row, targets, UpdateSummary));
        }

        UpdateSummary();
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Error = null;
        var decisions = Rows.Where(r => r.IsSelected && r.Changes).Select(r => r.ToDecision()).ToList();
        if (decisions.Count == 0)
        {
            Error = "Няма избрани промени.";
            return;
        }

        try
        {
            await scopes.RunAsync(sp => sp.GetRequiredService<IncomeReviewService>().ApplyAsync(decisions, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    private void UpdateSummary()
    {
        var chosen = Rows.Where(r => r.IsSelected && r.Changes).ToList();
        Summary = chosen.Count == 0
            ? $"{Rows.Count} постъпления — нищо избрано за промяна."
            : $"{chosen.Count} от {Rows.Count} ще се променят: "
              + string.Join(", ", chosen.GroupBy(r => r.Treatment.Label).Select(g => $"{g.Key.ToLowerInvariant()} {g.Count()}"));
    }
}

/// <summary>Choices shared by all rows: expense and income categories, accounts, existing loan accounts.</summary>
public sealed class TargetLists(IReadOnlyList<CategoryOption> categories, IReadOnlyList<AccountOption> accounts)
{
    public IReadOnlyList<TargetOption> Categories(CategoryKind kind)
    {
        var names = categories.ToDictionary(c => c.Id, c => c.Name);
        return categories.Where(c => c.Kind == kind)
            .Select(c => new TargetOption(ChoiceRef.Existing(c.Id), c.ParentId is { } p ? $"{names.GetValueOrDefault(p)} › {c.Name}" : c.Name))
            .OrderBy(o => o.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    public IReadOnlyList<TargetOption> Accounts(Func<AccountOption, bool> filter) =>
        accounts.Where(filter).Select(a => new TargetOption(ChoiceRef.Existing(a.Id), a.Name)).ToList();

    public static bool IsLoan(AccountOption account) => account.Type == nameof(Domain.Accounts.AccountType.Loan);
}

public sealed record TargetOption(ChoiceRef Ref, string Name)
{
    public override string ToString() => Name;
}

public sealed record TreatmentOption(IncomeTreatment Value, string Label, string TargetLabel)
{
    public static IReadOnlyList<TreatmentOption> All { get; } =
    [
        new(IncomeTreatment.KeepIncome, "Приход", "Приходна категория"),
        new(IncomeTreatment.Refund, "Възстановяване", "Намалява разход"),
        new(IncomeTreatment.HeldForOthers, "Чужди пари", "Платено от сметка"),
        new(IncomeTreatment.Loan, "Заем", "Сметка на заема"),
        new(IncomeTreatment.BalanceAdjustment, "Начално салдо", "—"),
    ];

    public override string ToString() => Label;
}

public sealed partial class IncomeReviewItem : ObservableObject
{
    private readonly IncomeReviewRow _row;
    private readonly TargetLists _targets;
    private readonly Action _changed;

    [ObservableProperty]
    private TreatmentOption _treatment;

    [ObservableProperty]
    private TargetOption? _target;

    [ObservableProperty]
    private bool _isSelected;

    public IncomeReviewItem(IncomeReviewRow row, TargetLists targets, Action changed)
    {
        _row = row;
        _targets = targets;
        _changed = changed;
        Date = row.OccurredAt.ToString("dd.MM.yyyy", Formats.Bulgarian);
        Note = string.IsNullOrWhiteSpace(row.Note) ? "—" : row.Note;
        Amount = Formats.Money(row.Amount.Amount, row.Amount.Currency.Code);
        Where = row.CategoryName is null ? row.AccountName : $"{row.AccountName} · {row.CategoryName}";
        _treatment = TreatmentOption.All.First(t => t.Value == row.Suggested);
        FillTargets(Suggestion(row.Suggested));
        _isSelected = Changes;
    }

    public string Date { get; }

    public string Note { get; }

    public string Amount { get; }

    public string Where { get; }

    public bool WasSuggested => _row.Suggested != IncomeTreatment.KeepIncome || _row.Category != ChoiceRef.None;

    public static IReadOnlyList<TreatmentOption> Treatments => TreatmentOption.All;

    public ObservableCollection<TargetOption> Targets { get; } = [];

    /// <summary>Whether applying this row changes anything (keeping an income in its category does not).</summary>
    public bool Changes => Treatment.Value != IncomeTreatment.KeepIncome || Target is not null;

    public IncomeDecision ToDecision() => Treatment.Value switch
    {
        IncomeTreatment.KeepIncome or IncomeTreatment.Refund => new IncomeDecision(_row.TransactionId, Treatment.Value, Target?.Ref ?? ChoiceRef.None, ChoiceRef.None),
        _ => new IncomeDecision(_row.TransactionId, Treatment.Value, ChoiceRef.None, Target?.Ref ?? ChoiceRef.None),
    };

    partial void OnTreatmentChanged(TreatmentOption value)
    {
        FillTargets(value.Value == _row.Suggested ? Suggestion(value.Value) : ChoiceRef.None);
        IsSelected = Changes;
        _changed();
    }

    partial void OnTargetChanged(TargetOption? value)
    {
        OnPropertyChanged(nameof(Changes));
        _changed();
    }

    partial void OnIsSelectedChanged(bool value) => _changed();

    private ChoiceRef Suggestion(IncomeTreatment treatment) =>
        treatment is IncomeTreatment.KeepIncome or IncomeTreatment.Refund ? _row.Category : _row.Account;

    /// <summary>Options for the chosen treatment, plus the suggested new item (a loan account, the treasurer category) when it does not exist yet.</summary>
    private void FillTargets(ChoiceRef suggested)
    {
        Targets.Clear();
        if (suggested.NewName is null && Treatment.Value == IncomeTreatment.Loan)
        {
            suggested = ChoiceRef.New("Заем");
        }

        if (suggested.NewName is { } newName)
        {
            Targets.Add(new TargetOption(suggested, $"+ нова: {newName}"));
        }

        var options = Treatment.Value switch
        {
            IncomeTreatment.KeepIncome => _targets.Categories(CategoryKind.Income),
            IncomeTreatment.Refund => _targets.Categories(CategoryKind.Expense),
            IncomeTreatment.Loan => _targets.Accounts(TargetLists.IsLoan),
            IncomeTreatment.BalanceAdjustment => [],
            _ => _targets.Accounts(a => !TargetLists.IsLoan(a)),
        };
        foreach (var option in options)
        {
            Targets.Add(option);
        }

        Target = Targets.FirstOrDefault(t => t.Ref == suggested);
    }
}
