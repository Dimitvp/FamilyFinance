using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// A bank statement (any <see cref="IStatementFormat"/>) against one of our accounts: what's already entered, what's new and what each new row is.
/// Only the ticked rows are imported.
/// </summary>
public sealed partial class StatementImportViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private IReadOnlyList<StatementRow> _all = [];
    private IStatementFormat? _format;
    private StatementPreview? _preview;

    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private AccountOption? _account;
    [ObservableProperty] private string? _product;
    [ObservableProperty] private bool _showAll;

    public override string Title => $"Внос от {_format?.Name ?? "банка"}";

    public override double Width => 1060;

    public ObservableCollection<AccountOption> Accounts { get; } = [];

    /// <summary>The statement's accounts ("Personal Account (EUR)", "ДСК (BGN)").</summary>
    public ObservableCollection<string> Products { get; } = [];

    public ObservableCollection<StatementImportRow> Rows { get; } = [];

    /// <summary>Told what was imported, after the dialog closes.</summary>
    public Action<string>? Imported { get; set; }

    /// <summary>Reads the statement's rows; returns false (with <see cref="DialogViewModel.Error"/>) when it has no transactions.</summary>
    public async Task<bool> InitializeAsync(IStatementFormat format, IReadOnlyList<IReadOnlyList<string>> table)
    {
        ArgumentNullException.ThrowIfNull(format);
        _format = format;
        OnPropertyChanged(nameof(Title));
        try
        {
            _all = format.Read(table);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException)
        {
            Error = $"Не мога да прочета файла: {ex.Message}";
            return false;
        }

        if (_all.Count == 0)
        {
            Error = $"Във файла няма движения, които да разчета като „{format.Name}“.";
            return false;
        }

        var accounts = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().AccountsAsync(CancellationToken.None));
        foreach (var a in accounts.Where(a => a.Type != "Loan"))
        {
            Accounts.Add(a);
        }

        foreach (var p in _all.Select(r => r.Product).Distinct())
        {
            Products.Add(p);
        }

        Product = Products[0];
        Account = Accounts.FirstOrDefault(a => a.Name.Equals(format.Name, StringComparison.OrdinalIgnoreCase))
            ?? Accounts.FirstOrDefault(a => a.Name.Contains(format.Name, StringComparison.OrdinalIgnoreCase));
        if (Account is null)
        {
            Summary = $"{_all.Count} движения {_all.Min(r => r.Date):dd.MM.yyyy}–{_all.Max(r => r.Date):dd.MM.yyyy}. Избери в коя сметка да се внесат — тогава ще видиш кои вече са въведени.";
        }

        return true;
    }

    partial void OnAccountChanged(AccountOption? value) => _ = RefreshAsync();

    partial void OnProductChanged(string? value) => _ = RefreshAsync();

    partial void OnShowAllChanged(bool value) => Fill();

    private async Task RefreshAsync()
    {
        Error = null;
        if (Account is not { } account || Product is not { } product)
        {
            return;
        }

        var rows = _all.Where(r => r.Product == product).ToList();
        try
        {
            _preview = await scopes.RunAsync(sp => sp.GetRequiredService<StatementImportService>().PreviewAsync(rows, account.Id, _format!.ReferencePrefix, CancellationToken.None));
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
            return;
        }

        Fill();
        var count = _preview.Rows.GroupBy(r => r.Status).ToDictionary(g => g.Key, g => g.Count());
        Summary = $"{rows.Count} движения {rows.Min(r => r.Date):dd.MM.yyyy}–{rows.Max(r => r.Date):dd.MM.yyyy} · "
            + $"вече въведени: {count.GetValueOrDefault(StatementRowStatus.AlreadyRecorded)} · нови: {count.GetValueOrDefault(StatementRowStatus.New)}"
            + (count.GetValueOrDefault(StatementRowStatus.BeforeFirstRecord) is var before and > 0
                ? $" · преди първия запис ({_preview.FirstRecord:dd.MM.yyyy}): {before}, не се внасят по подразбиране"
                : string.Empty);
    }

    private void Fill()
    {
        Rows.Clear();
        if (_preview is null)
        {
            return;
        }

        foreach (var row in _preview.Rows.Where(r => ShowAll || r.Status == StatementRowStatus.New))
        {
            Rows.Add(new StatementImportRow(row, row.Row.Amount < 0m ? _preview.ExpenseChoices : _preview.IncomeChoices));
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        Error = null;
        if (Account is not { } account)
        {
            Error = "Избери сметката, в която да се внесе.";
            return;
        }

        var chosen = Rows.Where(r => r.Include).ToList();
        if (chosen.FirstOrDefault(r => r.Choice is null) is { } missing)
        {
            Error = $"Избери какво е „{missing.Description}“ от {missing.Date} (категория или сметка), или махни отметката.";
            return;
        }

        try
        {
            var added = await scopes.RunAsync(sp => sp.GetRequiredService<StatementImportService>()
                .ImportAsync(account.Id, _format!.ReferencePrefix, chosen.Select(r => (r.Row, r.Choice!)).ToList(), CancellationToken.None));
            Host?.Close();
            Imported?.Invoke($"{_format!.Name}: внесени {added} движения в „{account.Name}“.");
            state.NotifyDataChanged();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }
}

/// <summary>One statement row: include it or not and what it is.</summary>
public sealed partial class StatementImportRow : ObservableObject
{
    [ObservableProperty] private bool _include;
    [ObservableProperty] private StatementChoice? _choice;

    public StatementImportRow(StatementPreviewRow preview, IReadOnlyList<StatementChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(preview);
        Row = preview.Row;
        Choices = choices;
        _choice = preview.Suggested;
        _include = preview.Status == StatementRowStatus.New;
        IsNew = preview.Status != StatementRowStatus.AlreadyRecorded;
        Note = preview.Note ?? (preview.Suggested is null ? "избери какво е" : "предложено от предишни записи");
    }

    public StatementRow Row { get; }

    public IReadOnlyList<StatementChoice> Choices { get; }

    public string Date => Row.Date.ToString("dd.MM.yyyy", Formats.Bulgarian);

    public string Description => Row.Description;

    public string Amount => (Row.Amount > 0m ? "+" : "−") + Formats.Money(Math.Abs(Row.Amount), Row.Currency);

    public bool IsIncome => Row.Amount > 0m;

    /// <summary>Rows already in the app can't be imported again.</summary>
    public bool IsNew { get; }

    public string Note { get; }
}
