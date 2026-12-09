using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Views.Pages;

public sealed partial class StatisticsView : UserControl
{
    public StatisticsView()
    {
        InitializeComponent();

        // A row under the mouse lifts its slice, as the slice under the mouse marks its row.
        legend.PointerMoved += (_, e) =>
        {
            if (DataContext is StatisticsPageViewModel vm)
            {
                var item = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
                vm.Hovered = item?.DataContext as CategorySlice;
            }
        };
        legend.PointerExited += (_, _) =>
        {
            if (DataContext is StatisticsPageViewModel vm)
            {
                vm.Hovered = null;
            }
        };
    }
}
