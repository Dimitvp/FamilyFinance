using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Shopping;
using FamilyFinance.Application.Text;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// Shopping lists: the family's shared ones and personal ones shown only to the owner and invited members.
/// Ticking an item puts it in the basket; "Изчисти взетите" empties the basket after the shop.
/// The groups of the shop are edited by <see cref="GroupsEditor"/>; the layout is <see cref="ShoppingListLayout"/>.
/// </summary>
public sealed partial class ShoppingListPageViewModel : PageViewModel
{
    private readonly IScopeRunner _scopes;
    private readonly IShoppingListViewStore _viewStore;
    private IReadOnlyList<string> _productNames = [];
    private Guid? _keepSelected;
    private bool _sortByName;

    [ObservableProperty] private ShoppingListChoice? _selectedList;
    [ObservableProperty] private string _newItemText = string.Empty;
    [ObservableProperty] private string _newItemQuantity = string.Empty;
    [ObservableProperty] private bool _isCreating;
    [ObservableProperty] private string _newListName = string.Empty;
    [ObservableProperty] private OwnerChoice? _newListOwner;
    [ObservableProperty] private string? _error;

    public ShoppingListPageViewModel(AppState state, IScopeRunner scopes, IShoppingListViewStore viewStore)
        : base(state)
    {
        _scopes = scopes;
        _viewStore = viewStore;
        _sortByName = viewStore.ShoppingByName;
        GroupsEditor = new ShoppingGroupsEditorViewModel(scopes, ReloadSelectedAsync, message => Error = message);
    }

    public override string Title => "Списък за пазар";

    /// <summary>The parts of the shop, for making, renaming, ordering and removing.</summary>
    public ShoppingGroupsEditorViewModel GroupsEditor { get; }

    public ObservableCollection<ShoppingListChoice> Lists { get; } = [];

    public ObservableCollection<ShoppingItemRow> Items { get; } = [];

    /// <summary>The selected list's items by part of the shop, in the shop's order; "Други" last.</summary>
    public ObservableCollection<ShoppingSection> Sections { get; } = [];

    /// <summary>Within each group alphabetically (remembered on this device); otherwise in the order added.</summary>
    public bool SortByName
    {
        get => _sortByName;
        set
        {
            if (SetProperty(ref _sortByName, value))
            {
                _viewStore.SaveShoppingByName(value);
                ShowItems();
            }
        }
    }

    public ObservableCollection<OwnerChoice> Owners { get; } = [];

    /// <summary>Members who may be invited to the selected personal list.</summary>
    public ObservableCollection<InviteToggle> Invitations { get; } = [];

    public bool HasList => SelectedList is not null;

    public bool IsEmpty => Lists.Count == 0 && !IsCreating;

    public bool CanInvite => Invitations.Count > 0;

