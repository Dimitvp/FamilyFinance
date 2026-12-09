using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Setup;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Ui.ViewModels.Pages;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// The first start for a new household, step by step: who is in the family, which accounts there are with today's
/// balances, and a first set of categories (the rows of Стойне's budget). It writes the same <see cref="SetupData"/>
/// as the starting-data file, through <see cref="SetupImportService"/>, so it can also be run later to add more.
/// </summary>
public sealed partial class SetupWizardViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    public const int Steps = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFamilyStep), nameof(IsAccountsStep), nameof(IsCategoriesStep), nameof(IsDoneStep), nameof(StepTitle), nameof(CanGoBack), nameof(IsLastStep))]
    private int _step;

    public override string Title => "Първоначална настройка";

    public override double Width => 860;

    public static IReadOnlyList<RoleOption> Roles { get; } =
        [new(MemberRole.Self, "Аз"), new(MemberRole.Spouse, "Съпруг(а)"), new(MemberRole.Child, "Дете"), new(MemberRole.Other, "Друг (родител, баба…)")];

    public static IReadOnlyList<TypeOption> AccountTypes { get; } = AccountsPageViewModel.Types
        .OrderBy(t => t.Value.Order)
        .Select(t => new TypeOption(Enum.Parse<AccountType>(t.Key), t.Value.Title))
        .ToList();

    public ObservableCollection<WizardMember> Members { get; } = [];

    public ObservableCollection<WizardAccount> Accounts { get; } = [];

    /// <summary>"Общо семейство" and the members, for the owner of each account.</summary>
    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public ObservableCollection<WizardCategory> IncomeCategories { get; } = [];

    public ObservableCollection<WizardCategory> ExpenseCategories { get; } = [];

    public bool IsFamilyStep => Step == 0;

    public bool IsAccountsStep => Step == 1;

    public bool IsCategoriesStep => Step == 2;

    public bool IsDoneStep => Step == 3;

    public bool CanGoBack => Step > 0;

    public bool IsLastStep => Step == Steps - 1;

    public string StepTitle => Step switch
    {
        0 => "1 от 4 · Семейството",
        1 => "2 от 4 · Сметките и колко има в тях днес",
        2 => "3 от 4 · Категориите",
        _ => "4 от 4 · Готово",
    };

    [ObservableProperty]
    private string _summary = string.Empty;

    /// <summary>The currency reports total in; can be chosen only while nothing has been entered yet.</summary>
    [ObservableProperty]
    private string _baseCurrency = Formats.BaseCurrency;

    [ObservableProperty]
    private bool _canChooseBaseCurrency;

    /// <summary>The currency new accounts were given, so they follow when the base currency is changed.</summary>
    private string _newAccountsCurrency = Formats.BaseCurrency;

    /// <summary>Shows what is already there (read only) and suggests a start when the app is empty.</summary>
    public async Task InitializeAsync()
    {
        var (members, accounts, categories) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.MembersAsync(CancellationToken.None), await lookups.AccountsAsync(CancellationToken.None), await lookups.CategoriesAsync(CancellationToken.None));
        });
        CanChooseBaseCurrency = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Currencies.BaseCurrencyService>().CanChangeAsync(CancellationToken.None));

        foreach (var m in members)
        {
            Members.Add(new WizardMember(m.Name, Roles.First(r => r.Value == m.Role), isExisting: true));
        }

        if (Members.Count == 0)
        {
            Members.Add(new WizardMember(string.Empty, Roles[0], isExisting: false));
        }

        foreach (var a in accounts)
        {
            var type = AccountTypes.FirstOrDefault(t => t.Value.ToString() == a.Type) ?? AccountTypes[0];
            Accounts.Add(new WizardAccount(a.Name, type, a.Currency, null, isExisting: true));
        }

        if (Accounts.Count == 0)
        {
            Accounts.Add(new WizardAccount("Разплащателна сметка", AccountTypes.First(t => t.Value == AccountType.BankCurrent), Formats.BaseCurrency, null, isExisting: false));
            Accounts.Add(new WizardAccount("В брой", AccountTypes.First(t => t.Value == AccountType.Cash), Formats.BaseCurrency, null, isExisting: false));
        }

        var existing = categories.Select(c => (c.Name.ToUpperInvariant(), c.Kind)).ToHashSet();
        foreach (var c in StarterCategories.All)
        {
            var row = new WizardCategory(c, existing.Contains((c.Name.ToUpperInvariant(), c.Kind)));
            (c.Kind == CategoryKind.Income ? IncomeCategories : ExpenseCategories).Add(row);
        }
    }

    [RelayCommand]
    private void AddMember() => Members.Add(new WizardMember(string.Empty, Roles[Members.Any(m => m.Role.Value == MemberRole.Self) ? 2 : 0], isExisting: false));

    [RelayCommand]
    private void RemoveMember(WizardMember member)
    {
        if (member is { IsExisting: false })
        {
            Members.Remove(member);
        }
    }

    [RelayCommand]
    private void AddAccount() => Accounts.Add(new WizardAccount(string.Empty, AccountTypes[0], _newAccountsCurrency, Owners.FirstOrDefault(), isExisting: false));

    [RelayCommand]
    private void RemoveAccount(WizardAccount account)
    {
        if (account is { IsExisting: false })
        {
            Accounts.Remove(account);
        }
    }

    [RelayCommand]
    private void Back()
    {
        Error = null;
        Step = Math.Max(0, Step - 1);
    }

    [RelayCommand]
    private void Next()
    {
        Error = Validate();
        if (Error is not null)
        {
            return;
        }

        if (Step == 0)
        {
            UseBaseCurrencyForNewAccounts();
            FillOwners();
        }

        if (Step == 2)
        {
            Summary = BuildSummary();
        }

        Step = Math.Min(Steps - 1, Step + 1);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        var data = new SetupData
        {
            BaseCurrency = CanChooseBaseCurrency ? BaseCurrency.Trim().ToUpperInvariant() : null,
            Members = Members.Where(m => !m.IsExisting).Select(m => new MemberData(m.Name.Trim(), m.Role.Value)).ToList(),
            Accounts = Accounts
                .Where(a => !a.IsExisting || a.Balance.Trim().Length > 0)
                .Select(a => new AccountData(
                    a.Name.Trim(),
                    a.IsExisting ? null : a.Type.Value,
                    a.IsExisting ? null : a.Currency.Trim().ToUpperInvariant(),
                    a.IsExisting ? null : a.Owner?.MemberId is null ? null : a.Owner.Name,
                    a.Balance.Trim().Length > 0 ? Numbers.Parse(a.Balance) : null,
                    null))
                .ToList(),
            Categories = IncomeCategories.Concat(ExpenseCategories).Where(c => c.IsChosen && !c.Exists).Select(c => c.Data).ToList(),
        };

        try
        {
            var r = await scopes.RunAsync(sp => sp.GetRequiredService<SetupImportService>().ImportAsync(data, CancellationToken.None));
            Host?.Close();
            Saved?.Invoke($"Готово: членове +{r.MembersAdded}, сметки +{r.AccountsAdded}, салда {r.BalancesReconciled}, категории +{r.CategoriesAdded}.");
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or FormatException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Told what was added, after the wizard closes.</summary>
    public Action<string>? Saved { get; set; }

    private string? Validate() => Step switch
    {
        0 when BaseCurrency.Trim().Length != 3 || !BaseCurrency.Trim().All(char.IsAsciiLetter) => "Основната валута е с три букви: EUR, BGN, USD.",
        0 when Members.Any(m => m.Name.Trim().Length == 0) => "Попълни името на всеки член (или го махни).",
        0 when Members.GroupBy(m => m.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).Any(g => g.Count() > 1) => "Две лица с едно и също име — различи ги (напр. „Иван“ и „Иван-младши“).",
        0 when Members.Count(m => m.Role.Value == MemberRole.Self) != 1 => "Точно един член е „Аз“ — на него се записва вносът от твоите файлове.",
        1 when Accounts.Any(a => a.Name.Trim().Length == 0) => "Попълни името на всяка сметка (или я махни).",
        1 when Accounts.Any(a => !a.IsExisting && (a.Currency.Trim().Length != 3 || !a.Currency.Trim().All(char.IsAsciiLetter))) => "Валутата е с три букви: EUR, BGN, USD.",
        1 when Accounts.FirstOrDefault(a => a.Balance.Trim().Length > 0 && Numbers.Parse(a.Balance) is null) is { } bad => $"Не разбирам салдото на „{bad.Name}“.",
        1 when Accounts.GroupBy(a => a.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).Any(g => g.Count() > 1) => "Две сметки с едно и също име.",
        _ => null,
    };

    private void FillOwners()
    {
        var chosen = Accounts.ToDictionary(a => a, a => a.Owner?.Name);
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in Members)
        {
            // New members have no id yet; the setup data refers to owners by name, the id only marks "not shared".
            Owners.Add(new OwnerOption(Guid.NewGuid(), m.Name.Trim()));
        }

        foreach (var (account, owner) in chosen)
        {
            account.Owner = Owners.FirstOrDefault(o => o.Name == owner)
                ?? Owners.FirstOrDefault(o => o.Name == Members.FirstOrDefault(m => m.Role.Value == MemberRole.Self)?.Name.Trim())
                ?? Owners[0];
        }
    }

    /// <summary>New accounts still on the previous default currency follow the chosen base currency.</summary>
    private void UseBaseCurrencyForNewAccounts()
    {
        var chosen = BaseCurrency.Trim().ToUpperInvariant();
        foreach (var account in Accounts.Where(a => a.IsNew && a.Currency == _newAccountsCurrency))
        {
            account.Currency = chosen;
        }

        _newAccountsCurrency = chosen;
    }

    private string BuildSummary()
    {
        var newMembers = Members.Count(m => !m.IsExisting);
        var newAccounts = Accounts.Count(a => !a.IsExisting);
        var balances = Accounts.Count(a => a.Balance.Trim().Length > 0);
        var newCategories = IncomeCategories.Concat(ExpenseCategories).Count(c => c.IsChosen && !c.Exists);
        return $"Ще се добавят: {newMembers} членове, {newAccounts} сметки, {newCategories} категории; салдо се записва за {balances} сметки.";
    }
}

