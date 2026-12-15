using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Pages;
using FamilyFinance.Domain.Household;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>Holds the dialog currently shown as an overlay.</summary>
public sealed partial class DialogHost : ObservableObject, IDialogHost
{
    [ObservableProperty]
    private DialogViewModel? _current;

    public bool IsOpen => Current is not null;

    partial void OnCurrentChanged(DialogViewModel? value) => OnPropertyChanged(nameof(IsOpen));

    public void Show(DialogViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        dialog.Host = this;
        Current = dialog;
    }

    public void Close() => Current = null;
}

/// <summary>One page in the sidebar; <see cref="IsSelected"/> highlights the open one.</summary>
public sealed partial class NavItem(string title, MaterialIconKind icon, PageViewModel page) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public string Title { get; } = title;

    public MaterialIconKind Icon { get; } = icon;

    public PageViewModel Page { get; } = page;
}

/// <summary>A collapsible section of the sidebar (an accordion): a heading and its pages.</summary>
public sealed partial class NavGroup(string title, IReadOnlyList<NavItem> items, bool isExpanded, Action<NavGroup> changed) : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded = isExpanded;

    public string Title { get; } = title;

    public IReadOnlyList<NavItem> Items { get; } = items;

    partial void OnIsExpandedChanged(bool value) => changed(this);

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}

/// <param name="Hint">What choosing it shows, under the name in the drop-down.</param>
public sealed record OwnerFilterItem(string Name, MaterialIconKind Icon, OwnerFilter Filter, string Hint = "");

/// <summary>
/// Window shell: the "whose budget" switch at the top (every page shows the chosen person's or everyone's money, so
/// one is always chosen), sidebar navigation and the dialog overlay.
/// </summary>
public sealed partial class ShellViewModel : ViewModelBase
{
    private readonly IScopeRunner _scopes;
    private readonly ISidebarStore _sidebar;
    private readonly Func<Dialogs.SetupWizardViewModel> _newWizard;

    /// <summary>A start-up message (how a restore went) until the user closes it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string? _notice;

    public bool HasNotice => Notice is not null;

    /// <summary>FAMILYFINANCE_ENVIRONMENT names a test environment: a red banner and background.</summary>
    public bool IsTestEnvironment { get; } = AppPaths.TestEnvironment is not null;

    public string TestEnvironmentText { get; } = $"ТЕСТОВА СРЕДА „{AppPaths.TestEnvironment}“ — не са истинските ти данни";

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    /// <summary>
    /// What nobody caught, told on screen instead of closing the app: in the open dialog (its own error line, so what was
    /// typed stays) or, with no dialog, in the notice bar. A broken rule says what it is; anything else says where to
    /// look — the diary has the details.
    /// </summary>
    public void ShowUnexpected(Exception exception)
    {
        var message = exception is Domain.Common.DomainException rule
            ? rule.Message
            : "Нещо се обърка и последното действие не завърши. Подробностите са в Настройки → Дневник.";
        if (Dialogs.Current is { } dialog)
        {
            dialog.Error = message;
        }
        else
        {
            Notice = message;
        }
    }

    [ObservableProperty]
    private NavItem _selectedNav;

    [ObservableProperty]
    private OwnerFilterItem? _selectedOwner;

