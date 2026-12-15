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
        // A click on the open category closes it (a ListBox alone never deselects).
        CategorySlice? pressed = null;
        var wasSelected = false;
        legend.AddHandler(PointerPressedEvent, (_, e) =>
        {
            pressed = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as CategorySlice;
            wasSelected = pressed is not null && ReferenceEquals(pressed, (DataContext as StatisticsPageViewModel)?.Selected);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        legend.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var released = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as CategorySlice;
            if (pressed is not null && ReferenceEquals(pressed, released) && DataContext is StatisticsPageViewModel vm)
            {
                // After the ListBox has done its own selecting (on a touch screen it selects on release).
                var slice = pressed;
                var was = wasSelected;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => vm.Clicked(slice, was));
            }

            pressed = null;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        legend.PointerExited += (_, _) =>
        {
            if (DataContext is StatisticsPageViewModel vm)
            {
                vm.Hovered = null;
            }
        };
    }
}