public sealed record RoleOption(MemberRole Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A family member in the wizard; members already in the app are shown but not changed.</summary>
public sealed partial class WizardMember(string name, RoleOption role, bool isExisting) : ObservableObject
{
    [ObservableProperty] private string _name = name;
    [ObservableProperty] private RoleOption _role = role;

    public bool IsExisting { get; } = isExisting;

    public bool IsNew => !IsExisting;
}

/// <summary>
/// An account with today's balance. For an account already in the app only the balance can be given (empty = unchanged);
/// the app then records the difference so the balance matches the bank.
/// </summary>
public sealed partial class WizardAccount(string name, TypeOption type, string currency, OwnerOption? owner, bool isExisting) : ObservableObject
{
    [ObservableProperty] private string _name = name;
    [ObservableProperty] private TypeOption _type = type;
    [ObservableProperty] private string _currency = currency;
    [ObservableProperty] private OwnerOption? _owner = owner;
    [ObservableProperty] private string _balance = string.Empty;

    public bool IsExisting { get; } = isExisting;

    public bool IsNew => !IsExisting;
}

/// <summary>A starter category: ticked unless the app has it already.</summary>
public sealed partial class WizardCategory(CategoryData data, bool exists) : ObservableObject
{
    [ObservableProperty] private bool _isChosen = !exists && StarterCategories.IsSuggested(data);

    public CategoryData Data { get; } = data;

    public string Name => Exists ? $"{Data.Name} (вече я има)" : Data.Name;

    public bool Exists { get; } = exists;

    public bool CanChoose => !Exists;
}
