using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Application.Text;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// A receipt typed in by hand, or one being corrected: the store, when, each product with quantity and price,
/// and the payment it belongs to. Lines count as the named products, so prices and inflation follow at once.
/// The products are edited by <see cref="Lines"/>, the payments picked in <see cref="Payments"/>.
/// </summary>
public sealed partial class ReceiptEditorViewModel(IScopeRunner scopes, AppState state, TimeZoneInfo timeZone, IFilePicker files, ICameraCapture camera)
    : DialogViewModel
{
    /// <summary>Offered even without a rate in the settings: a receipt keeps its printed amounts, so it needs none.</summary>
    private static readonly string[] TravelCurrencies = ["RON", "BGN", "TRY", "RSD", "MKD", "GBP", "USD", "CHF", "PLN", "CZK", "HUF"];

    private Guid? _editingId;
    private ReceiptSuggestions _suggestions = new([], []);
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

    public override string Title => _editingId is null ? "Нова бележка" : "Редакция на бележка";

    public override double Width => 900;

    public bool IsEditing => _editingId is not null;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    /// <summary>The products and the printed total.</summary>
    public ReceiptLinesEditorViewModel Lines { get; } = new();

    /// <summary>The expenses that paid the receipt.</summary>
    public ReceiptPaymentsViewModel Payments { get; } = new();

    public bool IsNotReading => !IsReading;

    /// <summary>On a phone the receipt is photographed on the spot; a photo already taken can still be picked.</summary>
    public bool CanTakePhoto => camera.IsAvailable;

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> StorePopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_suggestions.Stores, text));

    /// <summary>A new receipt dated on <paramref name="day"/>, whose owner follows the budget being viewed.</summary>
    public async Task InitializeForNewAsync(DateOnly day)
    {
        await LoadOptionsAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
        Date = StartOf(day);
        Lines.Add();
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
        Lines.Choose(input.Currency ?? Formats.BaseCurrency);
        Lines.Total = input.Total is { } total ? Numbers.Text(total) : string.Empty;
        Lines.Replace(input.Lines);
        Payments.Remember(input.PaymentIds);
        await LoadPaymentsAsync();
    }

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
            // writes - over half a second on a phone, during which the screen used to freeze.
            await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<ReceiptEntryService>().SaveAsync(_editingId, input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>The first tap on Изтрий only asks.</summary>
    public DeleteConfirmation DeleteGuard { get; } = new();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        if (DeleteGuard.AskFirst())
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

    private bool TryBuild(out ReceiptInput input, out string problem)
    {
        input = null!;
        if (!TimeOnly.TryParse(Time, CultureInfo.InvariantCulture, out var time))
        {
            problem = "Часът трябва да е като 18:30.";
            return false;
        }

        if (!Lines.TryBuild(out var lines, out var total, out problem))
        {
            return false;
        }

        var local = DateOnly.FromDateTime(Date.Date).ToDateTime(time);
        input = new ReceiptInput(Store, new DateTimeOffset(local, timeZone.GetUtcOffset(local)), total, Owner?.MemberId, lines,
            Payments.ChosenIds, [.. _newPhotos], Lines.Currency);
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

        Lines.Choose(draft.Currency ?? Lines.Currency);
        Lines.Replace(draft.Lines);
        Lines.Total = draft.Total is { } total && total != Lines.LinesTotal ? Numbers.Text(total) : string.Empty;
        if (draft.Date is { } day)
        {
            _holdPaymentReload = true;
            Date = StartOf(day);
            _holdPaymentReload = false;
        }

        await LoadPaymentsAsync();
        Payments.ChooseTheOnlyPaymentOf(draft.Total ?? Lines.LinesTotal, Lines.Currency, draft.Date);
        ReadNotes = string.Join(" ", draft.Notes.Prepend("Прочетено - провери продуктите и сумите преди „Запази“."));
    }

    private async Task LoadOptionsAsync()
    {
        var (members, suggestions) = await scopes.RunAsync(async sp =>
            (await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None),
             await sp.GetRequiredService<IReceiptQueries>().SuggestionsAsync(CancellationToken.None)));
        _suggestions = suggestions;
        var groupHints = await scopes.RunAsync(sp => sp.GetRequiredService<ProductGroupService>().HintsAsync(CancellationToken.None));
        Lines.Use(suggestions.Products, groupHints);
        var rates = await scopes.RunAsync(sp => sp.GetRequiredService<ICurrencyService>().RatesAsync(CancellationToken.None));
        Lines.Offer([.. rates.All.Select(r => r.Currency.Code).Order(StringComparer.Ordinal), .. TravelCurrencies]);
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
        var day = DateOnly.FromDateTime(Date.Date);
        var choices = await scopes.RunAsync(sp =>
            sp.GetRequiredService<IReceiptQueries>().PaymentChoicesAsync(day, _editingId, ReceiptPaymentsViewModel.WindowDays, CancellationToken.None));
        Payments.Show(choices);
    }

    private DateTimeOffset StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, timeZone.GetUtcOffset(midnight));
    }
}
