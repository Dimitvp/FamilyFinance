using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Views;

/// <summary>
/// The whole app inside a window or a phone screen. It tells the shell how wide it is, so the layout switches to the
/// phone one (top bar, drawer, bottom bar) on a narrow screen or window.
/// </summary>
public sealed partial class ShellView : UserControl
{
    private bool _loaded;

    public ShellView()
    {
        InitializeComponent();
        DataTemplates.Insert(0, new PageViewCache(DataTemplates.ToList()));
        AttachedToVisualTree += async (_, _) =>
        {
            if (!_loaded && DataContext is ShellViewModel shell)
            {
                _loaded = true;
                await shell.LoadCommand.ExecuteAsync(null);
            }
        };
    }

    /// <summary>A tap on a person in the "whose budget" menu picks them and closes the menu; a tap between them does nothing.</summary>
    private void OnOwnerPicked(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual tapped && tapped.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            OwnerButton.Flyout?.Hide();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (DataContext is ShellViewModel shell)
        {
            shell.Width = e.NewSize.Width;
        }
    }
}
