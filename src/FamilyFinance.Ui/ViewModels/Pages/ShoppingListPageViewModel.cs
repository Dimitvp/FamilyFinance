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
/// </summary>
public sealed partial class ShoppingListPageViewModel(AppState state, IScopeRunner scopes, IShoppingListViewStore viewStore) : PageViewModel(state)
{
    /// <summary>Things nobody has put in a group: last, as in the shop.</summary>
    public const string OtherTitle = "Други";

    private static readonly StringComparer ByName = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("bg-BG"), ignoreCase: true);

    private IReadOnlyList<string> _productNames = [];
    private IReadOnlyList<ShoppingGroupView> _groups = [];
    private Guid? _keepSelected;
    private bool _sortByName = viewStore.ShoppingByName;

    [ObservableProperty] private ShoppingListChoice? _selectedList;
    [ObservableProperty] private string _newItemText = string.Empty;
    [ObservableProperty] private string _newItemQuantity = string.Empty;
    [ObservableProperty] private bool _isCreating;
    [ObservableProperty] private string _newListName = string.Empty;
    [ObservableProperty] private OwnerChoice? _newListOwner;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _isEditingGroups;
    [ObservableProperty] private string _newGroupName = string.Empty;

    public override string Title => "Списък за пазар";

    public ObservableCollection<ShoppingListChoice> Lists { get; } = [];

    public ObservableCollection<ShoppingItemRow> Items { get; } = [];

    /// <summary>The selected list's items by part of the shop, in the shop's order; "Други" last.</summary>
    public ObservableCollection<ShoppingSection> Sections { get; } = [];

    /// <summary>The parts of the shop, for making, renaming, ordering and removing.</summary>
    public ObservableCollection<ShoppingGroupRow> Groups { get; } = [];

    public bool HasGroups => _groups.Count > 0;

    public bool HasNoGroups => _groups.Count == 0;

    /// <summary>Within each group alphabetically (remembered on this device); otherwise in the order added.</summary>
    public bool SortByName
    {
        get => _sortByName;
        set
        {
            if (SetProperty(ref _sortByName, value))
            {
                viewStore.SaveShoppingByName(value);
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

    public string Summary => SelectedList is { } list
        ? $"{Items.Count(i => !i.IsTaken)} за купуване · {Items.Count(i => i.IsTaken)} взети"
        : "Общите списъци се виждат от всички; личните — само от теб и поканените.";

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> ProductPopulator =>
        (text, _) => Task.FromResult<IEnumerable<object>>(TextSuggestions.Match(_productNames, text));

    public override async Task LoadAsync()
    {
        Error = null;
        var filter = State.Filter;
        var (lists, members, names, groups) = await scopes.RunAsync(async sp =>
        {
            var service = sp.GetRequiredService<ShoppingListService>();
            return (await service.ListAsync(filter, CancellationToken.None),
                await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None),
                await service.ProductNamesAsync(CancellationToken.None),
                await sp.GetRequiredService<ShoppingGroupService>().ListAsync(CancellationToken.None));
        });

        _productNames = names;
        _groups = groups;
        Groups.Clear();
        for (var i = 0; i < groups.Count; i++)
        {
            Groups.Add(new ShoppingGroupRow(groups[i], isFirst: i == 0, isLast: i == groups.Count - 1, RenameGroupAsync, MoveGroupAsync, DeleteGroupAsync));
        }

        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(HasNoGroups));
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
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteListAsync()
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.DeleteAsync(list.Id, CancellationToken.None); return 0; });
            SelectedList = null;
            await LoadAsync();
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
    private void ToggleGroupEditing() => IsEditingGroups = !IsEditingGroups;

    [RelayCommand]
    private async Task AddGroupAsync()
    {
        if (string.IsNullOrWhiteSpace(NewGroupName))
        {
            return;
        }

        var name = NewGroupName;
        await DoGroups(g => g.AddAsync(name, CancellationToken.None));
        NewGroupName = string.Empty;
        await ReloadSelectedAsync();
    }

    [RelayCommand]
    private async Task AddUsualGroupsAsync()
    {
        await DoGroups(g => g.AddUsualAsync(CancellationToken.None));
        await ReloadSelectedAsync();
    }

    private async Task RenameGroupAsync(ShoppingGroupRow row)
    {
        await DoGroups(async g => { await g.RenameAsync(row.Id, row.Name, CancellationToken.None); return 0; });
        await ReloadSelectedAsync();
    }

    private async Task MoveGroupAsync(ShoppingGroupRow row, int step)
    {
        await DoGroups(async g => { await g.MoveAsync(row.Id, step, CancellationToken.None); return 0; });
        await ReloadSelectedAsync();
    }

    private async Task DeleteGroupAsync(ShoppingGroupRow row)
    {
        await DoGroups(async g => { await g.DeleteAsync(row.Id, CancellationToken.None); return 0; });
        await ReloadSelectedAsync();
    }

    private async Task MoveItemAsync(ShoppingItemRow row, Guid? groupId)
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.SetGroupAsync(list.Id, row.Id, groupId, CancellationToken.None); return 0; });
            await ReloadSelectedAsync();
        }
    }

    [RelayCommand]
    private async Task ClearTakenAsync()
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.ClearTakenAsync(list.Id, CancellationToken.None); return 0; });
            await ReloadSelectedAsync();
        }
    }

    private async Task ToggleAsync(ShoppingItemRow row)
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.SetTakenAsync(list.Id, row.Id, row.IsTaken, CancellationToken.None); return 0; });
            await ReloadSelectedAsync();
        }
    }

    private async Task RemoveAsync(ShoppingItemRow row)
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.RemoveItemAsync(list.Id, row.Id, CancellationToken.None); return 0; });
            await ReloadSelectedAsync();
        }
    }

    private async Task InviteAsync(InviteToggle toggle)
    {
        if (SelectedList is { } list)
        {
            await Do(async s => { await s.SetInvitedAsync(list.Id, toggle.MemberId, toggle.IsInvited, CancellationToken.None); return 0; });
            await ReloadSelectedAsync();
        }
    }

    private async Task ReloadSelectedAsync()
    {
        _keepSelected = SelectedList?.Id;
        await LoadAsync();
    }

    private void ShowItems()
    {
        Items.Clear();
        Sections.Clear();
        Invitations.Clear();
        if (SelectedList is { } list)
        {
            var rows = list.View.Items
                .Select(i => new ShoppingItemRow(i, ToggleAsync, RemoveAsync, _groups, MoveItemAsync))
                .OrderBy(r => r.IsTaken)
                .ThenBy(r => SortByName ? r.Text : string.Empty, ByName)
                .ThenBy(r => r.AddedAt)
                .ToList();
            rows.ForEach(Items.Add);
            foreach (var section in Sectioned(rows))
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

    /// <summary>One section per group that has items, in the shop's order; without groups, one plain section.</summary>
    private IEnumerable<ShoppingSection> Sectioned(List<ShoppingItemRow> rows)
    {
        if (_groups.Count == 0)
        {
            if (rows.Count > 0)
            {
                yield return new ShoppingSection(null, null, rows, isOpen: true, viewStore);
            }

            yield break;
        }

        var known = _groups.Select(g => g.Id).ToHashSet();
        var closed = viewStore.ShoppingClosedGroups;
        foreach (var group in _groups)
        {
            var inGroup = rows.Where(r => r.GroupId == group.Id).ToList();
            var key = group.Id.ToString("N");
            if (inGroup.Count > 0)
            {
                yield return new ShoppingSection(key, group.Name, inGroup, !closed.Contains(key), viewStore);
            }
        }

        var rest = rows.Where(r => r.GroupId is not { } id || !known.Contains(id)).ToList();
        if (rest.Count > 0)
        {
            yield return new ShoppingSection(ShoppingSection.OtherKey, OtherTitle, rest, !closed.Contains(ShoppingSection.OtherKey), viewStore);
        }
    }

    private async Task<T> DoGroups<T>(Func<ShoppingGroupService, Task<T>> work)
    {
        try
        {
            Error = null;
            return await scopes.RunAsync(sp => work(sp.GetRequiredService<ShoppingGroupService>()));
        }
        catch (DomainException e)
        {
            Error = e.Message;
            return default!;
        }
    }

    private async Task<T> Do<T>(Func<ShoppingListService, Task<T>> work)
    {
        try
        {
            Error = null;
            return await scopes.RunAsync(sp => work(sp.GetRequiredService<ShoppingListService>()));
        }
        catch (DomainException e)
        {
            Error = e.Message;
            return default!;
        }
    }
}

public sealed record OwnerChoice(string Label, Ownership Owner)
{
    public override string ToString() => Label;
}

public sealed class ShoppingListChoice(ShoppingListView view, string? ownerName, IReadOnlyList<MemberOption> members)
{
    public ShoppingListView View { get; } = view;

    public IReadOnlyList<MemberOption> Members { get; } = members;

    public Guid Id => View.Id;

    public string Label => (ownerName is null ? View.Name : $"{View.Name} · {ownerName}") + (View.ToBuy > 0 ? $" ({View.ToBuy})" : string.Empty);

    public override string ToString() => Label;
}

public sealed partial class ShoppingItemRow : ObservableObject
{
    private readonly Func<ShoppingItemRow, Task> _toggle;
    private readonly Func<ShoppingItemRow, Task> _remove;
    private bool _isTaken;

    public ShoppingItemRow(
        ShoppingItemView item,
        Func<ShoppingItemRow, Task> toggle,
        Func<ShoppingItemRow, Task> remove,
        IReadOnlyList<ShoppingGroupView> groups,
        Func<ShoppingItemRow, Guid?, Task> move)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(groups);
        Id = item.Id;
        Text = item.Text;
        Quantity = item.Quantity;
        IsLinked = item.ProductId is not null;
        GroupId = item.GroupId;
        AddedAt = item.AddedAt;
        _isTaken = item.IsTaken;
        _toggle = toggle;
        _remove = remove;
        var inKnownGroup = groups.Any(g => g.Id == item.GroupId);
        Moves = groups.Count == 0
            ? []
            : [.. groups.Select(g => new GroupMove(g.Name, g.Id == item.GroupId, () => move(this, g.Id))),
               new GroupMove(ShoppingListPageViewModel.OtherTitle, !inKnownGroup, () => move(this, null))];
    }

    public Guid Id { get; }

    public string Text { get; }

    public string? Quantity { get; }

    public bool HasQuantity => Quantity is not null;

    /// <summary>Known from the receipts, so its prices can be compared.</summary>
    public bool IsLinked { get; }

    public Guid? GroupId { get; }

    public DateTimeOffset AddedAt { get; }

    /// <summary>Where it can be put: each group, then "Други". Empty while there are no groups.</summary>
    public IReadOnlyList<GroupMove> Moves { get; }

    public bool CanMove => Moves.Count > 0;

    public bool IsTaken
    {
        get => _isTaken;
        set
        {
            if (SetProperty(ref _isTaken, value))
            {
                _ = _toggle(this);
            }
        }
    }

    [RelayCommand]
    private Task RemoveAsync() => _remove(this);
}

