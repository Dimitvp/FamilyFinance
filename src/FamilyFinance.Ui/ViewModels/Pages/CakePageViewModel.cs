using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Investments;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Pages;

public sealed record LayerOption(CakeLayer? Layer, string Name)
{
    public override string ToString() => Name;
}

/// <summary>„Инвестиционна торта“: the invested wealth by Стойне's layers, against the shares aimed for.</summary>
public sealed partial class CakePageViewModel(AppState state, IScopeRunner scopes) : PageViewModel(state)
{
    public static readonly IReadOnlyList<LayerOption> LayerOptions =
    [
        new(null, "по вида (автоматично)"),
        new(CakeLayer.BroadIndex, Names(CakeLayer.BroadIndex)),
        new(CakeLayer.Glaze, Names(CakeLayer.Glaze)),
        new(CakeLayer.Cherry, Names(CakeLayer.Cherry)),
        new(CakeLayer.Gold, Names(CakeLayer.Gold)),
    ];

    [ObservableProperty]
    private bool _hasCake;

    [ObservableProperty]
    private string _total = string.Empty;

    [ObservableProperty]
    private string? _warning;

    [ObservableProperty]
    private string _realEstate = "0";

    [ObservableProperty]
    private string _gold = "0";

    [ObservableProperty]
    private string _broadIndex = "0";

    [ObservableProperty]
    private string _glaze = "0";

    [ObservableProperty]
    private string _cherry = "0";

    [ObservableProperty]
    private string _maxCherry = CakeTargets.DefaultMaxCherry.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty]
    private string? _targetsMessage;

    [ObservableProperty]
    private bool _hasTargets;

    public override string Title => "Инвестиционна торта";

    public ObservableCollection<SliceRow> Slices { get; } = [];

    public static string Names(CakeLayer layer) => layer switch
    {
        CakeLayer.RealEstate => "Блат 1 — инвестиционни имоти",
        CakeLayer.Gold => "Блат 2 — инвестиционно злато",
        CakeLayer.BroadIndex => "Блат 3 — широки индексни ETF",
        CakeLayer.Glaze => "Глазура — тематични ETF",
        _ => "Черешки — акции, крипто",
    };

    public override async Task LoadAsync()
    {
        var filter = State.Filter;
        var cake = await scopes.RunInBackgroundAsync(sp => sp.GetRequiredService<CakeService>().GetAsync(filter, CancellationToken.None));
        HasCake = cake.Total > 0m;
        Total = Formats.Money(cake.Total);
        Slices.Clear();
        foreach (var slice in cake.Slices)
        {
            Slices.Add(new SliceRow(slice, PlaceAsync));
        }

        var warnings = new List<string>();
        if (cake.HeavyCherries.Count > 0)
        {
            var max = cake.Targets?.MaxCherryPosition ?? CakeTargets.DefaultMaxCherry;
            warnings.Add($"Над {max.ToString("0.#", Formats.Bulgarian)} % в една черешка: " + string.Join(", ", cake.HeavyCherries.Select(c => $"{c.Name} ({c.Percent.ToString("0.#", Formats.Bulgarian)} %)"))
                + ". Стойне държи всяка отделна позиция до 5 %.");
        }

        if (cake.WithoutRate.Count > 0)
        {
            warnings.Add($"Няма курс за {string.Join(", ", cake.WithoutRate)} — тези позиции не са в тортата.");
        }

        Warning = warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
        HasTargets = cake.Targets is not null;
        if (cake.Targets is { } t)
        {
            (RealEstate, Gold, BroadIndex, Glaze, Cherry, MaxCherry) = (Text(t.RealEstate), Text(t.Gold), Text(t.BroadIndex), Text(t.Glaze), Text(t.Cherry), Text(t.MaxCherryPosition));
        }
    }

    [RelayCommand]
    private async Task SaveTargetsAsync()
    {
        decimal[] parsed = [.. new[] { RealEstate, Gold, BroadIndex, Glaze, Cherry, MaxCherry }.Select(v => Numbers.Parse(v) ?? -1m)];
        try
        {
            var targets = CakeTargets.Checked(new CakeTargets(parsed[0], parsed[1], parsed[2], parsed[3], parsed[4], parsed[5]));
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<CakeService>().AimAsync(targets, CancellationToken.None);
                return true;
            });
            TargetsMessage = "Целевите дялове са запазени.";
            await LoadAsync();
        }
        catch (DomainException ex)
        {
            TargetsMessage = ex.Message;
        }
    }

    private async Task PlaceAsync(Guid instrumentId, CakeLayer? layer)
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<CakeService>().PlaceAsync(instrumentId, layer, CancellationToken.None);
            return true;
        });
        await LoadAsync();
    }

    private static string Text(decimal value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class SliceRow
{
    public SliceRow(CakeSlice slice, Func<Guid, CakeLayer?, Task> place)
    {
        ArgumentNullException.ThrowIfNull(slice);
        Name = CakePageViewModel.Names(slice.Layer);
        Value = Formats.Money(slice.Value);
        Percent = slice.Percent.ToString("0.#", Formats.Bulgarian) + " %";
        Bar = (double)slice.Percent;
        Target = slice.Target is { } target ? $"цел {target.ToString("0.#", Formats.Bulgarian)} %" : string.Empty;
        Off = slice.Off is { } off && Math.Abs(off) >= 1m
            ? (off > 0m ? $"+{off.ToString("0.#", Formats.Bulgarian)} п.п. над целта" : $"{off.ToString("0.#", Formats.Bulgarian)} п.п. под целта")
            : slice.Off is null ? string.Empty : "в целта";
        IsOver = slice.Off is > 0m;
        Pieces = [.. slice.Pieces.Select(p => new PieceRow(p, slice.Layer, place))];
    }

    public string Name { get; }

    public string Value { get; }

    public string Percent { get; }

    public double Bar { get; }

    public string Target { get; }

    public string Off { get; }

    public bool IsOver { get; }

    public IReadOnlyList<PieceRow> Pieces { get; }
}

public sealed partial class PieceRow : ObservableObject
{
    private readonly Func<Guid, CakeLayer?, Task> _place;
    private readonly Guid? _instrumentId;
    private bool _ready;

    [ObservableProperty]
    private LayerOption? _layer;

    public PieceRow(CakePiece piece, CakeLayer layer, Func<Guid, CakeLayer?, Task> place)
    {
        ArgumentNullException.ThrowIfNull(piece);
        _place = place;
        _instrumentId = piece.InstrumentId;
        Name = piece.Name;
        Detail = piece.Detail;
        Value = $"{Formats.Money(piece.Value)} · {piece.Percent.ToString("0.#", Formats.Bulgarian)} %";
        _layer = piece.IsLayerChosen ? CakePageViewModel.LayerOptions.FirstOrDefault(o => o.Layer == layer) : CakePageViewModel.LayerOptions[0];
        _ready = true;
    }

    public string Name { get; }

    public string Detail { get; }

    public string Value { get; }

    public bool CanMove => _instrumentId is not null;

    public IReadOnlyList<LayerOption> Options { get; } = CakePageViewModel.LayerOptions;

    partial void OnLayerChanged(LayerOption? value)
    {
        if (_ready && _instrumentId is { } id && value is not null)
        {
            _ = _place(id, value.Layer);
        }
    }
}
