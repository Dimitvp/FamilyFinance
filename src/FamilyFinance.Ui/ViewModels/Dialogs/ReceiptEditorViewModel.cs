using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Application.Text;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// A receipt typed in by hand, or one being corrected: the store, when, each product with quantity and price,
/// and the payment it belongs to. Lines count as the named products, so prices and inflation follow at once.
/// </summary>
public sealed partial class ReceiptEditorViewModel(IScopeRunner scopes, AppState state, TimeZoneInfo timeZone, IFilePicker files, ICameraCapture camera)
    : DialogViewModel
{
    /// <summary>How far from the receipt's date a payment may be and still be offered.</summary>
    private const int PaymentWindowDays = 3;

    private Guid? _editingId;
    private ReceiptSuggestions _suggestions = new([], []);
    private GroupHints _groupHints = GroupHints.Empty;
    private HashSet<Guid> _chosenPayments = [];
    private readonly List<string> _newPhotos = [];
    private bool _holdPaymentReload;
    private CancellationTokenSource? _reading;

    /// <summary>"Прочети от снимка" is offered only when AI reading is turned on and has a key.</summary>
    [ObservableProperty]
    private bool _canRead;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotReading))]
    private bool _isReading;

    /// <summary>What to check after reading: another currency, a total that does not add up.</summary>
    [ObservableProperty]
    private string? _readNotes;

    [ObservableProperty]
    private string _store = string.Empty;

    [ObservableProperty]
    private DateTimeOffset _date = DateTimeOffset.Now;

    [ObservableProperty]
    private string _time = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _total = string.Empty;

    [ObservableProperty]
    private string _linesSummary = string.Empty;

    [ObservableProperty]
    private bool _totalDiffers;

    [ObservableProperty]
    private string _paymentsNote = string.Empty;

    public override string Title => _editingId is null ? "Нова бележка" : "Редакция на бележка";

    public override double Width => 900;

    public bool IsEditing => _editingId is not null;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public ObservableCollection<ReceiptLineEditRow> Lines { get; } = [];

    public ObservableCollection<ReceiptPaymentRow> Payments { get; } = [];

    public bool HasPayments => Payments.Count > 0;

    public bool IsNotReading => !IsReading;

    /// <summary>On a phone the receipt is photographed on the spot; a photo already taken can still be picked.</summary>
    public bool CanTakePhoto => camera.IsAvailable;

    /// <summary>The sum of the lines, shown in "Обща сума" until a different printed total is typed.</summary>
    public string TotalHint => Numbers.Text(LinesTotal);

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> StorePopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_suggestions.Stores, text));

    private decimal LinesTotal => Lines.Sum(l => l.TotalValue ?? 0m);

    /// <summary>A new receipt dated on <paramref name="day"/>, whose owner follows the budget being viewed.</summary>
    public async Task InitializeForNewAsync(DateOnly day)
    {
        await LoadOptionsAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
        Date = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), timeZone.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
        AddLine();
        await LoadPaymentsAsync();
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
        await LoadOptionsAsync();
        var input = await scopes.RunAsync(sp => sp.GetRequiredService<ReceiptEntryService>().GetAsync(id, CancellationToken.None));
        var local = TimeZoneInfo.ConvertTime(input.IssuedAt, timeZone);
        Store = input.Store;
        Date = local;
        Time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId) ?? Owners.FirstOrDefault();
        Total = input.Total is { } total ? Numbers.Text(total) : string.Empty;
        foreach (var line in input.Lines)
        {
            AddRow(ReceiptLineEditRow.From(line, _suggestions.Products, Remove));
        }

        _chosenPayments = [.. input.PaymentIds];
        await LoadPaymentsAsync();
    }

    [RelayCommand]
    private void AddLine() => AddRow(new ReceiptLineEditRow(_suggestions.Products, Remove));

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (!TryBuild(out var input, out var problem))
        {
            Error = problem;
            return;
        }

        try
        {
            // Off the screen's thread: saving loads the whole product list to match every line, copies the photos and
            // writes — over half a second on a phone, during which the screen used to freeze.
            await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ReceiptEntryService>().SaveAsync(_editingId, input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<ReceiptService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    partial void OnDateChanged(DateTimeOffset value)
    {
        if (!_holdPaymentReload)
        {
            _ = LoadPaymentsAsync();
        }
    }

    partial void OnTotalChanged(string value) => Recalculate();

    private void AddRow(ReceiptLineEditRow row)
    {
        row.UseHints(_groupHints);
        row.PropertyChanged += OnLineChanged;
        Lines.Add(row);
        Recalculate();
    }

    private void Remove(ReceiptLineEditRow row)
    {
        row.PropertyChanged -= OnLineChanged;
        Lines.Remove(row);
        Recalculate();
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e) => Recalculate();

    private void Recalculate()
    {
        var filled = Lines.Count(l => !l.IsBlank);
        LinesSummary = filled == 0 ? "Още няма продукти." : $"{filled} продукта · сбор {Formats.Money(LinesTotal)}";
        TotalDiffers = Numbers.Parse(Total) is { } printed && filled > 0 && printed != LinesTotal;
        OnPropertyChanged(nameof(TotalHint));
    }

    private bool TryBuild(out ReceiptInput input, out string problem)
    {
        input = null!;
        if (!TimeOnly.TryParse(Time, CultureInfo.InvariantCulture, out var time))
        {
            problem = "Часът трябва да е като 18:30.";
            return false;
        }

        var lines = new List<ReceiptLineInput>();
        foreach (var row in Lines.Where(l => !l.IsBlank))
        {
            if (!row.TryBuild(out var line, out problem))
            {
                return false;
            }

            lines.Add(line);
        }

        decimal? total = null;
        if (!string.IsNullOrWhiteSpace(Total))
        {
            if (Numbers.Parse(Total) is not { } typed)
            {
                problem = "Общата сума не е число.";
                return false;
            }

            total = typed;
        }

        var day = DateOnly.FromDateTime(Date.Date);
        var local = day.ToDateTime(time);
        input = new ReceiptInput(Store, new DateTimeOffset(local, timeZone.GetUtcOffset(local)), total, Owner?.MemberId, lines,
            [.. Payments.Where(p => p.IsChosen).Select(p => p.Id)], [.. _newPhotos]);
        problem = string.Empty;
        return true;
    }

    /// <summary>
    /// Sends a photo to the AI service chosen in Settings and fills the form with what it read; the user checks it
    /// and saves. The photo is kept with the receipt. On a phone the camera opens; elsewhere a file is picked.
    /// </summary>
    [RelayCommand]
    private async Task ReadFromPhotoAsync()
    {
        var path = camera.IsAvailable ? await camera.TakePhotoAsync() : await PickPhotoAsync();
        await ReadAsync(path);
    }

    /// <summary>A photo taken earlier, from the gallery or a folder.</summary>
    [RelayCommand]
    private async Task ReadFromFileAsync() => await ReadAsync(await PickPhotoAsync());

    /// <summary>Stops waiting for the AI service; the form keeps what was in it.</summary>
    [RelayCommand]
    private Task StopReadingAsync() => _reading?.CancelAsync() ?? Task.CompletedTask;

    private async Task<string?> PickPhotoAsync()
    {
        var picked = await files.PickFilesAsync("Снимка на касова бележка", "Снимки", ReceiptPhoto.Extensions);
        return picked.Count == 0 ? null : picked[0];
    }

    private async Task ReadAsync(string? path)
    {
        if (path is null || IsReading)
        {
            return;
        }

        Error = null;
        ReadNotes = null;
        IsReading = true;
        using var reading = new CancellationTokenSource();
        _reading = reading;
        try
        {
            var (image, mediaType) = await Task.Run(() => ReceiptPhoto.Prepare(path), reading.Token);
            var draft = await scopes.RunAsync(sp => sp.GetRequiredService<ReceiptReadingService>().ReadAsync(image, mediaType, reading.Token));
            await ApplyAsync(draft);
            _newPhotos.Add(path);
        }
        catch (OperationCanceledException) when (reading.IsCancellationRequested)
        {
            ReadNotes = "Четенето е спряно.";
        }
        catch (Exception ex) when (ex is AiReadingException or DomainException or InvalidOperationException or IOException)
        {
            Error = ex.Message;
        }
        finally
        {
            _reading = null;
            IsReading = false;
        }
    }

    private async Task ApplyAsync(ReceiptDraft draft)
    {
        Store = draft.Store ?? Store;
        if (draft.Time is { } time)
        {
            Time = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        foreach (var row in Lines.ToList())
        {
            Remove(row);
        }

        foreach (var line in draft.Lines)
        {
            AddRow(ReceiptLineEditRow.From(line, _suggestions.Products, Remove));
        }

        Total = draft.Total is { } total && total != LinesTotal ? Numbers.Text(total) : string.Empty;
        if (draft.Date is { } day)
        {
            _holdPaymentReload = true;
            Date = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), timeZone.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
            _holdPaymentReload = false;
        }

        await LoadPaymentsAsync();
        ChooseTheOnlyPaymentOf(draft.Total ?? LinesTotal, draft.Date);
        ReadNotes = string.Join(" ", draft.Notes.Prepend("Прочетено — провери продуктите и сумите преди „Запази“."));
    }

    /// <summary>Ticks the payment when exactly one expense that day has the receipt's total.</summary>
    private void ChooseTheOnlyPaymentOf(decimal total, DateOnly? day)
    {
        if (Payments.Any(p => p.IsChosen) || day is null)
        {
            return;
        }

        var matches = Payments.Where(p => p.Day == day && p.Value == total).ToList();
        if (matches.Count == 1)
        {
            matches[0].IsChosen = true;
        }
    }

    private async Task LoadOptionsAsync()
    {
        var (members, suggestions) = await scopes.RunAsync(async sp =>
            (await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None),
             await sp.GetRequiredService<IReceiptQueries>().SuggestionsAsync(CancellationToken.None)));
        _suggestions = suggestions;
        _groupHints = await scopes.RunAsync(sp => sp.GetRequiredService<ProductGroupService>().HintsAsync(CancellationToken.None));
        CanRead = await scopes.RunAsync(sp => Task.FromResult(sp.GetRequiredService<ReceiptReadingService>().IsEnabled));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }

    /// <summary>Expenses around the receipt's date; the ones already chosen stay chosen when the date moves.</summary>
    private async Task LoadPaymentsAsync()
    {
        foreach (var p in Payments.Where(p => p.IsChosen))
        {
            _chosenPayments.Add(p.Id);
        }

        foreach (var p in Payments.Where(p => !p.IsChosen))
        {
            _chosenPayments.Remove(p.Id);
        }

        var day = DateOnly.FromDateTime(Date.Date);
        var choices = await scopes.RunAsync(sp =>
            sp.GetRequiredService<IReceiptQueries>().PaymentChoicesAsync(day, _editingId, PaymentWindowDays, CancellationToken.None));
        Payments.Clear();
        foreach (var c in choices.Where(c => c.IsLinked || _chosenPayments.Contains(c.Id))
                     .Concat(choices.Where(c => !c.IsLinked && !_chosenPayments.Contains(c.Id))))
        {
            Payments.Add(new ReceiptPaymentRow(c, c.IsLinked || _chosenPayments.Contains(c.Id)));
        }

        PaymentsNote = Payments.Count == 0
            ? $"Няма разходи в ±{PaymentWindowDays} дни около датата. Бележката ще се запише без плащане."
            : "Отбележи плащането (или плащанията, ако е платено от няколко сметки). Бележката ще е на неговия собственик.";
        OnPropertyChanged(nameof(HasPayments));
    }
}

