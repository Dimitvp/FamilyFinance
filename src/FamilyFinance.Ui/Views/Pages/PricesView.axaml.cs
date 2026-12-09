using Avalonia.Controls;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Views.Pages;

public sealed partial class PricesView : UserControl
{
    public PricesView()
    {
        InitializeComponent();
        ListOrDetailsSwitcher.Attach(this, Body, Products, nameof(PricesPageViewModel.HasSelection));
    }
}
