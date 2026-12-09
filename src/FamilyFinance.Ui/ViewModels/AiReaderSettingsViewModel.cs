using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Settings → Четене на бележки с AI: off by default; which service reads the photos, its model, and the user's own key
/// (kept per service, encrypted on this computer).
/// </summary>
public sealed partial class AiReaderSettingsViewModel : ViewModelBase
{
    private readonly IAiReaderSettingsStore _store;
    private bool _loading;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private Choice<AiProvider> _provider;

    [ObservableProperty]
    private string _model = string.Empty;

    [ObservableProperty]
    private string _key = string.Empty;

    [ObservableProperty]
    private string? _status;

    public AiReaderSettingsViewModel(IAiReaderSettingsStore store)
    {
        _store = store;
        var current = store.AiReader;
        _loading = true;
        _isEnabled = current.Enabled;
        _provider = Providers.First(p => p.Value == current.Provider);
        _model = current.Model;
        _loading = false;
    }

    public IReadOnlyList<Choice<AiProvider>> Providers { get; } =
        [.. AiProviders.All.Select(p => new Choice<AiProvider>(p, AiProviders.DisplayName(p)))];

    public bool HasKey => _store.HasAiKey(Provider.Value);

    public string KeyHint => HasKey
        ? "Има запазен ключ. Нов ключ заменя стария; празно поле и „Запази“ го трие."
        : $"Ключ се създава на {AiProviders.KeyPage(Provider.Value)}.";

    public string DefaultModel => AiProviders.DefaultModel(Provider.Value);

    partial void OnIsEnabledChanged(bool value) => SaveChoice();

    partial void OnProviderChanged(Choice<AiProvider> value)
    {
        _loading = true;
        Model = _store.AiModel(value.Value);
        _loading = false;
        SaveChoice();
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(KeyHint));
        OnPropertyChanged(nameof(DefaultModel));
    }

    partial void OnModelChanged(string value) => SaveChoice();

    [RelayCommand]
    private void SaveKey()
    {
        _store.SaveAiKey(Provider.Value, Key);
        Key = string.Empty;
        Status = HasKey ? "Ключът е запазен." : "Ключът е изтрит.";
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(KeyHint));
    }

    [RelayCommand]
    private void UseDefaultModel() => Model = DefaultModel;

    private void SaveChoice()
    {
        if (!_loading)
        {
            _store.SaveAiReader(IsEnabled, Provider.Value, Model);
        }
    }
}