/// <summary>One choice in an item's "put in group" menu.</summary>
public sealed partial class GroupMove(string name, bool isCurrent, Func<Task> move)
{
    public string Name { get; } = name;

    public bool IsCurrent { get; } = isCurrent;

    public string Label => IsCurrent ? $"✓ {Name}" : Name;

    [RelayCommand]
    private Task MoveAsync() => move();
}

/// <param name="Title">The group's name, "Други" for the rest, or null when the family has no groups.</param>
/// <summary>
/// A group of the list. A group can be closed with its heading (on this device, remembered): what is in it then
/// stays out of the way, and the heading still says how many things are left to buy.
/// </summary>
public sealed partial class ShoppingSection(string? key, string? title, IReadOnlyList<ShoppingItemRow> items, bool isOpen, IShoppingListViewStore store) : ObservableObject
{
    /// <summary>The key of the section of things in no group ("Други").</summary>
    public const string OtherKey = "other";

    [ObservableProperty]
    private bool _isOpen = isOpen;

    public string? Title => title;

    public IReadOnlyList<ShoppingItemRow> Items => items;

    public bool HasTitle => title is not null;

    /// <summary>"3" or "2 от 3" when some are taken: enough to know a closed group still has things to buy.</summary>
    public string Count => items.Count(i => i.IsTaken) is var taken and > 0
        ? $"{items.Count - taken} от {items.Count}"
        : items.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

