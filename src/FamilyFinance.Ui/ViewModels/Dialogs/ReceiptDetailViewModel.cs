using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Pages;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>One receipt: lines as printed and the product each is counted as (editable), and the payments it is linked to.</summary>
public sealed partial class ReceiptDetailViewModel(
    IScopeRunner scopes, AppState state, IAttachmentStore attachments, IFileLauncher launcher, Func<ReceiptEditorViewModel> newEditor) : DialogViewModel
{
    private Guid _id;
    private ReceiptLinkProblem? _fix;
    private string _title = "Бележка";

    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _totals = string.Empty;
    [ObservableProperty] private bool _isBalanced;
    [ObservableProperty] private string _payments = string.Empty;
    [ObservableProperty] private string _photo = string.Empty;
    [ObservableProperty] private bool _hasPhoto;
    [ObservableProperty] private string _linkProblems = string.Empty;
    [ObservableProperty] private string _linkFix = string.Empty;
    [ObservableProperty] private bool _hasLinkFix;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMarkPaymentsChecked), nameof(IsMarkedChecked))]
    private bool _hasLinkProblems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMarkPaymentsChecked), nameof(IsMarkedChecked))]
    private bool _paymentsChecked;
    private string? _photoPath;

    public override string Title => _title;

    public override double Width => 980;

    public ObservableCollection<ReceiptLineRow> Lines { get; } = [];

    /// <summary>The payments don't match and the user has not yet said they are right.</summary>
    public bool CanMarkPaymentsChecked => HasLinkProblems && !PaymentsChecked;

    /// <summary>The payments don't match, but the user said they are right: it can be taken back.</summary>
    public bool IsMarkedChecked => HasLinkProblems && PaymentsChecked;

    /// <param name="id">The receipt.</param>
    /// <param name="markedLine">A line to point out, when the receipt is opened from one purchase (Цени).</param>
    public async Task InitializeAsync(Guid id, Guid? markedLine = null)
    {
        _id = id;
        var d = await scopes.RunAsync(sp => sp.GetRequiredService<IReceiptQueries>().GetAsync(id, CancellationToken.None))
            ?? throw new NotFoundException("Receipt", id);
        _title = d.Merchant;
        OnPropertyChanged(nameof(Title));
        Subtitle = string.Join(" · ", new[] { d.Store != d.Merchant ? d.Store : null, d.LegalName, d.IssuedAt.ToString("dd.MM.yyyy HH:mm", Formats.Bulgarian) }.Where(x => !string.IsNullOrEmpty(x)));
        IsBalanced = Math.Abs(d.LinesTotal - d.Total) <= 0.01m;
        Totals = $"Обща сума {Formats.Money(d.Total, d.Currency)}" + (d.Lines.Count == 0 ? " · без артикули"
            : IsBalanced ? " · артикулите съвпадат ✓" : $" · артикулите дават {Formats.Money(d.LinesTotal, d.Currency)}");
        Payments = d.Payments.Count == 0 ? "Не е свързана с транзакция."
            : "Платено: " + string.Join("; ", d.Payments.Select(p => $"{p.OccurredAt:dd.MM HH:mm} {p.Account} {Formats.Money(p.Amount, p.Currency)}" + (string.IsNullOrWhiteSpace(p.Note) ? string.Empty : $" „{p.Note}“")));
        var problems = await scopes.RunAsync(sp => sp.GetRequiredService<IReceiptLinkAudit>().ProblemsAsync(id, CancellationToken.None));
        LinkProblems = ReceiptProblemText.Describe(problems);
        HasLinkProblems = problems.Count > 0;
        _fix = problems.FirstOrDefault(ReceiptLinkCheck.IsLikelyWrong);
        HasLinkFix = _fix is not null;
        LinkFix = _fix switch
        {
            BetterPaymentExists b => $"Смени с {ReceiptProblemText.Payment(b.Better)}",
            PaymentsSwapped w => $"Размени плащанията с „{w.Theirs.ReceiptStore}“ от {w.Theirs.ReceiptIssuedAt.ToString("dd.MM", Formats.Bulgarian)}",
            _ => string.Empty,
        };
        PaymentsChecked = d.PaymentsChecked;
        ShowPhoto(d.Images);
        if (!HasPhoto && d.Images.Count > 0)
        {
            _ = BringPhotosAsync(d.Images);
        }

        Lines.Clear();
        foreach (var l in d.Lines)
        {
            Lines.Add(new ReceiptLineRow(l, d.Currency) { IsMarked = l.Id == markedLine });
        }
    }

    private void ShowPhoto(IReadOnlyList<string> images, string? missing = null)
    {
        _photoPath = images.Select(attachments.PathOf).FirstOrDefault(p => p is not null);
        HasPhoto = _photoPath is not null;
        Photo = images.Count == 0 ? string.Empty
            : HasPhoto ? (images.Count > 1 ? $"{images.Count} снимки" : string.Empty)
            : missing ?? "Снимката е на друго устройство.";
    }

    /// <summary>The photo from the family's sync server, when another device has it.</summary>
    private async Task BringPhotosAsync(IReadOnlyList<string> images)
    {
        if (!await scopes.RunAsync(sp => Task.FromResult(sp.GetRequiredService<Application.Attachments.IAttachmentCopies>().IsAvailable)))
        {
            ShowPhoto(images, "Снимката е на друго устройство - включи синхронизацията (Настройки), за да дойде тук.");
            return;
        }

        Photo = "Снимката се изтегля от другото устройство…";
        try
        {
            await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<Application.Attachments.IAttachmentCopies>().FetchAsync(images.ToList(), CancellationToken.None));
            ShowPhoto(images, "Снимката още не е качена от устройството, където е. Ако бележката е внесена от Money Manager, внеси снимките от Настройки на компютъра, където са.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or Application.Sync.SyncServerException)
        {
            ShowPhoto(images, "Не успях да изтегля снимката - провери връзката и отвори бележката пак.");
        }
    }

    [RelayCommand]
    private void OpenPhoto()
    {
        if (_photoPath is not null)
        {
            launcher.Open(_photoPath);
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var changed = Lines.Where(l => l.IsChanged).ToDictionary(l => l.Id, l => l.Product);
        if (changed.Count > 0)
        {
            try
            {
                await scopes.RunAsync(async sp =>
                {
                    await sp.GetRequiredService<ReceiptService>().RenameProductsAsync(_id, changed, CancellationToken.None);
                    return true;
                });
            }
            catch (Exception ex) when (ex is DomainException or NotFoundException)
            {
                Error = ex.Message;
                return;
            }

            state.NotifyDataChanged();
        }

        Host?.Close();
    }

    /// <summary>„Наред е“: the payments are right as they are (a shared bill, a time typed in later), so the receipt is no longer flagged.</summary>
    [RelayCommand]
    private Task MarkPaymentsCheckedAsync() => SetPaymentsCheckedAsync(true);

    /// <summary>Takes „Наред е“ back: the receipt is flagged again under „Съмнителни“.</summary>
    [RelayCommand]
    private Task UnmarkPaymentsCheckedAsync() => SetPaymentsCheckedAsync(false);

    private async Task SetPaymentsCheckedAsync(bool isChecked)
    {
        try
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<ReceiptService>().MarkPaymentsCheckedAsync(_id, isChecked, CancellationToken.None);
                return true;
            });
        }
        catch (NotFoundException ex)
        {
            Error = ex.Message;
            return;
        }

        PaymentsChecked = isChecked;
        state.NotifyDataChanged();
    }

    /// <summary>
    /// Moves the receipt to the likelier free payment, or swaps the payments with the other receipt, as the check found.
    /// Only on this click: the check itself never changes a link.
    /// </summary>
    [RelayCommand]
    private async Task FixPaymentsAsync()
    {
        if (_fix is null)
        {
            return;
        }

        try
        {
            await scopes.RunAsync(async sp =>
            {
                var receipts = sp.GetRequiredService<ReceiptService>();
                await (_fix switch
                {
                    BetterPaymentExists b => receipts.ReplacePaymentAsync(_id, b.Linked.Id, b.Better.Id, CancellationToken.None),
                    PaymentsSwapped w => receipts.SwapPaymentsAsync(_id, w.Mine.Id, w.Theirs.ReceiptId, w.Theirs.Payment.Id, CancellationToken.None),
                    _ => Task.CompletedTask,
                });
                return true;
            });
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
            return;
        }

        state.NotifyDataChanged();
        await InitializeAsync(_id);
    }

    /// <summary>Opens the receipt in the editor: store, date, every line and the payment can be corrected there.</summary>
    [RelayCommand]
    private async Task EditAsync()
    {
        var editor = newEditor();
        await editor.InitializeForEditAsync(_id);
        Host?.Show(editor);
    }

    /// <summary>The first tap on Изтрий only asks.</summary>
    public DeleteConfirmation DeleteGuard { get; } = new();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (DeleteGuard.AskFirst())
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<ReceiptService>().DeleteAsync(_id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }
}

public sealed partial class ReceiptLineRow : ObservableObject
{
    private readonly string _original;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    private string _product;

    public ReceiptLineRow(ReceiptLineView l, string currency)
    {
        ArgumentNullException.ThrowIfNull(l);
        Id = l.Id;
        Position = l.Position.ToString(Formats.Bulgarian);
        RawName = l.RawName;
        _original = _product = l.ProductName ?? string.Empty;
        Quantity = $"{l.Quantity.ToString("0.###", Formats.Bulgarian)} {Formats.UnitLabel(l.Unit)}";
        UnitPrice = Formats.Money(l.UnitPrice, currency);
        Total = Formats.Money(l.Total, currency);
        IsDiscounted = l.Total < decimal.Round(l.UnitPrice * l.Quantity, 2) - 0.01m;
    }

    public Guid Id { get; }

    public string Position { get; }

    public string RawName { get; }

    public string Quantity { get; }

    public string UnitPrice { get; }

    public string Total { get; }

    public bool IsDiscounted { get; }

    /// <summary>The purchase the receipt was opened from.</summary>
    public bool IsMarked { get; init; }

    public bool IsChanged => !string.Equals(Product.Trim(), _original, StringComparison.Ordinal) && Product.Trim().Length > 0;
}
