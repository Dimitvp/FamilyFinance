using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Add / edit / delete one transaction. The form is made of focused parts: the category tiles
/// (<see cref="Categories"/>), the other-currency fields (<see cref="Currency"/>), the photos
/// (<see cref="Attachments"/>) and the linked trade of a transfer (<see cref="Trade"/>); this class ties them to the
/// kind, account and amount, and saves.
/// </summary>
public sealed partial class TransactionEditorViewModel : DialogViewModel
{
    private readonly IScopeRunner _scopes;
    private readonly AppState _state;
    private readonly Func<SplitEditorViewModel> _newSplitEditor;
    private Guid? _editingId;

    /// <summary>A new record the person was told looks like one already entered; saving it again means it is another payment.</summary>
    private TransactionInput? _lookalikeShownFor;
    private IReadOnlyList<NoteSuggestion> _knownNotes = [];

    /// <summary>The fee shown is a suggestion, not something typed, so it may be replaced when the accounts change.</summary>
    private bool _feeSuggested;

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

    [ObservableProperty]
    private AccountOption? _account;

    [ObservableProperty]
    private AccountOption? _targetAccount;

    [ObservableProperty]
    private OwnerOption? _owner;

    [ObservableProperty]
    private string? _note;

    /// <summary>The suggestion picked from the drop-down; its usual category is filled in when none is chosen yet.</summary>
    [ObservableProperty]
    private string? _chosenNote;

    [ObservableProperty]
    private string? _description;

    public TransactionEditorViewModel(IScopeRunner scopes, AppState state, TransactionAttachmentsViewModel attachments, Func<SplitEditorViewModel> newSplitEditor)
    {
        _scopes = scopes;
        _state = state;
        _newSplitEditor = newSplitEditor;
        Attachments = attachments;
        Attachments.Failed += (_, message) => Error = message;
        Currency.AmountSuggested += (_, amount) => Amount = amount;
    }

    public override string Title => _editingId is null ? "Нов запис" : "Редакция";

    public override double Width => 920;

    /// <summary>The category, from a grid of icon tiles.</summary>
    public CategoryPickerViewModel Categories { get; } = new();

    /// <summary>The amount in the base currency, or what was paid abroad.</summary>
    public ForeignCurrencyViewModel Currency { get; } = new();

    /// <summary>Photos of receipts and other documents. Added and removed files are applied on Save.</summary>
    public TransactionAttachmentsViewModel Attachments { get; }

    /// <summary>„Купи дялове с тези пари“: offered for a transfer into an investment account (a sale out of one).</summary>
    public LinkedTradeEditorViewModel Trade { get; } = new();

    /// <summary>Notes used before that match what is typed, for the drop-down under "Бележка".</summary>
    public IReadOnlyList<string> NoteMatches => MatchNotes(Note);

    /// <summary>Fills the drop-down from the text as typed, so the list never lags behind the keyboard.</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> NotePopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(MatchNotes(text));

    public bool IsEditing => _editingId is not null;

    /// <summary>
    /// Which receipt this expense pays (Бележки), or that it pays none, so a wrong or missing link can be seen from
    /// the transaction too. Empty for a new record or one that is not an expense.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPaidReceipt))]
    private string _paidReceipt = string.Empty;

    public bool ShowsPaidReceipt => PaidReceipt.Length > 0;

    /// <summary>An expense or income being edited can be split across categories.</summary>
    public bool CanSplit => IsEditing && (IsExpense || IsIncome);

    public bool IsTransfer => Kind == TransactionKind.Transfer;

    public bool NeedsCategory => Kind is TransactionKind.Expense or TransactionKind.Income or TransactionKind.Refund;

    public bool NeedsTargetAmount => IsTransfer && Account is not null && TargetAccount is not null && Account.Currency != TargetAccount.Currency;

    public bool IsExpense
    {
        get => Kind == TransactionKind.Expense;
        set => Choose(TransactionKind.Expense, value);
    }

    public bool IsIncome
    {
        get => Kind == TransactionKind.Income;
        set => Choose(TransactionKind.Income, value);
    }

    /// <summary>Money given back for an expense; picks from expense categories and lowers their spending.</summary>
    public bool IsRefund
    {
        get => Kind == TransactionKind.Refund;
        set => Choose(TransactionKind.Refund, value);
    }

