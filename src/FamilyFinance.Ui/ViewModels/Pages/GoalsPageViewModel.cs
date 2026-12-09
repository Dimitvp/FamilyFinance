using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Goals;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>„Цели“: the household's goals by horizon, how far each is, what it needs a month and whether all fit.</summary>
public sealed partial class GoalsPageViewModel(AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<GoalEditorViewModel> newEditor)
    : PageViewModel(state)
{
    /// <summary>„Умни пари“ asks for the top three short-term and the top three long-term goals.</summary>
    public const int TopGoals = 3;

    [ObservableProperty]
    private bool _hasGoals;

    [ObservableProperty]
    private string _needed = string.Empty;

    [ObservableProperty]
    private string _leftOver = string.Empty;

    [ObservableProperty]
    private bool _isRealistic = true;

    [ObservableProperty]
    private string _realism = string.Empty;

    public override string Title => "Цели";

    public ObservableCollection<GoalSection> Sections { get; } = [];

    public override async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var filter = State.Filter;
        var overview = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<GoalService>().ListAsync(filter, today, CancellationToken.None));

        Sections.Clear();
        var open = overview.Goals.Where(g => !g.IsAchieved).ToList();
        foreach (var (horizon, title) in new[]
                 {
                     (GoalHorizon.ShortTerm, "Краткосрочни — до 3 години"),
                     (GoalHorizon.MediumTerm, "Средносрочни — 3 до 10 години"),
                     (GoalHorizon.LongTerm, "Дългосрочни — над 10 години"),
                     (GoalHorizon.NoDate, "Без срок"),
                 })
        {
            var goals = open.Where(g => g.Horizon == horizon).ToList();
            if (goals.Count > 0)
            {
                var hint = goals.Count > TopGoals && horizon is GoalHorizon.ShortTerm or GoalHorizon.LongTerm
                    ? $"Книгата съветва да се съсредоточиш върху Топ {TopGoals}."
                    : horizon == GoalHorizon.NoDate ? "Сложи срок — без него целта остава мечта." : null;
                Sections.Add(new GoalSection(title, hint, [.. goals.Select(Card)]));
            }
        }

        var achieved = overview.Goals.Where(g => g.IsAchieved).ToList();
        if (achieved.Count > 0)
        {
            Sections.Add(new GoalSection("Постигнати", null, [.. achieved.Select(Card)]));
        }

        HasGoals = overview.Goals.Count > 0;
        Needed = Formats.Money(overview.NeededPerMonth);
        LeftOver = overview.UsualLeftOver is { } left ? Formats.Money(left) : "още няма история";
        IsRealistic = overview.IsRealistic;
        Realism = overview.UsualLeftOver is null
            ? "След месец-два записани приходи и разходи тук ще видиш дали целите са реалистични."
            : overview.IsRealistic
                ? "Целите се побират в това, което обикновено остава — реалистични са."
                : "Целите искат повече, отколкото обикновено остава. „Умни пари“: по-малки крачки — отложи срок, намали сума или увеличи дохода.";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        var editor = newEditor();
        await editor.InitializeForNewAsync();
        dialogs.Show(editor);
    }

    private GoalCard Card(GoalView goal) => new(goal, EditAsync, ToggleAchievedAsync);

    private async Task EditAsync(Guid id)
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(id);
        dialogs.Show(editor);
    }

    private async Task ToggleAchievedAsync(GoalView goal)
    {
        await scopes.RunAsync(async sp =>
        {
            var service = sp.GetRequiredService<GoalService>();
            if (goal.IsAchieved)
            {
                await service.ReopenAsync(goal.Id, CancellationToken.None);
            }
            else
            {
                await service.MarkAchievedAsync(goal.Id, CancellationToken.None);
            }

            return true;
        });
        State.NotifyDataChanged();
    }
}

public sealed record GoalSection(string Title, string? Hint, IReadOnlyList<GoalCard> Goals)
{
    public bool HasHint => Hint is not null;
}

/// <summary>One goal: progress, the monthly amount it needs and when it happens at the recent pace.</summary>
public sealed class GoalCard
{
    private readonly GoalView _goal;

    public GoalCard(GoalView goal, Func<Guid, Task> edit, Func<GoalView, Task> toggleAchieved)
    {
        _goal = goal;
        EditCommand = new AsyncRelayCommand(() => edit(goal.Id));
        ToggleAchievedCommand = new AsyncRelayCommand(() => toggleAchieved(goal));
    }

    private GoalPlan Plan => _goal.Plan;

    public string Name => _goal.Name;

    public string Why => _goal.Why;

    public bool HasWhy => _goal.Why.Length > 0;

    public double Percent => (double)Plan.Percent;

    public string Amounts => $"{Formats.Money(_goal.Saved)} от {Formats.Money(_goal.Target)} · {Plan.Percent.ToString("0", Formats.Bulgarian)} %";

    public string Deadline => _goal.AchievedOn is { } on
        ? $"Постигната на {on.ToString("dd.MM.yyyy", Formats.Bulgarian)}"
        : _goal.By is { } by ? $"до {by.ToString("dd.MM.yyyy", Formats.Bulgarian)}" : "без срок";

    public string PlanText => _goal.IsAchieved ? string.Empty
        : Plan.IsReached ? "Сумата е събрана — отбележи целта като постигната."
        : Plan.NeededPerMonth is { } needed
            ? $"Остават {Formats.Money(Plan.Remaining)} — по {Formats.Money(needed)} на месец ({Plan.MonthsLeft} мес.){ReturnNote}."
            : $"Остават {Formats.Money(Plan.Remaining)}.";

    public string Pace => _goal.IsAchieved || Plan.IsReached ? string.Empty
        : _goal.AccountIds.Count == 0 ? "Не е вързана за сметка — избери сметките, които я пълнят, за да се вижда темпото."
        : Plan.ReachedAround is { } at
            ? $"При темпа от последните {GoalPlanner.PaceMonths} месеца ({Formats.Money(_goal.MonthlyPace)}/мес.) — около {Formats.MonthTitle(new DateOnly(at.Year, at.Month, 1)).ToLower(Formats.Bulgarian)}{(Plan.OnTrack ? "." : ", след срока.")}"
            : $"През последните {GoalPlanner.PaceMonths} месеца в сметките не е влизало повече, отколкото е излизало — така целта не се приближава.";

    public bool HasPace => Pace.Length > 0;

    public bool IsBehind => !_goal.IsAchieved && !Plan.IsReached && !Plan.OnTrack;

    public string FundedFrom => _goal.AccountNames.Count == 0 ? string.Empty : "От: " + string.Join(", ", _goal.AccountNames);

    public bool HasFundedFrom => FundedFrom.Length > 0;

    public string Shared => _goal.SharedAccounts.Count == 0 ? string.Empty
        : $"„{string.Join("“, „", _goal.SharedAccounts)}“ пълни и друга цел — парите се броят и за двете. По-ясно е всяка цел да има своя сметка (сейф).";

    public bool HasShared => Shared.Length > 0;

    public string ToggleAchievedText => _goal.IsAchieved ? "Върни като отворена" : "Постигната";

    public IAsyncRelayCommand EditCommand { get; }

    public IAsyncRelayCommand ToggleAchievedCommand { get; }

    private string ReturnNote => _goal.ExpectedReturnPercent is { } rate and > 0m
        ? $", при {rate.ToString("0.#", Formats.Bulgarian)} % годишна доходност"
        : string.Empty;
}