/// <summary>One product on the receipt as typed. The sum is quantity × price unless typed (a discount).</summary>
public sealed partial class ReceiptLineEditRow : ObservableObject
{
    public static IReadOnlyList<Choice<QuantityUnit>> UnitChoices { get; } =
    [
        new(QuantityUnit.Piece, "бр"),
        new(QuantityUnit.Kilogram, "кг"),
        new(QuantityUnit.Litre, "л"),
    ];

    private readonly IReadOnlyList<string> _products;

    [ObservableProperty]
    private string _product = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _quantity = "1";

    [ObservableProperty]
    private Choice<QuantityUnit> _unit = UnitChoices[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _unitPrice = string.Empty;

    /// <summary>The discount printed under the product (Lidl, Kaufland: "−0,50"), as a positive amount or with its minus.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalHint))]
    private string _discount = string.Empty;

    [ObservableProperty]
    private string _lineTotal = string.Empty;

    /// <summary>The product's group; filled in as the product is typed, and can be changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupGuess))]
    private string _group = string.Empty;

    private GroupHints _hints = GroupHints.Empty;

    /// <summary>The last group filled in by the editor itself: replaced as the product changes, unlike a typed one.</summary>
    private string _filledGroup = string.Empty;
    private bool _filledIsGuess;

    /// <summary>The group is a guess from the name of a new product — shown so it is checked.</summary>
    public bool IsGroupGuess => _filledIsGuess && Group.Length > 0 && Group == _filledGroup;

    public IReadOnlyList<string> GroupNames => _hints.Groups;

    public void UseHints(GroupHints hints)
    {
        _hints = hints;
        OnPropertyChanged(nameof(GroupNames));
        if (Group.Length == 0)
        {
            FillGroup();
        }
    }

    partial void OnProductChanged(string value)
    {
        if (Group.Length == 0 || Group == _filledGroup)
        {
            FillGroup();
        }
    }

    private void FillGroup()
    {
        var (group, guessed) = _hints.For(Product);
        _filledGroup = group ?? string.Empty;
        _filledIsGuess = guessed;
        Group = _filledGroup;
        OnPropertyChanged(nameof(IsGroupGuess));
    }

    public ReceiptLineEditRow(IReadOnlyList<string> products, Action<ReceiptLineEditRow> remove)
    {
        _products = products;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IRelayCommand RemoveCommand { get; }

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ProductPopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_products, text));

