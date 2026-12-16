using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Shopping;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// The parts of the shop the shopping lists are grouped by: made, renamed, put in the shop's order and removed.
/// After each change the page reloads, since the items' sections follow the groups.
/// </summary>
/// <param name="changed">Called after every change, so the page can show the list again.</param>
/// <param name="report">Shows why a change was refused; null clears the message.</param>
public sealed partial class ShoppingGroupsEditorViewModel(IScopeRunner scopes, Func<Task> changed, Action<string?> report) : ObservableObject
{
    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _newGroupName = string.Empty;

    /// <summary>The groups as the list uses them, in the shop's order.</summary>
    public IReadOnlyList<ShoppingGroupView> Groups { get; private set; } = [];

    /// <summary>The groups in the editor, one row each.</summary>
    public ObservableCollection<ShoppingGroupRow> Rows { get; } = [];

    public bool HasGroups => Groups.Count > 0;

    public bool HasNoGroups => Groups.Count == 0;

    public void Show(IReadOnlyList<ShoppingGroupView> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        Groups = groups;
        Rows.Clear();
        for (var i = 0; i < groups.Count; i++)
        {
            Rows.Add(new ShoppingGroupRow(groups[i], isFirst: i == 0, isLast: i == groups.Count - 1, RenameAsync, MoveAsync, DeleteAsync));
        }

        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(HasNoGroups));
    }

    [RelayCommand]
    private void ToggleEditing() => IsEditing = !IsEditing;

    [RelayCommand]
    private async Task AddAsync()
    {
        if (string.IsNullOrWhiteSpace(NewGroupName))
        {
            return;
        }

        var name = NewGroupName;
        await ChangeAsync(g => g.AddAsync(name, CancellationToken.None));
        NewGroupName = string.Empty;
        await changed();
    }

    [RelayCommand]
    private async Task AddUsualAsync()
    {
        await ChangeAsync(g => g.AddUsualAsync(CancellationToken.None));
        await changed();
    }

    private async Task RenameAsync(ShoppingGroupRow row)
    {
        await ChangeAsync(g => g.RenameAsync(row.Id, row.Name, CancellationToken.None));
        await changed();
    }

    private async Task MoveAsync(ShoppingGroupRow row, int step)
    {
        await ChangeAsync(g => g.MoveAsync(row.Id, step, CancellationToken.None));
        await changed();
    }

    private async Task DeleteAsync(ShoppingGroupRow row)
    {
        await ChangeAsync(g => g.DeleteAsync(row.Id, CancellationToken.None));
        await changed();
    }

    private async Task ChangeAsync(Func<ShoppingGroupService, Task> work)
    {
        try
        {
            report(null);
            await scopes.RunAsync(async sp =>
            {
                await work(sp.GetRequiredService<ShoppingGroupService>());
                return true;
            });
        }
        catch (DomainException e)
        {
            report(e.Message);
        }
    }
}