    partial void OnIsOpenChanged(bool value)
    {
        if (key is not null)
        {
            store.SaveShoppingGroupClosed(key, !value);
        }
    }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}

/// <summary>A group in the editor: its name is saved when the field is left or Enter is pressed.</summary>
public sealed partial class ShoppingGroupRow(
    ShoppingGroupView group,
    bool isFirst,
    bool isLast,
    Func<ShoppingGroupRow, Task> rename,
    Func<ShoppingGroupRow, int, Task> move,
    Func<ShoppingGroupRow, Task> delete) : ObservableObject
{
    [ObservableProperty] private string _name = group.Name;

    public Guid Id { get; } = group.Id;

    public bool CanMoveUp { get; } = !isFirst;

    public bool CanMoveDown { get; } = !isLast;

    [RelayCommand]
    private Task CommitAsync() =>
        string.IsNullOrWhiteSpace(Name) || Name.Trim() == group.Name ? Task.CompletedTask : rename(this);

    [RelayCommand]
    private Task UpAsync() => move(this, -1);

    [RelayCommand]
    private Task DownAsync() => move(this, +1);

    [RelayCommand]
    private Task DeleteAsync() => delete(this);
}

public sealed class InviteToggle(Guid memberId, string name, bool isInvited, Func<InviteToggle, Task> changed) : ObservableObject
{
    private bool _isInvited = isInvited;

    public Guid MemberId { get; } = memberId;

    public string Name { get; } = name;

    public bool IsInvited
    {
        get => _isInvited;
        set
        {
            if (SetProperty(ref _isInvited, value))
            {
                _ = changed(this);
            }
        }
    }
}
