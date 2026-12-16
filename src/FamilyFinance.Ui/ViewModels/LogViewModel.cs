using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>Settings → Дневник: the newest lines of the diary, to read or copy and send.</summary>
public sealed partial class LogViewModel : ViewModelBase
{
    private const int Lines = 150;
    private readonly AppLog _log;
    private readonly ITextClipboard _clipboard;

    public LogViewModel(AppLog log, ITextClipboard clipboard, IUiThread screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        (_log, _clipboard) = (log, clipboard);
        log.Written += (_, _) => screen.Post(() =>
        {
            if (IsOpen)
            {
                Refresh();
            }
        });
    }

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private string? _status;

    /// <summary>Read only while shown, so the diary costs nothing otherwise.</summary>
    [ObservableProperty]
    private bool _isOpen;

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            Refresh();
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        var all = _log.Read().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Text = all.Length == 0 ? "Празно — няма грешки и бавни места." : string.Join(Environment.NewLine, all.TakeLast(Lines));
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        await _clipboard.CopyAsync(_log.Read());
        Status = "Копирано. Постави го в съобщение.";
    }

    [RelayCommand]
    private void Clear()
    {
        _log.Clear();
        Refresh();
        Status = "Дневникът е изчистен.";
    }
}