    public ShellViewModel(
        AppState state,
        DialogHost dialogs,
        IScopeRunner scopes,
        TransactionsPageViewModel transactions,
        StatisticsPageViewModel statistics,
        AccountsPageViewModel accounts,
        SinkingFundsPageViewModel sinkingFunds,
        ReceiptsPageViewModel receipts,
        PricesPageViewModel prices,
        ShoppingPageViewModel shopping,
        ShoppingListPageViewModel shoppingList,
        PayrollPageViewModel payroll,
        PensionPageViewModel pension,
        InsurancePageViewModel insurance,
        CalculatorsPageViewModel calculators,
        GoalsPageViewModel goals,
        DividendsPageViewModel dividends,
        PropertiesPageViewModel properties,
        TaxesPageViewModel taxes,
        CakePageViewModel cake,
        CategoriesPageViewModel categories,
        InvestmentsPageViewModel investments,
        ReportsPageViewModel reports,
        MonthlyReviewPageViewModel monthlyReview,
        SettingsPageViewModel settings,
        UpdatesViewModel updates,
        ISidebarStore sidebar,
        AppLog log,
        StartupNotice notice,
        Func<Dialogs.SetupWizardViewModel> newWizard)
    {
        _newWizard = newWizard;
        ArgumentNullException.ThrowIfNull(notice);
        _notice = notice.Message;
        ArgumentNullException.ThrowIfNull(sidebar);
        _sidebar = sidebar;
        _log = log;
        var collapsed = sidebar.CollapsedGroups.ToHashSet(StringComparer.Ordinal);
        NavGroup Group(string title, params NavItem[] items) => new(title, items, !collapsed.Contains(title), _ => SaveCollapsed());

        State = state;
        State.Announced += (_, message) => Notice = message;
        Dialogs = dialogs;
        Dialogs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DialogHost.Current))
            {
                _log.Mark(Dialogs.Current is { } open ? $"отворен прозорец {DialogName(open)}" : "затворен прозорец");
            }
        };
        Updates = updates;
        _scopes = scopes;
        Groups =
        [
            Group(
                "ПАРИ",
                new NavItem("Транзакции", MaterialIconKind.FormatListBulleted, transactions),
                new NavItem("Сметки", MaterialIconKind.Wallet, accounts),
                new NavItem("Статистика", MaterialIconKind.ChartDonut, statistics),
                new NavItem("Отчети", MaterialIconKind.TableLarge, reports),
                new NavItem("Данъци", MaterialIconKind.Bank, taxes),
                new NavItem("Месечен преглед", MaterialIconKind.CalendarCheck, monthlyReview),
                new NavItem("Заплата", MaterialIconKind.CashMultiple, payroll),
                new NavItem("Категории", MaterialIconKind.Shape, categories)),
            Group(
                "ПАЗАРУВАНЕ",
                new NavItem("Бележки", MaterialIconKind.ReceiptText, receipts),
                new NavItem("Цени", MaterialIconKind.TagMultiple, prices),
                new NavItem("Списък за пазар", MaterialIconKind.FormatListChecks, shoppingList),
                new NavItem("Пазаруване", MaterialIconKind.CartOutline, shopping)),
            Group(
                "СПЕСТЯВАНЕ И БЪДЕЩЕ",
                new NavItem("Цели", MaterialIconKind.FlagCheckered, goals),
                new NavItem("Купчинки", MaterialIconKind.PiggyBank, sinkingFunds),
                new NavItem("Инвестиции", MaterialIconKind.ChartLine, investments),
                new NavItem("Инвестиционна торта", MaterialIconKind.CakeVariant, cake),
                new NavItem("Дивиденти", MaterialIconKind.CashPlus, dividends),
                new NavItem("Имоти", MaterialIconKind.HomeCity, properties),
                new NavItem("Пенсия", MaterialIconKind.Island, pension),
                new NavItem("Застраховки", MaterialIconKind.ShieldAccount, insurance),
                new NavItem("Калкулатори", MaterialIconKind.Calculator, calculators)),
        ];
        SettingsNav = new NavItem("Настройки", MaterialIconKind.Cog, settings);
        Navigation = [.. Groups.SelectMany(g => g.Items), SettingsNav];
        BottomNav = [.. Navigation.Where(n => n.Page is TransactionsPageViewModel or AccountsPageViewModel or StatisticsPageViewModel or InvestmentsPageViewModel)];
        _selectedNav = Navigation[0];
        _selectedNav.IsSelected = true;
        foreach (var nav in Navigation)
        {
            nav.Page.IsOnScreen = nav == _selectedNav;
        }

        // Only now: the restored member filter announces a change, and before this every page would reload at start.
        if (sidebar.OwnerFilter is { } lastViewed)
        {
            State.Filter = lastViewed;
        }

        State.DataChanged += async (_, _) => await LoadOwnersAsync();
    }

    public AppState State { get; }

    public DialogHost Dialogs { get; }

    public UpdatesViewModel Updates { get; }

    /// <summary>Every page, in sidebar order, with Settings last (it sits next to the logo).</summary>
    public IReadOnlyList<NavItem> Navigation { get; }

    public IReadOnlyList<NavGroup> Groups { get; }

    public NavItem SettingsNav { get; }

    public ObservableCollection<OwnerFilterItem> Owners { get; } = [];

    /// <summary>Below this width (a phone, or a narrow window) the menu becomes a drawer and a bottom bar appears.</summary>
    public const double CompactWidth = 760;

    /// <summary>The width the shell is laid out in, reported by the view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompact), nameof(IsSidebarShown))]
    private double _width = double.PositiveInfinity;

    /// <summary>The menu slid in over the page on a narrow screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarShown))]
    private bool _isDrawerOpen;

    public bool IsCompact => Width < CompactWidth;

    public bool IsSidebarShown => !IsCompact || IsDrawerOpen;

    /// <summary>The pages used most, in the bottom bar on a phone; the rest are in the drawer.</summary>
    public IReadOnlyList<NavItem> BottomNav { get; private set; } = [];

    [RelayCommand]
    private void ToggleDrawer() => IsDrawerOpen = !IsDrawerOpen;

    [RelayCommand]
    private void CloseDrawer() => IsDrawerOpen = false;

    partial void OnWidthChanged(double value)
    {
        if (!IsCompact)
        {
            IsDrawerOpen = false;
        }
    }

    public PageViewModel CurrentPage => SelectedNav.Page;

    partial void OnSelectedNavChanging(NavItem value) => (SelectedNav.IsSelected, SelectedNav.Page.IsOnScreen) = (false, false);

    private readonly AppLog _log;

    partial void OnSelectedNavChanged(NavItem value)
    {
        (value.IsSelected, value.Page.IsOnScreen) = (true, true);
        if (Groups.FirstOrDefault(g => g.Items.Contains(value)) is { IsExpanded: false } group)
        {
            group.IsExpanded = true;
        }

        var opening = System.Diagnostics.Stopwatch.StartNew();
        _log.Mark($"страница „{value.Title}“");
        OnPropertyChanged(nameof(CurrentPage));
        _ = OpenAsync(value, opening);
    }

    /// <summary>The window's name in the code ("TransactionEditor"): says which, nothing of what is in it.</summary>
    private static string DialogName(DialogViewModel dialog) => dialog.GetType().Name.Replace("ViewModel", string.Empty, StringComparison.Ordinal);

    /// <summary>Loads the page and writes to the diary when it took long until it was on screen with its data.</summary>
    private async Task OpenAsync(NavItem item, System.Diagnostics.Stopwatch opening)
    {
        await item.Page.LoadAsync();
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background); // after layout and drawing
        if (opening.Elapsed > AppLog.SlowWork)
        {
            _log.Slow($"Страница „{item.Title}“ (до показване с данните)", opening.Elapsed);
        }
    }

    [RelayCommand]
    private void Navigate(NavItem item)
    {
        SelectedNav = item;
        IsDrawerOpen = false;
    }

    private void SaveCollapsed()
    {
        _sidebar.SaveCollapsedGroups(Groups.Where(g => !g.IsExpanded).Select(g => g.Title));
    }

    /// <summary>
