using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Goals;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A goal as „Умни пари“ wants it: what, why, how much, by when - and which money fills it.</summary>
public sealed partial class GoalEditorViewModel(IScoped<IGoalService> goals, IScoped<ILookupQueries> lookups, AppState state) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _why = string.Empty;

    [ObservableProperty]
    private string _target = string.Empty;

    [ObservableProperty]
    private DateTime? _by;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string _savedElsewhere = string.Empty;

    [ObservableProperty]
    private string _expectedReturn = string.Empty;

    public override string Title => _editingId is null ? "Нова цел" : "Цел";

    public bool IsEditing => _editingId is not null;

    public string Currency { get; } = Formats.BaseSymbol;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    /// <summary>Accounts kept only for this goal: their whole balance counts.</summary>
    public ObservableCollection<AccountToggle> Accounts { get; } = [];

    /// <summary>Money set aside from accounts that hold other money too: only these amounts count.</summary>
    public GoalSetAsidesEditor SetAsides { get; } = new();

    public async Task InitializeForNewAsync()
    {
        await LoadChoicesAsync();
        Owner = Owners.FirstOrDefault();
        By = DateTime.Today.AddYears(1);
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadChoicesAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var goal = (await goals.RunAsync(service => service.ListAsync(OwnerFilter.Everyone, today, CancellationToken.None)))
            .Goals.Single(g => g.Id == id);
        Name = goal.Name;
        Why = goal.Why;
        Target = Numbers.Text(goal.Target, "0.##");
        By = goal.By?.ToDateTime(TimeOnly.MinValue);
        Owner = Owners.FirstOrDefault(o => o.MemberId == goal.OwnerMemberId);
        SavedElsewhere = goal.SavedElsewhere == 0m ? string.Empty : Numbers.Text(goal.SavedElsewhere, "0.##");
        ExpectedReturn = goal.ExpectedReturnPercent is { } rate ? Numbers.Text(rate, "0.##") : string.Empty;
        foreach (var account in Accounts)
        {
            account.IsSelected = goal.AccountIds.Contains(account.Id);
        }

        SetAsides.Show(goal.SetAsides);

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (Numbers.Parse(Target) is not { } target || target <= 0m)
        {
            Error = "Въведи сумата на целта - „Умни пари“ иска целта да е конкретна.";
            return;
        }

        if (By is null)
        {
            Error = "Сложи срок - цел без срок остава мечта.";
            return;
        }

        var elsewhere = string.IsNullOrWhiteSpace(SavedElsewhere) ? 0m : Numbers.Parse(SavedElsewhere) ?? -1m;
        if (elsewhere < 0m)
        {
            Error = "„Събрано другаде“ трябва да е сума (или празно).";
            return;
        }

        decimal? expected = null;
        if (!string.IsNullOrWhiteSpace(ExpectedReturn))
        {
            if (Numbers.Parse(ExpectedReturn.TrimEnd('%', ' ')) is not { } rate)
            {
                Error = "Доходността е процент, напр. 6.";
                return;
            }

            expected = rate;
        }

        var input = new GoalInput(
            Name, Why, target, DateOnly.FromDateTime(By.Value), Owner?.MemberId,
            [.. Accounts.Where(a => a.IsSelected).Select(a => a.Id)], elsewhere, expected, SetAsides.ToInput());
        try
        {
            await goals.RunAsync(service => _editingId is { } id
                ? service.UpdateAsync(id, input, CancellationToken.None)
                : service.CreateAsync(input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>The first tap on Изтрий only asks.</summary>
    public DeleteConfirmation DeleteGuard { get; } = new();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        if (DeleteGuard.AskFirst())
        {
            return;
        }

        await goals.RunAsync(service => service.DeleteAsync(id, CancellationToken.None));
        Host?.Close();
        state.NotifyDataChanged();
    }

    private async Task LoadChoicesAsync()
    {
        var (members, accounts) = await lookups.RunAsync(async queries =>
            (await queries.MembersAsync(CancellationToken.None), await queries.AccountsAsync(CancellationToken.None)));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }

        Accounts.Clear();
        foreach (var a in accounts.Where(a => a.Type != nameof(Domain.Accounts.AccountType.Loan)).OrderBy(a => a.Name, StringComparer.CurrentCulture))
        {
            Accounts.Add(new AccountToggle(a.Id, a.Name));
        }

        SetAsides.ShowAccounts(Accounts.Select(a => new SetAsideAccount(a.Id, a.Name)));
    }
}

/// <summary>An account that may fill a goal.</summary>
public sealed partial class AccountToggle(Guid id, string name) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public Guid Id { get; } = id;

    public string Name { get; } = name;
}
