using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// Assets, liabilities and net worth (Стойне's "личен баланс"): a section per member of the household, named as they
/// were entered, and one for what is shared, each grouped by account type.
/// </summary>
public sealed partial class AccountsPageViewModel(
    AppState state,
    IScopeRunner scopes,
    IDialogHost dialogs,
    Func<AccountEditorViewModel> newEditor,
    Func<MemberEditorViewModel> newMemberEditor)
    : PageViewModel(state)
{
    internal static readonly Dictionary<string, (string Title, MaterialIconKind Icon, int Order)> Types = new()
    {
        ["BankCurrent"] = ("Банкови сметки", MaterialIconKind.Bank, 0),
        ["Card"] = ("Карти", MaterialIconKind.CreditCard, 1),
        ["Cash"] = ("В брой", MaterialIconKind.CashMultiple, 2),
        ["Voucher"] = ("Ваучери за храна", MaterialIconKind.FoodForkDrink, 3),
        ["SavingsPot"] = ("Касички", MaterialIconKind.PiggyBank, 4),
        ["Savings"] = ("Спестявания", MaterialIconKind.PiggyBank, 5),
        ["Brokerage"] = ("Инвестиции", MaterialIconKind.ChartLine, 6),
        ["InsuranceInvestment"] = ("Застраховка с инвестиционен фонд", MaterialIconKind.ShieldCheck, 7),
        ["Loan"] = ("Кредити", MaterialIconKind.Receipt, 8),
    };

    [ObservableProperty]
    private string _assets = Formats.Money(0);

    [ObservableProperty]
    private string _liabilities = Formats.Money(0);

    [ObservableProperty]
    private string _netWorth = Formats.Money(0);

    [ObservableProperty]
    private string _emergencyCoverage = "—";

    [ObservableProperty]
    private string _emergencyCoverageTip = string.Empty;

    public override string Title => "Сметки";

    public ObservableCollection<OwnerSection> Sections { get; } = [];

    /// <summary>Expected money in the everyday accounts at the end of this month.</summary>
    [ObservableProperty]
    private CashFlowCard? _cashFlow;

    public override async Task LoadAsync()
    {
        // The fund is today's balance, so the spending it is measured against is the last complete months before today,
        // whatever month the app is showing.
        var lastComplete = Application.Reports.EmergencyCoverage.LastCompleteMonth(DateOnly.FromDateTime(DateTime.Today));
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (balances, trend, members, cashFlow) = await scopes.RunAsync(async sp =>
        {
            var b = await sp.GetRequiredService<IAccountQueries>().GetBalancesAsync(State.Filter, CancellationToken.None);
            var t = await sp.GetRequiredService<ITransactionQueries>().GetTrendAsync(lastComplete.Year, lastComplete.Month, Application.Reports.EmergencyCoverage.Window, State.Filter, CancellationToken.None);
            var m = await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None);
            var f = await sp.GetRequiredService<IAccountQueries>().CashFlowAsync(State.Filter, new DateOnly(today.Year, today.Month, 1), Application.Reports.CashFlowForecasting.Months, CancellationToken.None);
            return (b, t, m, f);
        });

        var (liquid, flows) = cashFlow;
        CashFlow = flows.Count == 0 ? null : new CashFlowCard(Application.Reports.CashFlowForecasting.Build(liquid, flows), today);

        // Only the base currency is summed; a wallet in another currency is shown but kept out of the totals.
        var eur = balances.Where(b => b.Currency == Formats.BaseCurrency).ToList();
        // Investment accounts count at market value (positions at the last known price), not at what they cost.
        var assets = eur.Where(b => !b.IsLiability && b.Value > 0).Sum(b => b.Value);
        var liabilities = -eur.Where(b => b.IsLiability || b.Value < 0).Sum(b => b.Value);
        Assets = Formats.Money(assets);
        Liabilities = Formats.Money(liabilities);
        NetWorth = Formats.Money(assets - liabilities);

        // Стойне: the emergency fund should cover 3–6 months of expenses.
        var emergency = eur.Where(b => b.IsEmergencyFund).Sum(b => b.Value);
        var coverage = Application.Reports.EmergencyCoverage.Of(emergency, trend);
        EmergencyCoverage = coverage.Months is { } months ? $"{months.ToString("0.0", Formats.Bulgarian)} мес." : "—";
        EmergencyCoverageTip = coverage.Counted.Count == 0
            ? "Колко месеца средни разходи покрива аварийният фонд. Стойне препоръчва 3–6. Още няма пълен месец с разходи."
            : $"Аварийни фондове {Formats.Money(emergency)} ÷ средни разходи {Formats.Money(coverage.AverageExpense)} на месец "
              + $"за {Formats.MonthTitle(new DateOnly(coverage.Counted[0].Year, coverage.Counted[0].Month, 1))} – {Formats.MonthTitle(new DateOnly(coverage.Counted[^1].Year, coverage.Counted[^1].Month, 1))} "
              + $"(последните {coverage.Counted.Count} пълни месеца; текущият не се брои). Стойне препоръчва 3–6.";

        Sections.Clear();
        var owners = members
            .OrderBy(m => m.Role)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture)
            .Select(m => (Id: (Guid?)m.Id, m.Name, Icon: MemberLook.Icon(m.Role)))
            .Append((Id: null, Name: "Общо семейство", Icon: MemberLook.Shared));
        foreach (var owner in owners.Where(o => State.Filter.Matches(Domain.Household.Ownership.FromNullable(o.Id))))
        {
            var own = balances.Where(b => b.OwnerMemberId == owner.Id).ToList();
            if (owner.Id is null && own.Count == 0 && members.Count > 0)
            {
                continue;
            }

            var total = own.Where(b => b.Currency == Formats.BaseCurrency).Sum(b => b.Value);
            Sections.Add(new OwnerSection(owner.Name, owner.Icon, Formats.Money(total), total < 0m, GroupsOf(own),
                new AsyncRelayCommand(() => AddAccountAsync(owner.Id)),
                owner.Id is { } memberId ? new AsyncRelayCommand(() => EditMemberAsync(memberId)) : null));
        }
    }

    private List<AccountGroup> GroupsOf(IEnumerable<AccountBalance> balances) =>
        balances.GroupBy(b => b.Type)
            .OrderBy(g => Types.GetValueOrDefault(g.Key).Order)
            .Select(group =>
            {
                var (title, icon, _) = Types.GetValueOrDefault(group.Key, (group.Key, MaterialIconKind.Wallet, 99));
                var total = group.Where(b => b.Currency == Formats.BaseCurrency).Sum(b => b.Value);
                return new AccountGroup(title, icon, Formats.Money(total), total < 0, group.Select(b => new AccountRow(b, Edit)).ToList());
            })
            .ToList();

    [RelayCommand]
    private void AddMember()
    {
        var editor = newMemberEditor();
        editor.InitializeForNew();
        dialogs.Show(editor);
    }

    private async Task EditMemberAsync(Guid id)
    {
        var editor = newMemberEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }

    private async Task AddAccountAsync(Guid? ownerMemberId)
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync(ownerMemberId);
        dialogs.Show(editor);
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync();
        dialogs.Show(editor);
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed record AccountGroup(string Title, MaterialIconKind Icon, string Total, bool IsNegative, IReadOnlyList<AccountRow> Accounts);

