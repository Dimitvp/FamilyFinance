using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Goals;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>An account money can be set aside from.</summary>
public sealed record SetAsideAccount(Guid Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The goal editor's „Заделени пари“: amounts set aside for the goal from accounts that hold other money too.
/// The money stays in the account; the goal counts only these amounts, not the account's whole balance.
/// </summary>
public sealed partial class GoalSetAsidesEditor : ObservableObject
{
    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private SetAsideAccount? _account;

    [ObservableProperty]
    private DateTime? _on = DateTime.Today;

    [ObservableProperty]
    private string? _error;

    public ObservableCollection<SetAsideAccount> Accounts { get; } = [];

    /// <summary>Newest first.</summary>
    public ObservableCollection<SetAsideRow> Rows { get; } = [];

    public string Total => $"Заделено общо: {Formats.Money(Rows.Sum(r => r.Amount))}";

    public bool HasRows => Rows.Count > 0;

    public void ShowAccounts(IEnumerable<SetAsideAccount> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        Accounts.Clear();
        foreach (var account in accounts)
        {
            Accounts.Add(account);
        }

        Account ??= Accounts.FirstOrDefault();
    }

    public void Show(IEnumerable<GoalSetAsideView> setAsides)
    {
        ArgumentNullException.ThrowIfNull(setAsides);
        Rows.Clear();
        foreach (var s in setAsides.OrderByDescending(s => s.On))
        {
            Rows.Add(new SetAsideRow(s.Id, s.On, s.AccountId, s.AccountName, s.Amount, Remove));
        }

        Changed();
    }

    /// <summary>The set-asides as the goal will keep them.</summary>
    public IReadOnlyList<GoalSetAside> ToInput() => [.. Rows.Select(r => new GoalSetAside(r.Id, r.On, r.AccountId, r.Amount))];

    /// <summary>Adds what is typed; a minus in front takes money back.</summary>
    [RelayCommand]
    private void Add()
    {
        Error = null;
        if (Numbers.Parse(Amount) is not { } amount || amount == 0m)
        {
            Error = "Въведи колко си заделил (с минус, ако си взел обратно).";
            return;
        }

        if (Account is not { } account)
        {
            Error = "Избери от коя сметка.";
            return;
        }

        var on = DateOnly.FromDateTime(On ?? DateTime.Today);
        if (Rows.Sum(r => r.Amount) + amount < 0m)
        {
            Error = "Не може да вземеш обратно повече, отколкото е заделено.";
            return;
        }

        var index = Rows.TakeWhile(r => r.On >= on).Count();
        Rows.Insert(index, new SetAsideRow(Guid.NewGuid(), on, account.Id, account.Name, amount, Remove));
        Amount = string.Empty;
        Changed();
    }

    private void Remove(SetAsideRow row)
    {
        Rows.Remove(row);
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(HasRows));
    }
}

/// <summary>One amount set aside: when, from which account, how much.</summary>
public sealed class SetAsideRow
{
    public SetAsideRow(Guid id, DateOnly on, Guid accountId, string accountName, decimal amount, Action<SetAsideRow> remove)
    {
        Id = id;
        On = on;
        AccountId = accountId;
        Amount = amount;
        Text = $"{on.ToString("dd.MM.yyyy", Formats.Bulgarian)} · {accountName}";
        AmountText = (amount > 0m ? "+" : string.Empty) + Formats.Money(amount);
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public Guid Id { get; }

    public DateOnly On { get; }

    public Guid AccountId { get; }

    public decimal Amount { get; }

    public string Text { get; }

    public string AmountText { get; }

    public bool IsTakenBack => Amount < 0m;

    public IRelayCommand RemoveCommand { get; }
}
