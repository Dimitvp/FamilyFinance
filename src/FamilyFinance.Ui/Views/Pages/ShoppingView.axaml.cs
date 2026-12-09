using Avalonia.Controls;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Views.Pages;

public sealed partial class ShoppingView : UserControl
{
    public ShoppingView()
    {
        InitializeComponent();
        ListOrDetailsSwitcher.Attach(this, Body, Panels, nameof(ShoppingPageViewModel.HasSelection));
    }
}
