using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.BankFiles;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// A bank table seen for the first time: the user says once which column is the date, the amount and the description.
/// Saved as a profile, so the next file from the same bank is recognised by its header and goes straight to import.
/// </summary>
public sealed partial class ColumnMappingViewModel(IScopeRunner scopes) : DialogViewModel
{
    private static readonly ColumnOption None = new(-1, "— няма —");
    private IReadOnlyList<IReadOnlyList<string>> _table = [];
    private bool _ready;

    [ObservableProperty] private string _sourceName = string.Empty;
    [ObservableProperty] private int _headerRow;
    [ObservableProperty] private ColumnOption? _dateColumn;
    [ObservableProperty] private string? _dateFormat;
    [ObservableProperty] private bool _isSigned = true;
    [ObservableProperty] private ColumnOption? _amountColumn;
    [ObservableProperty] private ColumnOption? _moneyInColumn;
    [ObservableProperty] private ColumnOption? _moneyOutColumn;
    [ObservableProperty] private ColumnOption? _descriptionColumn;
    [ObservableProperty] private ColumnOption? _secondDescriptionColumn;
    [ObservableProperty] private ColumnOption? _currencyColumn;
    [ObservableProperty] private string _fixedCurrency = Formats.BaseCurrency;
    [ObservableProperty] private string _previewSummary = string.Empty;

    public override string Title => "Нов вид извлечение";

    public override double Width => 980;

    /// <summary>Row numbers to pick the header from (1-based, as in Excel).</summary>
    public ObservableCollection<int> HeaderRows { get; } = [];

    public ObservableCollection<ColumnOption> Columns { get; } = [];

    /// <summary>The same columns plus "— няма —", for the optional ones.</summary>
    public ObservableCollection<ColumnOption> OptionalColumns { get; } = [];

    public IReadOnlyList<string> DateFormats { get; } = CellValues.DateFormats;

    /// <summary>The first rows of the file as they are, to see where the header is.</summary>
    public ObservableCollection<string> RawRows { get; } = [];

    /// <summary>The first movements as they would be read with the current choice.</summary>
    public ObservableCollection<string> Preview { get; } = [];

    /// <summary>Opens the import of the file once the profile is saved.</summary>
    public Func<IStatementFormat, Task>? Continue { get; set; }

    /// <summary>Money in and money out in two columns (the other radio button of <see cref="IsSigned"/>).</summary>
    public bool IsSplit
    {
        get => !IsSigned;
        set => IsSigned = !value;
    }

