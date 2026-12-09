using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Reviews;
using FamilyFinance.Domain.Reviews;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// „Месечен преглед“: the chosen month's numbers against the month before and the usual month, notes on what worked
/// and what to change, the personal principles marked kept or broken, and the whole as text for an AI of one's choice.
/// </summary>
public sealed partial class MonthlyReviewPageViewModel(AppState state, IScopeRunner scopes, ITextClipboard clipboard) : PageViewModel(state)
{
    private MonthlyReviewView? _view;
    private bool _loading;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _income = string.Empty;

    [ObservableProperty]
    private string _spending = string.Empty;

    [ObservableProperty]
    private string? _loanPayments;

    [ObservableProperty]
    private string _leftOver = string.Empty;

    [ObservableProperty]
    private bool _isInTheBlack;

    [ObservableProperty]
    private string _savingsRate = string.Empty;

    [ObservableProperty]
    private string _spendingComparison = string.Empty;

    [ObservableProperty]
    private string? _lastToChange;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveNotes))]
    private string _wentWell = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveNotes))]
    private string _toChange = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveNotes))]
    private bool _notesChanged;

    [ObservableProperty]
    private string _newPrinciple = string.Empty;

    [ObservableProperty]
    private string? _message;

    public override string Title => "Месечен преглед";

    public bool CanSaveNotes => NotesChanged;

    public ObservableCollection<ChangeRow> SpentMore { get; } = [];

    public ObservableCollection<ChangeRow> SpentLess { get; } = [];

    public ObservableCollection<PrincipleRow> Principles { get; } = [];

    public bool HasPrinciples => Principles.Count > 0;

    public bool HasChanges => SpentMore.Count + SpentLess.Count > 0;

    public override async Task LoadAsync()
    {
        var month = State.Month;
        if (NotesChanged && _view is { } shown && shown.Facts.Month != new DateOnly(month.Year, month.Month, 1))
        {
            await SaveNotesForAsync(shown.Facts.Month); // moving to another month keeps what was typed for this one
        }

        var filter = State.Filter;
        var view = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<MonthlyReviewService>().LoadAsync(month, filter, CancellationToken.None));
        Show(view);
    }

    partial void OnWentWellChanged(string value) => NotesChanged |= !_loading;

    partial void OnToChangeChanged(string value) => NotesChanged |= !_loading;

    [RelayCommand]
    private async Task SaveNotesAsync()
    {
        await SaveNotesForAsync(State.Month);
        Message = "Бележките са запазени.";
    }

    private async Task SaveNotesForAsync(DateOnly month)
    {
        var (wentWell, toChange) = (WentWell, ToChange);
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<MonthlyReviewService>().SaveNotesAsync(month, wentWell, toChange, CancellationToken.None);
            return true;
        });
        NotesChanged = false;
    }

    [RelayCommand]
    private async Task AddPrincipleAsync()
    {
        if (string.IsNullOrWhiteSpace(NewPrinciple))
        {
            return;
        }

        var text = NewPrinciple;
        await scopes.RunAsync(sp => sp.GetRequiredService<MonthlyReviewService>().AddPrincipleAsync(text, CancellationToken.None));
        NewPrinciple = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CopyForAiAsync()
    {
        if (_view is null)
        {
            return;
        }

        var current = _view with { WentWell = WentWell, ToChange = ToChange };
        await clipboard.CopyAsync(ReviewText.For(current, Formats.BaseSymbol));
        Message = "Обобщението е копирано. Постави го в AI чат по твой избор — приложението не изпраща нищо.";
    }

    private async Task MarkAsync(Guid principleId, PrincipleOutcome outcome)
    {
        var month = State.Month;
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<MonthlyReviewService>().MarkAsync(month, principleId, outcome, CancellationToken.None);
            return true;
        });
    }

    private async Task RetireAsync(Guid principleId)
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<MonthlyReviewService>().RetirePrincipleAsync(principleId, CancellationToken.None);
            return true;
        });
        await LoadAsync();
    }

    private void Show(MonthlyReviewView view)
    {
        _view = view;
        var facts = view.Facts;
        HasData = facts.HasData;
        Income = Formats.Money(facts.IncomeEur);
        Spending = Formats.Money(facts.SpendingEur);
        LoanPayments = facts.LoanPaymentsEur == 0m ? null : $"и {Formats.Money(facts.LoanPaymentsEur)} вноски по кредити";
        LeftOver = Formats.Money(facts.LeftOverEur);
        IsInTheBlack = facts.LeftOverEur >= 0m;
        SavingsRate = facts.SavingsRatePercent is { } rate ? $"{rate.ToString("0", Formats.Bulgarian)} % от дохода" : "няма приходи";
        SpendingComparison = Comparison(facts);
        LastToChange = view.LastToChange;

        SpentMore.Clear();
        SpentLess.Clear();
        foreach (var c in facts.SpentMore)
        {
            SpentMore.Add(new ChangeRow(c));
        }

        foreach (var c in facts.SpentLess)
        {
            SpentLess.Add(new ChangeRow(c));
        }

        Principles.Clear();
        foreach (var p in view.Principles)
        {
            Principles.Add(new PrincipleRow(p, MarkAsync, RetireAsync));
        }

        OnPropertyChanged(nameof(HasPrinciples));
        OnPropertyChanged(nameof(HasChanges));

        if (!NotesChanged)
        {
            _loading = true;
            WentWell = view.WentWell;
            ToChange = view.ToChange;
            _loading = false;
        }

        Message = null;
    }

    private static string Comparison(MonthFacts facts)
    {
        var parts = new List<string>();
        if (facts.PreviousSpendingEur is { } previous)
        {
            parts.Add($"миналия месец {Formats.Money(previous)}");
        }

        if (facts.UsualSpendingEur is { } usual)
        {
            parts.Add($"обичайно {Formats.Money(usual)}");
        }

        return parts.Count == 0 ? "няма предишни месеци за сравнение" : string.Join(" · ", parts);
    }
}

