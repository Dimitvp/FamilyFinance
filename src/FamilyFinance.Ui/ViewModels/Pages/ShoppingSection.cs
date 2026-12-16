using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Pages;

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
