using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Goals;
using FamilyFinance.Domain.Goals;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>„Цели“: the household's goals by horizon, how far each is, what it needs a month and whether all fit.</summary>
public sealed partial class GoalsPageViewModel(AppState state, IScoped<IGoalService> goals, IDialogHost dialogs, Func<GoalEditorViewModel> newEditor)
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
        var overview = await goals.RunInBackgroundAsync(service => service.ListAsync(filter, today, CancellationToken.None));

        Sections.Clear();
        var open = overview.Goals.Where(g => !g.IsAchieved).ToList();
        foreach (var (horizon, title) in new[]
                 {
                     (GoalHorizon.ShortTerm, "Краткосрочни - до 3 години"),
                     (GoalHorizon.MediumTerm, "Средносрочни - 3 до 10 години"),
                     (GoalHorizon.LongTerm, "Дългосрочни - над 10 години"),
                     (GoalHorizon.NoDate, "Без срок"),
                 })
        {
            var goals = open.Where(g => g.Horizon == horizon).ToList();
            if (goals.Count > 0)
            {
                var hint = goals.Count > TopGoals && horizon is GoalHorizon.ShortTerm or GoalHorizon.LongTerm
                    ? $"Книгата съветва да се съсредоточиш върху Топ {TopGoals}."
                    : horizon == GoalHorizon.NoDate ? "Сложи срок - без него целта остава мечта." : null;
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
                ? "Целите се побират в това, което обикновено остава - реалистични са."
                : "Целите искат повече, отколкото обикновено остава. „Умни пари“: по-малки крачки - отложи срок, намали сума или увеличи дохода.";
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
        await goals.RunAsync(service => goal.IsAchieved
            ? service.ReopenAsync(goal.Id, CancellationToken.None)
            : service.MarkAchievedAsync(goal.Id, CancellationToken.None));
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
        : Plan.IsReached ? "Сумата е събрана - отбележи целта като постигната."
        : Plan.NeededPerMonth is { } needed
            ? $"Остават {Formats.Money(Plan.Remaining)} - по {Formats.Money(needed)} на месец ({Plan.MonthsLeft} мес.){ReturnNote}."
            : $"Остават {Formats.Money(Plan.Remaining)}.";

    public string Pace => _goal.IsAchieved || Plan.IsReached ? string.Empty
        : _goal.AccountIds.Count == 0 && _goal.SetAsides.Count == 0 ? "Още няма заделени пари. Отвори целта и запиши колко заделяш и от коя сметка, за да се вижда темпото."
        : Plan.ReachedAround is { } at
            ? $"При темпа от последните {GoalPlanner.PaceMonths} месеца ({Formats.Money(_goal.MonthlyPace)}/мес.) - около {Formats.MonthTitle(new DateOnly(at.Year, at.Month, 1)).ToLower(Formats.Bulgarian)}{(Plan.OnTrack ? "." : ", след срока.")}"
            : $"През последните {GoalPlanner.PaceMonths} месеца за целта не е отделяно нищо ново - така тя не се приближава.";

    public bool HasPace => Pace.Length > 0;

    public bool IsBehind => !_goal.IsAchieved && !Plan.IsReached && !Plan.OnTrack;

    public string FundedFrom => string.Join(" · ", new[] { SetAsideText, KeptInText }.Where(s => s.Length > 0));

    public bool HasFundedFrom => FundedFrom.Length > 0;

    public string Shared => string.Join(" ", new[] { SharedText, OverdrawnText }.Where(s => s.Length > 0));

    public bool HasShared => Shared.Length > 0;

    public string ToggleAchievedText => _goal.IsAchieved ? "Върни като отворена" : "Постигната";

    public IAsyncRelayCommand EditCommand { get; }

    public IAsyncRelayCommand ToggleAchievedCommand { get; }

    private string SetAsideText => _goal.SetAsides.Count == 0 ? string.Empty
        : $"Заделено {Formats.Money(_goal.SetAsideTotal)} от {string.Join(", ", _goal.SetAsides.Select(s => s.AccountName).Distinct())}";

    private string KeptInText => _goal.AccountNames.Count == 0 ? string.Empty : "Сметки само за целта: " + string.Join(", ", _goal.AccountNames);

    private string SharedText => _goal.SharedAccounts.Count == 0 ? string.Empty
        : $"„{string.Join("“, „", _goal.SharedAccounts)}“ е избрана като сметка само за тази цел, но и за друга - парите се броят и за двете. Запиши по-добре колко заделяш за всяка.";

    private string OverdrawnText => _goal.OverdrawnAccounts.Count == 0 ? string.Empty
        : $"За целите е заделено повече, отколкото има сега в „{string.Join("“, „", _goal.OverdrawnAccounts)}“.";

    private string ReturnNote => _goal.ExpectedReturnPercent is { } rate and > 0m
        ? $", при {rate.ToString("0.#", Formats.Bulgarian)} % годишна доходност"
        : string.Empty;
}