    public void Initialize(IReadOnlyList<IReadOnlyList<string>> table, ColumnMapping? guess, string fileName)
    {
        ArgumentNullException.ThrowIfNull(table);
        _table = table;
        SourceName = Path.GetFileNameWithoutExtension(fileName ?? string.Empty).Split([' ', '_', '-', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        foreach (var n in Enumerable.Range(1, Math.Min(table.Count, 40)))
        {
            HeaderRows.Add(n);
        }

        foreach (var (row, i) in table.Take(8).Select((r, i) => (r, i)))
        {
            RawRows.Add($"{i + 1,2}: " + string.Join("  |  ", row.Select(c => c.Length > 24 ? c[..24] + "…" : c)));
        }

        HeaderRow = (guess?.HeaderRow ?? ColumnGuess.HeaderRow(table) ?? 0) + 1;
        if (guess is not null)
        {
            DateColumn = Columns.FirstOrDefault(c => c.Index == guess.Date);
            DateFormat = guess.DateFormat;
            IsSigned = guess.Amount is not null;
            AmountColumn = Columns.FirstOrDefault(c => c.Index == guess.Amount);
            MoneyInColumn = Columns.FirstOrDefault(c => c.Index == guess.MoneyIn);
            MoneyOutColumn = Columns.FirstOrDefault(c => c.Index == guess.MoneyOut);
            DescriptionColumn = Columns.FirstOrDefault(c => guess.Description.Count > 0 && c.Index == guess.Description[0]);
            SecondDescriptionColumn = guess.Description.Count > 1 ? OptionalColumns.FirstOrDefault(c => c.Index == guess.Description[1]) : None;
            CurrencyColumn = guess.Currency is { } cur ? OptionalColumns.FirstOrDefault(c => c.Index == cur) : None;
            FixedCurrency = guess.FixedCurrency;
        }

        _ready = true;
        Refresh();
    }

    partial void OnHeaderRowChanged(int value)
    {
        var header = value >= 1 && value <= _table.Count ? _table[value - 1] : [];
        var keep = (DateColumn?.Index, AmountColumn?.Index, MoneyInColumn?.Index, MoneyOutColumn?.Index, DescriptionColumn?.Index, SecondDescriptionColumn?.Index, CurrencyColumn?.Index);
        Columns.Clear();
        OptionalColumns.Clear();
        OptionalColumns.Add(None);
        var width = _table.Skip(value).Take(30).Select(r => r.Count).DefaultIfEmpty(header.Count).Max();
        for (var i = 0; i < Math.Max(width, header.Count); i++)
        {
            var name = i < header.Count && header[i].Trim().Length > 0 ? header[i].Trim() : "(без име)";
            var option = new ColumnOption(i, $"{Letter(i)}: {name}");
            Columns.Add(option);
            OptionalColumns.Add(option);
        }

        DateColumn = Find(Columns, keep.Item1);
        AmountColumn = Find(Columns, keep.Item2);
        MoneyInColumn = Find(Columns, keep.Item3);
        MoneyOutColumn = Find(Columns, keep.Item4);
        DescriptionColumn = Find(Columns, keep.Item5);
        SecondDescriptionColumn = Find(OptionalColumns, keep.Item6) ?? None;
        CurrencyColumn = Find(OptionalColumns, keep.Item7) ?? None;
        Refresh();
    }

    partial void OnDateColumnChanged(ColumnOption? value)
    {
        if (value is not null && _ready)
        {
            DateFormat = CellValues.DateFormatOfMost(Body().Select(r => Cell(r, value.Index))) ?? DateFormat;
        }

        Refresh();
    }

    partial void OnDateFormatChanged(string? value) => Refresh();

    partial void OnIsSignedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSplit));
        Refresh();
    }

    partial void OnAmountColumnChanged(ColumnOption? value) => Refresh();

    partial void OnMoneyInColumnChanged(ColumnOption? value) => Refresh();

    partial void OnMoneyOutColumnChanged(ColumnOption? value) => Refresh();

    partial void OnDescriptionColumnChanged(ColumnOption? value) => Refresh();

    partial void OnSecondDescriptionColumnChanged(ColumnOption? value) => Refresh();

    partial void OnCurrencyColumnChanged(ColumnOption? value) => Refresh();

    partial void OnFixedCurrencyChanged(string value) => Refresh();

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (BuildFormat() is not { } format)
        {
            return;
        }

        if (format.Read(_table).Count == 0)
        {
            Error = "С този избор не се разчита нито едно движение — провери колоните и формата на датата.";
            return;
        }

        try
        {
            var profile = new ImportProfile(Guid.NewGuid(), SourceName, format.Signature, format.Mapping);
            await scopes.RunAsync(async sp =>
            {
                sp.GetRequiredService<IImportProfileRepository>().Add(profile);
                await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);
                return true;
            });
            Host?.Close();
            if (Continue is not null)
            {
                await Continue(new MappedStatementFormat(profile));
            }
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }

    private void Refresh()
    {
        if (!_ready)
        {
            return;
        }

        Preview.Clear();
        PreviewSummary = string.Empty;
        if (BuildFormat(quiet: true) is not { } format)
        {
            return;
        }

        var rows = format.Read(_table);
        foreach (var r in rows.Take(6))
        {
            Preview.Add($"{r.Date:dd.MM.yyyy}   {(r.Amount > 0 ? "+" : "−")}{Formats.Money(Math.Abs(r.Amount), r.Currency)}   {r.Description}");
        }

        PreviewSummary = rows.Count == 0
            ? "С този избор не се разчита нито едно движение."
            : $"Разчитат се {rows.Count} движения от {rows.Min(r => r.Date):dd.MM.yyyy} до {rows.Max(r => r.Date):dd.MM.yyyy} · постъпления {rows.Count(r => r.Amount > 0)}, плащания {rows.Count(r => r.Amount < 0)}.";
    }

    private MappedStatementFormat? BuildFormat(bool quiet = false)
    {
        var description = new[] { DescriptionColumn, SecondDescriptionColumn }.Where(c => c is { Index: >= 0 }).Select(c => c!.Index).Distinct().ToList();
        var mapping = new ColumnMapping(
            HeaderRow - 1,
            DateColumn?.Index ?? -1,
            DateFormat ?? string.Empty,
            description,
            IsSigned ? AmountColumn?.Index : null,
            IsSigned ? null : MoneyInColumn?.Index,
            IsSigned ? null : MoneyOutColumn?.Index,
            CurrencyColumn is { Index: >= 0 } c ? c.Index : null,
            FixedCurrency.Trim().ToUpperInvariant());
        try
        {
            mapping.Validate();
        }
        catch (DomainException ex)
        {
            if (!quiet)
            {
                Error = ex.Message;
            }

            return null;
        }

        var signature = MappedStatementFormat.SignatureOf(HeaderRow >= 1 && HeaderRow <= _table.Count ? _table[HeaderRow - 1] : []);
        return new MappedStatementFormat(SourceName.Trim().Length > 0 ? SourceName.Trim() : "Банка", signature, mapping);
    }

    private IEnumerable<IReadOnlyList<string>> Body() => _table.Skip(HeaderRow).Take(30);

    private static string Cell(IReadOnlyList<string> row, int index) => index < row.Count ? row[index] : string.Empty;

    private static ColumnOption? Find(IEnumerable<ColumnOption> options, int? index) => index is null ? null : options.FirstOrDefault(o => o.Index == index);

    private static string Letter(int index) => index < 26 ? ((char)('A' + index)).ToString() : $"{(char)('A' + (index / 26) - 1)}{(char)('A' + (index % 26))}";
}

/// <summary>A column of the table: its position and "B: Сума".</summary>
public sealed record ColumnOption(int Index, string Label)
{
    public override string ToString() => Label;
}
