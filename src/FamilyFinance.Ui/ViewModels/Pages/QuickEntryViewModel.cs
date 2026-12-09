using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// One line on the transactions page: "12,50 храна лидл" + Enter adds the expense now, to the chosen account.
/// What the line is read as is shown before it is added.
/// </summary>
public sealed partial class QuickEntryViewModel(IScopeRunner scopes) : ObservableObject
{
    private IReadOnlyList<CategoryOption> _categories = [];
    private Dictionary<Guid, string> _parents = [];
    private QuickEntry? _entry;

    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private AccountOption? _account;
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private bool _canAdd;
    [ObservableProperty] private bool _isProblem;

    /// <summary>The example line shown while the box is empty; on a phone it is left out to save room.</summary>
    [ObservableProperty] private bool _isHint;

    /// <summary>Raised after a transaction was added, so the list can reload.</summary>
    public event EventHandler? Added;

    public ObservableCollection<AccountOption> Accounts { get; } = [];

    public async Task LoadAsync()
    {
        var (categories, accounts, last) = await scopes.RunAsync(async sp =>
        {
            var lookups = sp.GetRequiredService<ILookupQueries>();
            return (await lookups.CategoriesAsync(CancellationToken.None),
                await lookups.AccountsAsync(CancellationToken.None),
                await sp.GetRequiredService<ITransactionQueries>().LastAccountAsync(TransactionKind.Expense, CancellationToken.None));
        });

        _categories = categories;
        _parents = categories.ToDictionary(c => c.Id, c => c.Name);
        var keep = Account?.Id ?? last;
        Accounts.Clear();
        foreach (var account in accounts.Where(a => a.Type is "BankCurrent" or "Card" or "Cash" or "Savings"))
        {
            Accounts.Add(account);
        }

        Account = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault();
        if (Text.Length > 0 || Preview.Length == 0)
        {
            Read(); // keep "Добавено: …" after the reload that follows an add
        }
    }

    partial void OnTextChanged(string value) => Read();

    partial void OnAccountChanged(AccountOption? value)
    {
        if (Text.Length > 0)
        {
            Read();
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_entry is not { Category: { } category } entry || Account is not { } account)
        {
            return;
        }

        try
        {
            await scopes.RunAsync(sp => sp.GetRequiredService<TransactionService>().CreateAsync(
                new TransactionInput(entry.Kind, DateTimeOffset.Now, entry.Amount, account.Id, null, null, category.Id, account.OwnerMemberId, entry.Note, null),
                CancellationToken.None));
            Text = string.Empty;
            Preview = $"Добавено: {Formats.Money(entry.Amount, account.Currency)} · {Name(category)}";
            IsProblem = false;
            IsHint = false;
            Added?.Invoke(this, EventArgs.Empty);
        }
        catch (DomainException e)
        {
            Preview = e.Message;
            IsProblem = true;
            IsHint = false;
        }
    }

    private void Read()
    {
        _entry = QuickEntryParser.Parse(Text, _categories);
        CanAdd = _entry is { Category: not null } && Account is not null;
        IsProblem = _entry is { Category: null };
        IsHint = _entry is null && string.IsNullOrWhiteSpace(Text);
        Preview = _entry switch
        {
            null when string.IsNullOrWhiteSpace(Text) => "Напр. „12,50 храна лидл“ или „+2000 заплата“ — Enter добавя.",
            null => "Липсва сума.",
            { Category: null } => "Няма такава категория — напиши дума от името ѝ.",
            { } e => $"{(e.Kind == TransactionKind.Income ? "Приход" : "Разход")} {Formats.Money(e.Amount, Account?.Currency)} · {Name(e.Category!)}{(e.Note is { } n ? $" · „{n}“" : string.Empty)} · днес",
        };
    }

    private string Name(CategoryOption category) =>
        category.ParentId is { } parent && _parents.TryGetValue(parent, out var name) ? $"{name} · {category.Name}" : category.Name;
}