    public string Summary => SelectedList is not null
        ? $"{Items.Count(i => !i.IsTaken)} за купуване · {Items.Count(i => i.IsTaken)} взети"
        : "Общите списъци се виждат от всички; личните — само от теб и поканените.";

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ProductPopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_productNames, text));

    /// <summary>The page is opened: a message left from before goes.</summary>
    public override async Task LoadAsync()
    {
        Error = null;
        await ShowListsAsync();
    }

    /// <summary>
    /// Reads the lists and groups again. Leaves <see cref="Error"/> alone, so a change that was refused still says why
    /// after the list is shown again.
    /// </summary>
    private async Task ShowListsAsync()
    {
        var filter = State.Filter;
        var (lists, members, names, groups) = await _scopes.RunAsync(async sp =>
        {
            var service = sp.GetRequiredService<ShoppingListService>();
            return (await service.ListAsync(filter, CancellationToken.None),
                await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None),
                await service.ProductNamesAsync(CancellationToken.None),
                await sp.GetRequiredService<ShoppingGroupService>().ListAsync(CancellationToken.None));
        });

        _productNames = names;
        GroupsEditor.Show(groups);
        var memberNames = members.ToDictionary(m => m.Id, m => m.Name);
        var selectedId = _keepSelected ?? SelectedList?.Id;
        Lists.Clear();
        foreach (var list in lists)
        {
            Lists.Add(new ShoppingListChoice(list, list.Owner.MemberId is { } owner ? memberNames.GetValueOrDefault(owner) : null, members));
        }

        Owners.Clear();
        Owners.Add(new OwnerChoice("Общ — за цялото семейство", Ownership.Shared));
        foreach (var member in members)
        {
            Owners.Add(new OwnerChoice($"Личен на {member.Name}", Ownership.Of(member.Id)));
        }

        _keepSelected = null;
        SelectedList = Lists.FirstOrDefault(l => l.Id == selectedId) ?? Lists.FirstOrDefault();
        ShowItems();
        OnPropertyChanged(nameof(IsEmpty));
    }

    partial void OnSelectedListChanged(ShoppingListChoice? value) => ShowItems();

    partial void OnIsCreatingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    [RelayCommand]
    private void StartNewList()
    {
        NewListName = string.Empty;
        NewListOwner = State.Filter.Kind == OwnerFilterKind.Member
            ? Owners.FirstOrDefault(o => o.Owner.MemberId == State.Filter.MemberId) ?? Owners.FirstOrDefault()
            : Owners.FirstOrDefault();
        IsCreating = true;
    }

    [RelayCommand]
    private void CancelNewList() => IsCreating = false;

    [RelayCommand]
    private async Task CreateListAsync()
    {
        if (string.IsNullOrWhiteSpace(NewListName) || NewListOwner is not { } owner)
        {
            Error = "Дай име на списъка.";
            return;
        }

        var name = NewListName;
        _keepSelected = await Do(s => s.CreateAsync(name, owner.Owner, CancellationToken.None));
        IsCreating = false;
        await ShowListsAsync();
    }

    [RelayCommand]
    private async Task DeleteListAsync()
    {
        if (SelectedList is { } list)
        {
            await Do(s => s.DeleteAsync(list.Id, CancellationToken.None));
            SelectedList = null;
            await ShowListsAsync();
        }
    }

    [RelayCommand]
    private async Task AddItemAsync()
    {
        if (SelectedList is not { } list || string.IsNullOrWhiteSpace(NewItemText))
        {
            return;
        }

        var (text, quantity) = (NewItemText, NewItemQuantity);
        await Do(s => s.AddItemAsync(list.Id, text, quantity, CancellationToken.None));
        NewItemText = string.Empty;
        NewItemQuantity = string.Empty;
        await ReloadSelectedAsync();
    }

    [RelayCommand]
    private Task ClearTakenAsync() => ChangeSelectedAsync((s, list) => s.ClearTakenAsync(list, CancellationToken.None));

    private Task MoveItemAsync(ShoppingItemRow row, Guid? groupId) =>
        ChangeSelectedAsync((s, list) => s.SetGroupAsync(list, row.Id, groupId, CancellationToken.None));

    private Task ToggleAsync(ShoppingItemRow row) =>
        ChangeSelectedAsync((s, list) => s.SetTakenAsync(list, row.Id, row.IsTaken, CancellationToken.None));

    private Task RemoveAsync(ShoppingItemRow row) =>
        ChangeSelectedAsync((s, list) => s.RemoveItemAsync(list, row.Id, CancellationToken.None));

    private Task InviteAsync(InviteToggle toggle) =>
        ChangeSelectedAsync((s, list) => s.SetInvitedAsync(list, toggle.MemberId, toggle.IsInvited, CancellationToken.None));

    /// <summary>A change to the selected list, then the list shown again; nothing when no list is selected.</summary>
    private async Task ChangeSelectedAsync(Func<ShoppingListService, Guid, Task> work)
    {
        if (SelectedList is { } list)
        {
            await Do(s => work(s, list.Id));
            await ReloadSelectedAsync();
        }
    }

    private async Task ReloadSelectedAsync()
    {
        _keepSelected = SelectedList?.Id;
        await ShowListsAsync();
    }

    private void ShowItems()
    {
        Items.Clear();
        Sections.Clear();
        Invitations.Clear();
        if (SelectedList is { } list)
        {
            var groups = GroupsEditor.Groups;
            var rows = ShoppingListLayout.Order(list.View.Items.Select(i => new ShoppingItemRow(i, ToggleAsync, RemoveAsync, groups, MoveItemAsync)), SortByName);
            foreach (var row in rows)
            {
                Items.Add(row);
            }

            foreach (var section in ShoppingListLayout.Sections(rows, groups, _viewStore))
            {
                Sections.Add(section);
            }

            if (list.View.Owner.MemberId is { } owner)
            {
                foreach (var member in list.Members.Where(m => m.Id != owner))
                {
                    Invitations.Add(new InviteToggle(member.Id, member.Name, list.View.SharedWith.Contains(member.Id), InviteAsync));
                }
            }
        }

        OnPropertyChanged(nameof(HasList));
        OnPropertyChanged(nameof(CanInvite));
        OnPropertyChanged(nameof(Summary));
    }

    private async Task Do(Func<ShoppingListService, Task> work) =>
        await Do(async s =>
        {
            await work(s);
            return true;
        });

    private async Task<T> Do<T>(Func<ShoppingListService, Task<T>> work)
    {
        try
        {
            Error = null;
            return await _scopes.RunAsync(sp => work(sp.GetRequiredService<ShoppingListService>()));
        }
        catch (DomainException e)
        {
            Error = e.Message;
            return default!;
        }
    }
}
