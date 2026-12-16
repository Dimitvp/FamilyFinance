using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Add / edit / delete one transaction. Category is picked from a grid of icon tiles, like Money Manager.</summary>
public sealed partial class TransactionEditorViewModel(
    IScopeRunner scopes, AppState state, IFilePicker filePicker, IFileLauncher launcher, ICameraCapture camera, Func<SplitEditorViewModel> newSplitEditor) : DialogViewModel
{
    private static readonly string[] AttachableExtensions = [".jpg", ".jpeg", ".png", ".webp", ".heic", ".bmp", ".pdf"];

    private readonly List<string> _removedKeys = [];
    private Guid? _editingId;
    private IReadOnlyList<CategoryOption> _allCategories = [];

    [ObservableProperty]
    private TransactionKind _kind = TransactionKind.Expense;

    [ObservableProperty]
    private DateTimeOffset? _date = DateTimeOffset.Now;

    [ObservableProperty]
    private string _time = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);

    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private string _targetAmount = string.Empty;

    /// <summary>A transfer's fee, charged by the sending bank; suggested from the last transfer between the same accounts.</summary>
    [ObservableProperty]
    private string _fee = string.Empty;

    /// <summary>The fee shown is a suggestion, not something typed, so it may be replaced when the accounts change.</summary>
    private bool _feeSuggested;

    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    private AccountOption? _targetAccount;

    [ObservableProperty]
    private CategoryTile? _category;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string? _note;

    /// <summary>Notes used before that match what is typed, for the drop-down under "Бележка".</summary>
    public IReadOnlyList<string> NoteMatches => MatchNotes(Note);

    /// <summary>Fills the drop-down from the text as typed, so the list never lags behind the keyboard.</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> NotePopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(MatchNotes(text));

    /// <summary>The suggestion picked from the drop-down; its usual category is filled in when none is chosen yet.</summary>
    [ObservableProperty]
    private string? _chosenNote;

    private IReadOnlyList<Application.Transactions.NoteSuggestion> _knownNotes = [];

    [ObservableProperty]
    private string? _description;

    public override string Title => _editingId is null ? "Нов запис" : "Редакция";

    public override double Width => 920;

    public bool HasPhotos => Photos.Count > 0;

    public bool IsEditing => _editingId is not null;

    /// <summary>An expense or income being edited can be split across categories.</summary>
    public bool CanSplit => IsEditing && (IsExpense || IsIncome);

    /// <summary>Opens the split instead of this form; unsaved changes here are left out, so save them first.</summary>
    [RelayCommand]
    private async Task SplitAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        var split = newSplitEditor();
        await split.InitializeAsync(id);
        var host = Host;
        host?.Close();
        host?.Show(split);
    }

    public bool IsTransfer => Kind == TransactionKind.Transfer;

    /// <summary>„Купи дялове с тези пари“: offered for a transfer into an investment account (a sale out of one).</summary>
    public LinkedTradeEditorViewModel Trade { get; } = new();

    /// <summary>Keeps the trade part in step with the transfer: which account, and the amount it is paid with.</summary>
    private void FollowTransfer()
    {
        Trade.Follow(IsTransfer, Account?.Id, TargetAccount?.Id, TargetAccount?.Name, Account?.Name);
        var paidIn = Trade.IsSale ? Account : TargetAccount;
        var amount = NeedsTargetAmount && !Trade.IsSale && TryParse(TargetAmount, out var received) ? received
            : TryParse(Amount, out var sent) ? sent : 0m;
        Trade.FollowAmount(amount, paidIn?.Currency ?? Formats.BaseCurrency);
    }

    public bool NeedsCategory => Kind is TransactionKind.Expense or TransactionKind.Income or TransactionKind.Refund;

    private Application.Currencies.CurrencyRates _rates = Application.Currencies.CurrencyRates.None(new Currency(Formats.BaseCurrency));

    /// <summary>For an account in another currency: the euros it was worth; empty = by the rate in the settings.</summary>
    [ObservableProperty]
    private string _amountInBase = string.Empty;

    /// <summary>A euro card used abroad: what the shop charged in its own currency.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private bool _paidAbroad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private string _paidAmount = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidNote))]
    private string? _paidCurrency;

    /// <summary>Currencies with a rate in the settings.</summary>
    public ObservableCollection<string> PaidCurrencies { get; } = [];

    public bool IsForeignAccount => Account is { } a && a.Currency != _rates.Base.Code;

    public bool CanPayAbroad => Account is { } a && a.Currency == _rates.Base.Code && !IsTransfer;

    /// <summary>"Сума в €" — the base currency's label for the field beside a foreign-currency amount.</summary>
    public string BaseAmountLabel => $"В {Formats.Symbol(_rates.Base.Code)} — колкото е струвало (при карта: колкото е взела банката)";

    /// <summary>What the settings' rate gives, shown until the user types the real amount.</summary>
    public string EuroEstimate => IsForeignAccount && TryParse(Amount, out var amount) && amount > 0
        ? _rates.ToBase(new Money(amount, new Currency(Account!.Currency))) is { } eur
            ? $"по курса ≈ {Formats.Money(eur.Amount, eur.Currency.Code)} (остави празно, за да се ползва той)"
            : $"няма курс за {Account.Currency} — въведи сумата в {_rates.Base} или добави курс в Настройки → Валути"
        : $"сумата в {_rates.Base}";

    public string PaidNote => PaidCurrency is { } code && _rates.For(new Currency(code)) is { } rate
        ? TryParse(PaidAmount, out var paid) && paid > 0
            ? $"По курса 1 {_rates.Base} = {rate.UnitsPerBase.ToString("0.####", Formats.Bulgarian)} {code} това е ≈ {Formats.Money(rate.ToBase(new Money(paid, rate.Currency), _rates.Base).Amount, _rates.Base.Code)}. В „Сума“ остави колко реално е взела банката."
            : $"1 {_rates.Base} = {rate.UnitsPerBase.ToString("0.####", Formats.Bulgarian)} {code}"
        : "Добави валутата и курса в Настройки → Валути.";

    public bool NeedsTargetAmount => IsTransfer && Account is not null && TargetAccount is not null && Account.Currency != TargetAccount.Currency;

    public bool IsExpense
    {
        get => Kind == TransactionKind.Expense;
        set
        {
            if (value)
            {
                Kind = TransactionKind.Expense;
            }
        }
    }

    public bool IsIncome
    {
        get => Kind == TransactionKind.Income;
        set
        {
            if (value)
            {
                Kind = TransactionKind.Income;
            }
        }
    }

    /// <summary>Money given back for an expense; picks from expense categories and lowers their spending.</summary>
    public bool IsRefund
    {
        get => Kind == TransactionKind.Refund;
        set
        {
            if (value)
            {
                Kind = TransactionKind.Refund;
            }
        }
    }

    public bool IsTransferSelected
    {
        get => Kind == TransactionKind.Transfer;
        set
        {
            if (value)
            {
                Kind = TransactionKind.Transfer;
            }
        }
    }

    public ObservableCollection<AccountOption> Accounts { get; } = [];

    public ObservableCollection<CategoryTile> Categories { get; } = [];

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    /// <summary>Photos of receipts and other documents. Added and removed files are applied on Save.</summary>
    public ObservableCollection<PhotoItem> Photos { get; } = [];

    public async Task InitializeForNewAsync(DateOnly month)
    {
        await LoadOptionsAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = today.Year == month.Year && today.Month == month.Month ? today : month;
        Date = new DateTimeOffset(day.ToDateTime(TimeOnly.FromDateTime(DateTime.Now)));
        Account = Accounts.FirstOrDefault();
        Owner = Owners.FirstOrDefault(o => state.Filter.Kind == OwnerFilterKind.Member ? o.MemberId == state.Filter.MemberId : o.MemberId is null);
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOptionsAsync();
        var input = await scopes.RunAsync(sp => sp.GetRequiredService<TransactionService>().GetForEditAsync(id, CancellationToken.None));
        Kind = input.Kind;
        Date = input.OccurredAt;
        Time = input.OccurredAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        Amount = input.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        TargetAmount = input.TargetAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        Fee = input.Fee?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        AmountInBase = input.AmountInBase?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        PaidAbroad = input.PaidAmount is not null;
        PaidAmount = input.PaidAmount?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
        if (input.PaidCurrency is { } paidIn && !PaidCurrencies.Contains(paidIn))
        {
            PaidCurrencies.Add(paidIn);
        }

        PaidCurrency = input.PaidCurrency ?? PaidCurrency;
        Account = Accounts.FirstOrDefault(a => a.Id == input.AccountId);
        TargetAccount = Accounts.FirstOrDefault(a => a.Id == input.TargetAccountId);
        Category = Categories.FirstOrDefault(c => c.Id == input.CategoryId);
        Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId);
        Note = input.Note;
        Description = input.Description;
        if (input.Kind == TransactionKind.Transfer
            && await scopes.RunAsync(sp => sp.GetRequiredService<LinkedTradeService>().FindAsync(id, CancellationToken.None)) is { } trade)
        {
            Trade.Show(trade);
            FollowTransfer();
        }

        var attachments = await scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().ListAsync(id, CancellationToken.None));
        foreach (var item in attachments)
        {
            AddPhoto(PhotoItem.Stored(item, OpenPhoto, RemovePhoto, RotatePhotoAsync));
        }

        _ = BringMissingPhotosAsync(id);

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(CanSplit));
    }

    private List<string> MatchNotes(string? text) =>
        [.. Application.Transactions.NoteSuggestions.Match(_knownNotes, Kind, text).Select(s => s.Note)];

    partial void OnChosenNoteChanged(string? value)
    {
        if (value is null || !NeedsCategory || Category is not null)
        {
            return;
        }

        var usual = _knownNotes.FirstOrDefault(s => s.Kind == Kind && string.Equals(s.Note, value, StringComparison.OrdinalIgnoreCase))?.CategoryId;
        if (Categories.FirstOrDefault(c => c.Id == usual) is { } tile)
        {
            Category = tile;
        }
    }

    partial void OnKindChanged(TransactionKind value)
    {
        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(NeedsCategory));
        OnPropertyChanged(nameof(NeedsTargetAmount));
        OnPropertyChanged(nameof(CanPayAbroad));
        OnPropertyChanged(nameof(IsExpense));
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(IsIncome));
        OnPropertyChanged(nameof(IsTransferSelected));
        OnPropertyChanged(nameof(IsRefund));
        FillCategories();
        FollowTransfer();
        _ = SuggestFeeAsync();
    }

    partial void OnAccountChanged(AccountOption? value)
    {
        // A new payment from someone's own account is theirs: it leaves their balance and counts in their budget.
        if (!IsEditing && value?.OwnerMemberId is { } member && Owners.FirstOrDefault(o => o.MemberId == member) is { } owner)
        {
            Owner = owner;
        }

        OnPropertyChanged(nameof(NeedsTargetAmount));
        OnPropertyChanged(nameof(IsForeignAccount));
        OnPropertyChanged(nameof(CanPayAbroad));
        OnPropertyChanged(nameof(EuroEstimate));
        FollowTransfer();
        _ = SuggestFeeAsync();
    }

    partial void OnFeeChanged(string value) => _feeSuggested = false;

    /// <summary>
    /// For a new transfer, the fee of the last transfer between the same two accounts (банка → брокер costs the same
    /// every month). Never over a fee the user typed, and never when editing.
    /// </summary>
    private async Task SuggestFeeAsync()
    {
        if (IsEditing || !IsTransfer || Account is not { } from || TargetAccount is not { } to || (Fee.Length > 0 && !_feeSuggested))
        {
            return;
        }

        var suggested = await scopes.RunAsync(sp => sp.GetRequiredService<TransactionService>().SuggestFeeAsync(from.Id, to.Id, CancellationToken.None));
        if (Account == from && TargetAccount == to && (Fee.Length == 0 || _feeSuggested))
        {
            Fee = suggested?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
            _feeSuggested = true;
        }
    }

    partial void OnAmountChanged(string value)
    {
        OnPropertyChanged(nameof(EuroEstimate));
        FollowTransfer();
    }

    partial void OnTargetAmountChanged(string value) => FollowTransfer();

    /// <summary>Paid abroad with an empty amount: start from the rate; the user then types what the bank really took.</summary>
    partial void OnPaidAmountChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(Amount) && TryParse(value, out var paid) && paid > 0
            && PaidCurrency is { } code && _rates.For(new Currency(code)) is { } rate)
        {
            Amount = rate.ToBase(new Money(paid, rate.Currency), _rates.Base).Amount.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    partial void OnTargetAccountChanged(AccountOption? value)
    {
        OnPropertyChanged(nameof(NeedsTargetAmount));
        FollowTransfer();
        _ = SuggestFeeAsync();
    }

    partial void OnCategoryChanged(CategoryTile? oldValue, CategoryTile? newValue)
    {
        oldValue?.Select(false);
        newValue?.Select(true);
        OnPropertyChanged(nameof(CategoryLabel));
    }

    /// <summary>
    /// On a phone the category tiles open only from the category field (or after the amount), so the form fits on the
    /// screen; a pick closes them and moves on to the note. On a wide screen they are always shown.
    /// </summary>
    [ObservableProperty]
    private bool _isPickingCategory;

    public string CategoryLabel => Category is { } c ? (c.HasParent ? $"{c.Name} · {c.Parent}" : c.Name) : "Избери категория";

    /// <summary>A tile was tapped: the view moves on to the next field.</summary>
    public event EventHandler? CategoryPicked;

    [RelayCommand]
    private void ToggleCategories() => IsPickingCategory = !IsPickingCategory;

    private void PickCategory(CategoryTile tile)
    {
        Category = tile;
        IsPickingCategory = false;
        CategoryPicked?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (!TryParse(Amount, out var amount) || amount <= 0)
        {
            Error = "Въведи сума по-голяма от нула.";
            return;
        }

        if (NeedsCategory && Category is null)
        {
            Error = "Избери категория.";
            IsPickingCategory = true; // on a phone the tiles open right away
            return;
        }

        if (Account is null || Date is null)
        {
            Error = "Избери сметка и дата.";
            return;
        }

        var occurredAt = Combine(Date.Value, Time);
        var (trade, tradeError) = IsTransfer ? Trade.ToInput(occurredAt) : (null, null);
        if (tradeError is not null)
        {
            Error = tradeError;
            return;
        }

        var input = new TransactionInput(
            Kind, occurredAt, amount, Account.Id, IsTransfer ? TargetAccount?.Id : null,
            NeedsTargetAmount && TryParse(TargetAmount, out var received) ? received : null,
            NeedsCategory ? Category?.Id : null, Owner?.MemberId, Note, Description,
            IsForeignAccount && TryParse(AmountInBase, out var euros) && euros > 0 ? euros : null,
            CanPayAbroad && PaidAbroad && TryParse(PaidAmount, out var paid) && paid > 0 ? paid : null,
            CanPayAbroad && PaidAbroad ? PaidCurrency : null,
            IsTransfer && TryParse(Fee, out var fee) && fee > 0 ? fee : null);

        var linkMayExist = _editingId is not null;
        var removed = _removedKeys.ToList();
        var pending = Photos.Where(p => p.IsPending).Select(p => p.Path!).ToList();
        try
        {
            // Off the screen's thread: the save, the linked trade and copying the photos took ~0.4 s and froze the phone.
            await scopes.RunInBackgroundAsync(async sp =>
            {
                var service = sp.GetRequiredService<TransactionService>();
                Guid id;
                if (_editingId is { } existing)
                {
                    await service.UpdateAsync(existing, input, CancellationToken.None);
                    id = existing;
                }
                else
                {
                    id = await service.CreateAsync(input, CancellationToken.None);
                    _editingId = id; // if the trade below is refused, saving again corrects this entry instead of adding another
                    linkMayExist = false;
                }

                if (trade is not null || linkMayExist)
                {
                    await sp.GetRequiredService<LinkedTradeService>().SaveAsync(id, trade, CancellationToken.None);
                }

                var attachments = sp.GetRequiredService<AttachmentService>();
                foreach (var key in removed)
                {
                    await attachments.DetachAsync(id, key, CancellationToken.None);
                }

                foreach (var path in pending)
                {
                    await attachments.AttachAsync(id, path, CancellationToken.None);
                }

                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
        catch (IOException ex)
        {
            Error = $"Записът е запазен, но файлът не можа да се прикачи: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<LinkedTradeService>().SaveAsync(id, null, CancellationToken.None); // the trade goes with its transfer
                await sp.GetRequiredService<TransactionService>().DeleteAsync(id, CancellationToken.None);
                return true;
            });
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
            return;
        }

        Host?.Close();
        state.NotifyDataChanged();
    }

    [RelayCommand]
    private async Task AddPhotosAsync()
    {
        var files = await filePicker.PickFilesAsync("Снимка на касова бележка или документ", "Снимки и PDF", AttachableExtensions);
        foreach (var file in files)
        {
            AddPhoto(PhotoItem.Picked(file, OpenPhoto, RemovePhoto));
        }
    }

    /// <summary>Only where there is a camera (the phone).</summary>
    public bool CanTakePhoto => camera.IsAvailable;

    [RelayCommand]
    private async Task TakePhotoAsync()
    {
        if (await camera.TakePhotoAsync() is { } path)
        {
            AddPhoto(PhotoItem.Picked(path, OpenPhoto, RemovePhoto));
        }
    }

    private void AddPhoto(PhotoItem photo)
    {
        Photos.Add(photo);
        OnPropertyChanged(nameof(HasPhotos));
        _ = photo.LoadThumbnailAsync();
    }

    /// <summary>
    /// Photos taken on another device of the family come from the sync server the first time they are shown; the
    /// editor stays usable meanwhile and each photo appears when it arrives.
    /// </summary>
    private async Task BringMissingPhotosAsync(Guid id)
    {
        var missing = Photos.Where(p => p is { IsMissing: true, Key: not null }).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        if (!await scopes.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IAttachmentCopies>().IsAvailable)))
        {
            missing.ForEach(p => p.MissingText = "снимката е на друго устройство — включи синхронизацията (Настройки), за да дойде тук");
            return;
        }

        missing.ForEach(p => p.MissingText = "изтегля се от другото устройство…");
        try
        {
            var keys = missing.Select(p => p.Key!).ToList();
            var here = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<IAttachmentCopies>().FetchAsync(keys, CancellationToken.None));
            var fresh = (await scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().ListAsync(id, CancellationToken.None))).ToDictionary(i => i.Key);
            foreach (var photo in missing)
            {
                var index = Photos.IndexOf(photo);
                if (index >= 0 && here.Contains(photo.Key!) && fresh.TryGetValue(photo.Key!, out var item))
                {
                    var arrived = PhotoItem.Stored(item, OpenPhoto, RemovePhoto, RotatePhotoAsync);
                    Photos[index] = arrived;
                    _ = arrived.LoadThumbnailAsync();
                }
                else
                {
                    photo.MissingText = "още не е качена от устройството, където е — ще дойде, когато то се синхронизира";
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or Application.Sync.SyncServerException)
        {
            missing.ForEach(p => p.MissingText = "не успях да я изтегля — провери връзката и отвори записа пак");
        }
    }

    private void OpenPhoto(PhotoItem photo)
    {
        if (photo.Path is null)
        {
            return;
        }

        try
        {
            launcher.Open(photo.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Error = $"Файлът не можа да се отвори: {ex.Message}";
        }
    }

    private Task<int> RotatePhotoAsync(PhotoItem photo) =>
        scopes.RunAsync(sp => sp.GetRequiredService<AttachmentService>().RotateAsync(photo.Key!, CancellationToken.None));

    private void RemovePhoto(PhotoItem photo)
    {
        if (photo.Key is { } key)
        {
            _removedKeys.Add(key);
        }

        Photos.Remove(photo);
        OnPropertyChanged(nameof(HasPhotos));
    }

    private async Task LoadOptionsAsync()
    {
        var (accounts, categories, members) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.AccountsAsync(CancellationToken.None), await lookups.CategoriesAsync(CancellationToken.None), await lookups.MembersAsync(CancellationToken.None));
        });
        _rates = await scopes.RunAsync(sp => sp.GetRequiredService<Application.Currencies.CurrencyService>().RatesAsync(CancellationToken.None));
        var (investmentAccounts, instruments) = await scopes.RunAsync(async sp => (
            await sp.GetRequiredService<LinkedTradeService>().InvestmentAccountsAsync(CancellationToken.None),
            await sp.GetRequiredService<InvestmentService>().InstrumentsAsync(CancellationToken.None)));
        Trade.Load(investmentAccounts, instruments);
        _knownNotes = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().NoteSuggestionsAsync(CancellationToken.None));
        PaidCurrencies.Clear();
        foreach (var rate in _rates.All.OrderBy(r => r.Currency.Code, StringComparer.Ordinal))
        {
            PaidCurrencies.Add(rate.Currency.Code);
        }

        PaidCurrency = PaidCurrencies.FirstOrDefault();

        Accounts.Clear();
        foreach (var a in accounts)
        {
            Accounts.Add(a);
        }

        _allCategories = categories;
        FillCategories();

        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }

    private void FillCategories()
    {
        var kind = Kind == TransactionKind.Income ? CategoryKind.Income : CategoryKind.Expense;
        var selectedId = Category?.Id;
        var names = _allCategories.ToDictionary(c => c.Id, c => c.Name);
        Categories.Clear();
        foreach (var c in _allCategories.Where(c => c.Kind == kind).OrderBy(c => c.ParentId is null ? c.Name : names.GetValueOrDefault(c.ParentId.Value) + c.Name))
        {
            var parent = c.ParentId is { } p ? names.GetValueOrDefault(p) : null;
            Categories.Add(new CategoryTile(c.Id, c.Name, parent, c.Look, PickCategory));
        }

        Category = Categories.FirstOrDefault(c => c.Id == selectedId);
    }

    private static bool TryParse(string? text, out decimal value) => Numbers.TryParse(text, out value);

    private static DateTimeOffset Combine(DateTimeOffset date, string time)
    {
        var t = TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out var parsed) ? parsed : new TimeOnly(12, 0);
        var local = DateOnly.FromDateTime(date.Date).ToDateTime(t);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}

public sealed partial class CategoryTile : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public CategoryTile(Guid id, string name, string? parent, CategoryLook look, Action<CategoryTile> pick)
    {
        Id = id;
        Name = name;
        Parent = parent;
        var visual = CategoryVisuals.For(look.Icon, look.Color, parent is null ? name : $"{parent} {name}");
        Icon = visual.Icon;
        Color = visual.Color;
        PickCommand = new RelayCommand(() => pick(this));
    }

    public Guid Id { get; }

    public string Name { get; }

    public string? Parent { get; }

    public bool HasParent => Parent is not null;

    public MaterialIconKind Icon { get; }

    public string Color { get; }

    public IRelayCommand PickCommand { get; }

    internal void Select(bool selected) => IsSelected = selected;
}

public sealed record OwnerOption(Guid? MemberId, string Name)
{
    public override string ToString() => Name;
}