    public bool IsTransferSelected
    {
        get => Kind == TransactionKind.Transfer;
        set => Choose(TransactionKind.Transfer, value);
    }

    public ObservableCollection<AccountOption> Accounts { get; } = [];

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public async Task InitializeForNewAsync(DateOnly month)
    {
        await LoadOptionsAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var day = today.Year == month.Year && today.Month == month.Month ? today : month;
        Date = new DateTimeOffset(day.ToDateTime(TimeOnly.FromDateTime(DateTime.Now)));
        Account = Accounts.FirstOrDefault();
        Owner = Owners.FirstOrDefault(o => _state.Filter.Kind == OwnerFilterKind.Member ? o.MemberId == _state.Filter.MemberId : o.MemberId is null);
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOptionsAsync();
        var input = await _scopes.RunAsync(sp => sp.GetRequiredService<TransactionService>().GetForEditAsync(id, CancellationToken.None));
        Kind = input.Kind;
        Date = input.OccurredAt;
        Time = input.OccurredAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        Amount = input.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        TargetAmount = input.TargetAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        Fee = input.Fee?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        Currency.Show(input.AmountInBase, input.PaidAmount, input.PaidCurrency);
        Account = Accounts.FirstOrDefault(a => a.Id == input.AccountId);
        TargetAccount = Accounts.FirstOrDefault(a => a.Id == input.TargetAccountId);
        Categories.Select(input.CategoryId);
        Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId);
        Note = input.Note;
        Description = input.Description;
        if (input.Kind == TransactionKind.Transfer
            && await _scopes.RunAsync(sp => sp.GetRequiredService<LinkedTradeService>().FindAsync(id, CancellationToken.None)) is { } trade)
        {
            Trade.Show(trade);
            FollowTransfer();
        }