/// A switch, not a list: clearing it (e.g. while the members reload) keeps the current choice. The choice is
/// remembered, so the app opens on the same budget; a member removed since falls back to everyone.
/// </summary>
    partial void OnSelectedOwnerChanged(OwnerFilterItem? value)
    {
        if (value is not null)
        {
            State.Filter = value.Filter;
            _sidebar.SaveOwnerFilter(value.Filter);
        }
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        await LoadOwnersAsync();
        await CurrentPage.LoadAsync();
        if (await IsEmptyAsync())
        {
            await OpenWizardAsync();
        }

        _ = Updates.CheckSilentlyAsync();
    }

    /// <summary>A new household: no members and no accounts yet.</summary>
    private Task<bool> IsEmptyAsync() => _scopes.RunAsync(async sp =>
    {
        var lookups = sp.GetRequiredService<ILookupQueries>();
        return (await lookups.MembersAsync(CancellationToken.None)).Count == 0 && (await lookups.AccountsAsync(CancellationToken.None)).Count == 0;
    });

    private async Task OpenWizardAsync()
    {
        var wizard = _newWizard();
        await wizard.InitializeAsync();
        wizard.Saved = message => Notice = message;
        Dialogs.Show(wizard);
    }

    private async Task LoadOwnersAsync()
    {
        var members = await _scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None));
        var selected = State.Filter;
        Owners.Clear();
        Owners.Add(new OwnerFilterItem("Всички", MaterialIconKind.HomeHeart, OwnerFilter.Everyone, "цялото домакинство"));
        Owners.Add(new OwnerFilterItem("Общо семейство", Visuals.MemberLook.Shared, OwnerFilter.Shared, "само общите сметки и разходи"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerFilterItem(m.Name, Visuals.MemberLook.Icon(m.Role), OwnerFilter.Of(m.Id), "само личните сметки и разходи"));
        }

        SelectedOwner = Owners.FirstOrDefault(o => o.Filter == selected) ?? Owners[0];
    }
}
