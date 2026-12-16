using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace FamilyFinance.Ui.Views.Pages;

public partial class ProductGroupsView : UserControl
{
    public ProductGroupsView() => InitializeComponent();

    /// <summary>The group box appears when its row is clicked: put the cursor in it and open the list of groups.</summary>
    private void OnEditorShown(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is AutoCompleteBox box)
        {
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.IsDropDownOpen = true;
            });
        }
    }
}