        await Attachments.LoadAsync(id);
        if (input.Kind == TransactionKind.Expense)
        {
            var receipt = await _scopes.RunAsync(sp => sp.GetRequiredService<IReceiptQueries>().ReceiptPaidByAsync(id, CancellationToken.None));
            PaidReceipt = receipt is null ? "Не е закачен за касова бележка." : ReceiptLabelText.Of(receipt);
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(CanSplit));
    }

    /// <summary>Opens the split instead of this form; unsaved changes here are left out, so save them first.</summary>
    [RelayCommand]
    private async Task SplitAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        var split = _newSplitEditor();
        await split.InitializeAsync(id);
        var host = Host;
        host?.Close();
        host?.Show(split);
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

        if (NeedsCategory && Categories.Selected is null)
        {
            Error = "Избери категория.";
            Categories.IsPicking = true; // on a phone the tiles open right away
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
            NeedsCategory ? Categories.Selected?.Id : null, Owner?.MemberId, Note, Description,
            Currency.AmountInBaseValue, Currency.PaidAmountValue, Currency.PaidCurrencyValue,
            IsTransfer && TryParse(Fee, out var fee) && fee > 0 ? fee : null);

        if (_editingId is null && input != _lookalikeShownFor && await LookalikeOfAsync(input) is { } twin)
        {
            _lookalikeShownFor = input;
            var note = string.IsNullOrWhiteSpace(twin.Note) ? string.Empty : $" ({twin.Note})";
            Error = $"Вече има същото плащане: {twin.OccurredAt.ToLocalTime():dd.MM.yyyy HH:mm}, {Formats.Money(twin.Amount, twin.Currency)}{note}. Ако е друго, натисни „Запази“ още веднъж.";
            return;
        }

        var linkMayExist = _editingId is not null;
        var removed = Attachments.RemovedKeys;
        var pending = Attachments.PendingPaths;
        try
        {
            // Off the screen's thread: the save, the linked trade and copying the photos took ~0.4 s and froze the phone.
            await _scopes.RunInBackgroundAsync(async sp =>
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
            _state.NotifyDataChanged();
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

    /// <summary>A record already entered that looks like the new one; none when the input cannot be checked (saving says why).</summary>
    private async Task<LookalikeTransaction?> LookalikeOfAsync(TransactionInput input)
    {
        try
        {
            return await _scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<TransactionService>().FindLookalikeAsync(input, CancellationToken.None));
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            return null;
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

        try
        {
            await _scopes.RunAsync(async sp =>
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
        _state.NotifyDataChanged();
    }

    private void Choose(TransactionKind kind, bool chosen)
    {
        if (chosen)
        {
            Kind = kind;
        }
    }

    private List<string> MatchNotes(string? text) =>
        [.. NoteSuggestions.Match(_knownNotes, Kind, text).Select(s => s.Note)];

    partial void OnChosenNoteChanged(string? value)
    {
        if (value is null || !NeedsCategory || Categories.Selected is not null)
        {
            return;
        }

        var usual = _knownNotes.FirstOrDefault(s => s.Kind == Kind && string.Equals(s.Note, value, StringComparison.OrdinalIgnoreCase))?.CategoryId;
        if (usual is not null)
        {
            Categories.Select(usual);
        }
    }

    partial void OnKindChanged(TransactionKind value)
    {
        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(NeedsCategory));
        OnPropertyChanged(nameof(NeedsTargetAmount));
        OnPropertyChanged(nameof(IsExpense));
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(IsIncome));
        OnPropertyChanged(nameof(IsTransferSelected));
        OnPropertyChanged(nameof(IsRefund));
        Categories.Show(value);
        FollowForm();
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
        FollowForm();
        _ = SuggestFeeAsync();
    }

    partial void OnTargetAccountChanged(AccountOption? value)
    {
        OnPropertyChanged(nameof(NeedsTargetAmount));
        FollowTransfer();
        _ = SuggestFeeAsync();
    }

    partial void OnAmountChanged(string value) => FollowForm();

    partial void OnTargetAmountChanged(string value) => FollowTransfer();

    partial void OnFeeChanged(string value) => _feeSuggested = false;

    /// <summary>Keeps the parts that follow the kind, account and amount in step with them.</summary>
    private void FollowForm()
    {
        Currency.Follow(Account?.Currency, Amount, IsTransfer);
        FollowTransfer();
    }

    /// <summary>Keeps the trade part in step with the transfer: which account, and the amount it is paid with.</summary>
    private void FollowTransfer()
    {
        Trade.Follow(IsTransfer, Account?.Id, TargetAccount?.Id, TargetAccount?.Name, Account?.Name);
        var paidIn = Trade.IsSale ? Account : TargetAccount;
        var amount = NeedsTargetAmount && !Trade.IsSale && TryParse(TargetAmount, out var received) ? received
            : TryParse(Amount, out var sent) ? sent : 0m;
        Trade.FollowAmount(amount, paidIn?.Currency ?? Formats.BaseCurrency);
    }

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

        var suggested = await _scopes.RunAsync(sp => sp.GetRequiredService<TransactionService>().SuggestFeeAsync(from.Id, to.Id, CancellationToken.None));
        if (Account == from && TargetAccount == to && (Fee.Length == 0 || _feeSuggested))
        {
            Fee = suggested?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
            _feeSuggested = true;
        }
    }

    private async Task LoadOptionsAsync()
    {
        var (accounts, categories, members) = await _scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.AccountsAsync(CancellationToken.None), await lookups.CategoriesAsync(CancellationToken.None), await lookups.MembersAsync(CancellationToken.None));
        });
        var rates = await _scopes.RunAsync(sp => sp.GetRequiredService<Application.Currencies.CurrencyService>().RatesAsync(CancellationToken.None));
        var (investmentAccounts, instruments) = await _scopes.RunAsync(async sp => (
            await sp.GetRequiredService<LinkedTradeService>().InvestmentAccountsAsync(CancellationToken.None),
            await sp.GetRequiredService<InvestmentService>().InstrumentsAsync(CancellationToken.None)));
        Trade.Load(investmentAccounts, instruments);
        _knownNotes = await _scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().NoteSuggestionsAsync(CancellationToken.None));
        Currency.Load(rates);

        Accounts.Clear();
        foreach (var a in accounts)
        {
            Accounts.Add(a);
        }

        Categories.Load(categories, Kind);

        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }

    private static bool TryParse(string? text, out decimal value) => Numbers.TryParse(text, out value);

    private static DateTimeOffset Combine(DateTimeOffset date, string time)
    {
        var t = TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out var parsed) ? parsed : new TimeOnly(12, 0);
        var local = DateOnly.FromDateTime(date.Date).ToDateTime(t);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}
