using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// "Копчинки": certain payments and how much to set aside each month so a big bill never comes as a shock.
/// Monthly bills are listed separately; periodic ones show a 12-month strip with due months marked.
/// </summary>
public sealed partial class SinkingFundsPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<SinkingFundEditorViewModel> newEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private string _setAsideThisMonth = Formats.Money(0);

    [ObservableProperty]
    private string _billsThisMonth = Formats.Money(0);

    [ObservableProperty]
    private string _dueThisMonth = Formats.Money(0);

    [ObservableProperty]
    private string _annualTotal = Formats.Money(0);

    public override string Title => "Копчинки";

    public ObservableCollection<FundRow> Periodic { get; } = [];

    public ObservableCollection<FundRow> Monthly { get; } = [];

    public ObservableCollection<MonthTotal> Totals { get; } = [];

    public override async Task LoadAsync()
    {
        var overview = await scopes.RunAsync(sp => sp.GetRequiredService<ScheduledPaymentService>().GetOverviewAsync(CancellationToken.None));
        var funds = overview.Funds.Where(f => State.Filter.Kind == Application.Queries.OwnerFilterKind.Everyone
            || (State.Filter.Kind == Application.Queries.OwnerFilterKind.SharedOnly ? f.OwnerMemberId is null : f.OwnerMemberId == State.Filter.MemberId)).ToList();
        var m = State.Month.Month - 1;

        SetAsideThisMonth = Formats.Money(funds.Where(f => !f.IsMonthly).Sum(f => f.SetAsideByMonth[m]));
        BillsThisMonth = Formats.Money(funds.Where(f => f.IsMonthly).Sum(f => f.PaidByMonth[m]));
        DueThisMonth = Formats.Money(funds.Where(f => !f.IsMonthly).Sum(f => f.PaidByMonth[m]));
        AnnualTotal = Formats.Money(funds.Sum(f => f.AnnualCost));

        Periodic.Clear();
        Monthly.Clear();
        foreach (var fund in funds)
        {
            (fund.IsMonthly ? Monthly : Periodic).Add(new FundRow(fund, State.Month.Month, Edit));
        }

        Totals.Clear();
        for (var i = 0; i < 12; i++)
        {
            var setAside = funds.Where(f => !f.IsMonthly).Sum(f => f.SetAsideByMonth[i]);
            var bills = funds.Where(f => f.IsMonthly).Sum(f => f.PaidByMonth[i]);
            Totals.Add(new MonthTotal(Formats.ShortMonth(i + 1), Formats.Money(setAside), Formats.Money(setAside + bills), i == m));
        }
    }

    [RelayCommand]
    private void Add()
    {
        var editor = newEditor();
        editor.InitializeForNew();
        dialogs.Show(editor);
    }

    private async void Edit(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }
}

public sealed class FundRow
{
    public FundRow(SinkingFundView fund, int currentMonth, Action<Guid> edit)
    {
        var visual = CategoryVisuals.Resolve(fund.Name);
        Icon = visual.Icon;
        Color = visual.Color;
        Name = fund.Name;
        Amount = Formats.Money(fund.AmountPerPayment);
        Annual = Formats.Money(fund.AnnualCost);
        SetAsideNow = Formats.Money(fund.SetAsideByMonth[currentMonth - 1]);
        Schedule = fund.IsMonthly ? "всеки месец" : DescribeSchedule(fund.DueMonths);
        var next = Enumerable.Range(0, 12).Select(o => ((currentMonth - 1 + o) % 12) + 1).First(fund.DueMonths.Contains);
        var monthsAway = (next - currentMonth + 12) % 12;
        NextDue = monthsAway == 0 ? "плащане този месец" : monthsAway == 1 ? "плащане следващия месец" : $"плащане след {monthsAway} мес. ({Formats.ShortMonth(next)})";
        IsDueNow = monthsAway == 0;
        Months = Enumerable.Range(1, 12)
            .Select(month => new MonthCell(Formats.ShortMonth(month)[..1].ToUpperInvariant(), fund.DueMonths.Contains(month), month == currentMonth))
            .ToList();
        EditCommand = new RelayCommand(() => edit(fund.Id));
    }

    public MaterialIconKind Icon { get; }

    public string Color { get; }

    public string Name { get; }

    public string Amount { get; }

    public string Annual { get; }

    public string SetAsideNow { get; }

    public string Schedule { get; }

    public string NextDue { get; }

    public bool IsDueNow { get; }

    public IReadOnlyList<MonthCell> Months { get; }

    public IRelayCommand EditCommand { get; }

    private static string DescribeSchedule(IReadOnlyList<int> due) => due.Count switch
    {
        1 => "веднъж годишно",
        2 => "2 пъти годишно",
        3 => "3 пъти годишно",
        4 => "на тримесечие",
        6 => "на 2 месеца",
        _ => $"{due.Count} пъти годишно",
    };
}

public sealed record MonthCell(string Letter, bool IsDue, bool IsCurrent);

public sealed record MonthTotal(string Month, string SetAside, string Total, bool IsCurrent);
