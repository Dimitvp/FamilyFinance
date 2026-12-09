using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>"Бележки": the month's receipts; opening one shows its lines and lets the user correct products, and new ones can be typed in.</summary>
public sealed partial class ReceiptsPageViewModel(
    AppState state, IScopeRunner scopes, IDialogHost dialogs, Func<ReceiptDetailViewModel> newDetail, Func<ReceiptEditorViewModel> newEditor)
    : PageViewModel(state)
{
    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isEmpty = true;

    public override string Title => "Бележки";

    public ObservableCollection<ReceiptRow> Receipts { get; } = [];

    public override async Task LoadAsync()
    {
        var list = await scopes.RunAsync(sp =>
            sp.GetRequiredService<IReceiptQueries>().ListAsync(State.Month.Year, State.Month.Month, State.Filter, CancellationToken.None));
        Receipts.Clear();
        foreach (var r in list)
        {
            Receipts.Add(new ReceiptRow(r, Open));
        }

        var eur = list.Where(r => r.Currency == Formats.BaseCurrency).Sum(r => r.Total);
        var lines = list.Sum(r => r.Lines);
        Summary = list.Count == 0 ? string.Empty : $"{list.Count} {(list.Count == 1 ? "бележка" : "бележки")} · {Formats.Money(eur)} · {lines} {(lines == 1 ? "артикул" : "артикула")}";
        IsEmpty = list.Count == 0;
    }

    /// <summary>A receipt typed in by hand: dated today, or on the 1st when another month is open.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = today.Year == State.Month.Year && today.Month == State.Month.Month ? today : new DateOnly(State.Month.Year, State.Month.Month, 1);
        var editor = newEditor();
        await editor.InitializeForNewAsync(day);
        dialogs.Show(editor);
    }

    private async void Open(Guid id)
    {
        var detail = newDetail();
        await detail.InitializeAsync(id);
        dialogs.Show(detail);
    }
}

public sealed class ReceiptRow(ReceiptSummary r, Action<Guid> open)
{
    public string Merchant { get; } = r.Merchant;

    public string Store { get; } = string.Equals(r.Store, r.Merchant, StringComparison.OrdinalIgnoreCase) ? string.Empty : r.Store;

    public string Day { get; } = r.IssuedAt.ToString("dd", Formats.Bulgarian);

    public string When { get; } = r.IssuedAt.ToString("ddd, HH:mm", Formats.Bulgarian);

    public string Items { get; } = r.Lines == 0 ? "без артикули" : $"{r.Lines} артикула";

    public string Total { get; } = Formats.Money(r.Total, r.Currency);

    public bool IsLinked { get; } = r.IsLinked;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(r.Id));
}