/// <summary>One member's accounts (or the shared ones), with their total and quick actions.</summary>
/// <param name="EditMemberCommand">Null for the shared section, which is not a person.</param>
public sealed record OwnerSection(
    string Name,
    MaterialIconKind Icon,
    string Total,
    bool IsNegative,
    IReadOnlyList<AccountGroup> Groups,
    IAsyncRelayCommand AddAccountCommand,
    IAsyncRelayCommand? EditMemberCommand)
{
    public bool IsEmpty => Groups.Count == 0;

    public bool IsMember => EditMemberCommand is not null;
}

public sealed class AccountRow(AccountBalance balance, Action<Guid> edit)
{
    public string Name { get; } = balance.Name;

    public bool IsEmergencyFund { get; } = balance.IsEmergencyFund;

    public string Balance { get; } = Formats.Money(balance.Value, balance.Currency);

    public bool IsNegative { get; } = balance.Value < 0m;

    /// <summary>For an account with positions: what they cost and the gain at the last known price.</summary>
    public string Holdings { get; } = !balance.HasHoldings ? string.Empty
        : $"вложено {Formats.Money(balance.HoldingsCost, balance.Currency)} · {(balance.UnrealizedGain >= 0m ? "+" : "−")}{Formats.Money(Math.Abs(balance.UnrealizedGain), balance.Currency)}";

    public bool HasHoldings { get; } = balance.HasHoldings;

    public bool IsHoldingsLoss { get; } = balance.UnrealizedGain < 0m;

    public IRelayCommand EditCommand { get; } = new RelayCommand(() => edit(balance.Id));
}

/// <summary>"До края на месеца": expected end balance of the everyday accounts and what is still to come.</summary>
public sealed class CashFlowCard(Application.Reports.CashFlowForecast forecast, DateOnly today)
{
    private static string Currency => Formats.BaseCurrency;

    public string Title => $"До края на {Formats.MonthTitle(new DateOnly(today.Year, today.Month, 1)).ToLower(Formats.Bulgarian)}";

    public string ExpectedEnd => Formats.Money(forecast.ExpectedEnd, Currency);

    public bool EndsBelowZero => forecast.ExpectedEnd < 0m;

    public string Breakdown =>
        $"Сега {Formats.Money(forecast.Liquid, Currency)} · още приходи {Signed(forecast.ExpectedIn, Currency)} · още разходи {Signed(forecast.ExpectedOut, Currency)}";

    public IReadOnlyList<CashFlowLine> Lines { get; } = [.. forecast.Still.Take(6).Select(i => new CashFlowLine(i.Name, Signed(i.Expected, Currency), i.Expected > 0m, $"обичайно {Formats.Money(Math.Abs(i.Usual), Currency)} на месец"))];

    private static string Signed(decimal amount, string currency) => (amount > 0m ? "+" : string.Empty) + Formats.Money(amount, currency);

    public string Basis => $"По обичайното от последните {forecast.MonthsUsed} пълни месеца в разплащателните сметки, картите и кеша. Еднократните неща не се броят — оценка, не план.";
}

public sealed record CashFlowLine(string Name, string Amount, bool IsIn, string Usual);
