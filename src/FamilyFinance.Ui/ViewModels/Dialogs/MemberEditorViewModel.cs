using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Household;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>Add, rename or remove a person in the household; the name then shows everywhere an owner is picked.</summary>
public sealed partial class MemberEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private RoleOption _role = SetupWizardViewModel.Roles[1];

    [ObservableProperty]
    private bool _isConfirmingDelete;

    public override string Title => _editingId is null ? "Нов член на семейството" : "Член на семейството";

    public override double Width => 460;

    public bool IsEditing => _editingId is not null;

    public static IReadOnlyList<RoleOption> Roles => SetupWizardViewModel.Roles;

    public void InitializeForNew()
    {
        _editingId = null;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        var member = (await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None)))
            .FirstOrDefault(m => m.Id == id) ?? throw new NotFoundException("Member", id);
        _editingId = id;
        Name = member.Name;
        Role = Roles.First(r => r.Value == member.Role);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async service =>
    {
        var input = new MemberInput(Name, Role.Value);
        if (_editingId is { } id)
        {
            await service.UpdateAsync(id, input, CancellationToken.None);
        }
        else
        {
            await service.AddAsync(input, CancellationToken.None);
        }
    });

    /// <summary>First click asks, the second removes — and only someone who owns nothing yet.</summary>
    [RelayCommand]
    private Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return Task.CompletedTask;
        }

        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return Task.CompletedTask;
        }

        return RunAsync(service => service.DeleteAsync(id, CancellationToken.None));
    }

    private async Task RunAsync(Func<MemberService, Task> work)
    {
        Error = null;
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await work(sp.GetRequiredService<MemberService>());
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
            IsConfirmingDelete = false;
        }
    }
}
