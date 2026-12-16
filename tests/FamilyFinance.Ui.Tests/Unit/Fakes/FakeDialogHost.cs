using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Remembers the dialogs shown and whether one was closed.</summary>
internal sealed class FakeDialogHost : IDialogHost
{
    public List<DialogViewModel> Shown { get; } = [];

    public bool WasClosed { get; private set; }

    public void Show(DialogViewModel dialog) => Shown.Add(dialog);

    public void Close() => WasClosed = true;
}