/// <summary>A category that moved against the month before.</summary>
public sealed class ChangeRow(CategoryChange change)
{
    public string Category { get; } = change.Category;

    public string Change { get; } = (change.ChangeEur > 0m ? "+" : "−") + Formats.Money(Math.Abs(change.ChangeEur));

    public string Detail { get; } = $"{Formats.Money(change.ThisMonthEur)} (беше {Formats.Money(change.PreviousMonthEur)})";
}

/// <summary>A principle with this month's mark; choosing the mark already chosen clears it.</summary>
public sealed partial class PrincipleRow : ObservableObject
{
    private readonly Func<Guid, PrincipleOutcome, Task> _mark;
    private readonly Func<Guid, Task> _retire;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKept), nameof(IsBroken))]
    private PrincipleOutcome _outcome;

    public PrincipleRow(PrincipleView principle, Func<Guid, PrincipleOutcome, Task> mark, Func<Guid, Task> retire)
    {
        ArgumentNullException.ThrowIfNull(principle);
        Id = principle.Id;
        Text = principle.Text;
        IsRetired = principle.IsRetired;
        _outcome = principle.Outcome;
        History = principle.MarkedInRecentMonths == 0
            ? string.Empty
            : $"спазен {principle.KeptInRecentMonths} от {principle.MarkedInRecentMonths} предишни месеца";
        _mark = mark;
        _retire = retire;
    }

    public Guid Id { get; }

    public string Text { get; }

    public bool IsRetired { get; }

    public string History { get; }

    public bool HasHistory => History.Length > 0;

    public bool IsKept => Outcome == PrincipleOutcome.Kept;

    public bool IsBroken => Outcome == PrincipleOutcome.Broken;

    [RelayCommand]
    private Task KeptAsync() => SetAsync(PrincipleOutcome.Kept);

    [RelayCommand]
    private Task BrokenAsync() => SetAsync(PrincipleOutcome.Broken);

    [RelayCommand]
    private Task RetireAsync() => _retire(Id);

    private async Task SetAsync(PrincipleOutcome wanted)
    {
        Outcome = Outcome == wanted ? PrincipleOutcome.NotMarked : wanted;
        await _mark(Id, Outcome);
    }
}