    /// <summary>Quantity × price, shown in the sum field until another sum is typed.</summary>
    public string TotalHint => Computed is { } value ? Numbers.Text(value) : "сума";

    public bool IsBlank => string.IsNullOrWhiteSpace(Product) && string.IsNullOrWhiteSpace(UnitPrice) && string.IsNullOrWhiteSpace(LineTotal) && string.IsNullOrWhiteSpace(Discount);

    /// <summary>What the line adds to the receipt: the typed sum, or quantity × price less the discount.</summary>
    public decimal? TotalValue => Numbers.Parse(LineTotal) ?? Computed;

    /// <summary>Quantity × price, before any discount.</summary>
    private decimal? Gross =>
        Numbers.Parse(Quantity) is { } q && Numbers.Parse(UnitPrice) is { } p
            ? decimal.Round(q * p, 2, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>The discount as a positive amount ("0,50" and "-0,50" are the same); null when none or not a number.</summary>
    private decimal? DiscountValue => Numbers.Parse(Discount) is { } d && d != 0m ? Math.Abs(d) : null;

    private decimal? Computed => Gross is { } gross ? gross - (DiscountValue ?? 0m) : null;

    public static ReceiptLineEditRow From(ReceiptLineInput line, IReadOnlyList<string> products, Action<ReceiptLineEditRow> remove)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new ReceiptLineEditRow(products, remove)
        {
            Product = line.Product,
            Quantity = Numbers.Text(line.Quantity, "0.###"),
            Unit = UnitChoices.First(u => u.Value == line.Unit),
            UnitPrice = Numbers.Text(line.UnitPrice),
            Group = line.Group ?? string.Empty,

            // A sum below quantity × price is shown as what it was: a discount.
            Discount = line.LineTotal is { } total && line.Quantity * line.UnitPrice is var gross && decimal.Round(gross, 2, MidpointRounding.AwayFromZero) - total is > 0m and var off
                ? Numbers.Text(off)
                : string.Empty,
            LineTotal = line.LineTotal is { } other && other > decimal.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero) ? Numbers.Text(other) : string.Empty,
        };
    }

    public bool TryBuild(out ReceiptLineInput line, out string problem)
    {
        line = null!;
        var name = string.IsNullOrWhiteSpace(Product) ? "без име" : Product.Trim();
        if (Numbers.Parse(Quantity) is not { } quantity)
        {
            problem = $"Количеството на „{name}“ не е число.";
            return false;
        }

        if (Numbers.Parse(UnitPrice) is not { } price)
        {
            problem = $"Цената на „{name}“ не е число.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Discount) && Numbers.Parse(Discount) is null)
        {
            problem = $"Отстъпката на „{name}“ не е число.";
            return false;
        }

        if (DiscountValue is { } off && off > (Gross ?? 0m))
        {
            problem = $"Отстъпката на „{name}“ е по-голяма от цената му.";
            return false;
        }

        decimal? total = DiscountValue is not null ? Computed : null;
        if (!string.IsNullOrWhiteSpace(LineTotal))
        {
            if (Numbers.Parse(LineTotal) is not { } typed)
            {
                problem = $"Сумата на „{name}“ не е число.";
                return false;
            }

            total = typed == Gross ? null : typed;
        }

        line = new ReceiptLineInput(Product, quantity, Unit.Value, price, total, string.IsNullOrWhiteSpace(Group) ? null : Group.Trim());
        problem = string.Empty;
        return true;
    }
}

/// <summary>An expense near the receipt's date, ticked when it paid this receipt.</summary>
public sealed partial class ReceiptPaymentRow(ReceiptPaymentChoice choice, bool isChosen) : ObservableObject
{
    [ObservableProperty]
    private bool _isChosen = isChosen;

    public Guid Id { get; } = choice.Id;

    public DateOnly Day { get; } = DateOnly.FromDateTime(choice.OccurredAt.DateTime);

    public decimal Value { get; } = choice.Amount;

    public string When { get; } = choice.OccurredAt.ToString("ddd dd.MM, HH:mm", Formats.Bulgarian);

    public string Amount { get; } = Formats.Money(choice.Amount);

    public string Detail { get; } = string.Join(" · ", new[] { choice.Account, choice.Category, choice.Note }.Where(x => !string.IsNullOrWhiteSpace(x)));
}
