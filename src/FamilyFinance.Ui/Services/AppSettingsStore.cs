using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FamilyFinance.Ui.Services;

/// <summary>Per-machine settings kept next to the database (never in the repo).</summary>
public interface IAppSettingsStore
{
    /// <summary>GitHub token with read access to the releases, needed while the repository is private.</summary>
    string? GitHubToken { get; }

    void SaveGitHubToken(string? token);

    /// <summary>Twelve Data API key for crypto prices (BTC/EUR); free at twelvedata.com.</summary>
    string? TwelveDataApiKey { get; }

    void SaveTwelveDataApiKey(string? key);
}

/// <summary>Which chains and stores the shopping page compares (per machine, like the other settings).</summary>
public interface IShopFilterStore
{
    Application.ShopPrices.ShopFilter ShopFilter { get; }

    void SaveShopFilter(Application.ShopPrices.ShopFilter filter);
}

/// <summary>Which chains' brochures are read on this device, and which of their lists are shown closed.</summary>
public interface IBrochureChainsStore
{
    /// <summary>The chains left out; none at first.</summary>
    IReadOnlySet<Application.Brochures.BrochureChain> ExcludedBrochureChains { get; }

    void SaveBrochureChainIncluded(Application.Brochures.BrochureChain chain, bool included);

    IReadOnlySet<Application.Brochures.BrochureChain> ClosedBrochureChains { get; }

    void SaveBrochureChainClosed(Application.Brochures.BrochureChain chain, bool closed);
}

/// <summary>Which sidebar groups are collapsed (per machine), so the menu opens the way it was left.</summary>
public interface ISidebarStore
{
    IReadOnlyCollection<string> CollapsedGroups { get; }

    void SaveCollapsedGroups(IEnumerable<string> titles);

    /// <summary>Whose budget was being viewed when the app was last used (null the first time).</summary>
    Application.Queries.OwnerFilter? OwnerFilter { get; }

    void SaveOwnerFilter(Application.Queries.OwnerFilter filter);
}

/// <summary>How the shopping list is ordered within its groups on this device.</summary>
public interface IShoppingListViewStore
{
    /// <summary>Alphabetically; otherwise in the order things were added.</summary>
    bool ShoppingByName { get; }

    void SaveShoppingByName(bool byName);

    /// <summary>The groups of the shopping list shown closed on this device (by group id, or "other").</summary>
    IReadOnlySet<string> ShoppingClosedGroups { get; }

    void SaveShoppingGroupClosed(string group, bool closed);
}

/// <summary>How the app looks: dark (the default), light, or as the operating system is set.</summary>
public enum AppTheme
{
    Dark,
    Light,
    System,
}

public interface IThemeStore
{
    AppTheme Theme { get; }

    void SaveTheme(AppTheme theme);
}

/// <summary>
/// settings.json in the data folder. On Windows the token is encrypted with DPAPI for the current Windows user,
/// so a copied settings file is useless elsewhere.
/// </summary>
internal sealed class JsonAppSettingsStore : IAppSettingsStore, IShopFilterStore, IBrochureChainsStore, ISidebarStore, IThemeStore, IShoppingListViewStore, Application.Receipts.Reading.IAiReaderSettingsStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FamilyFinance.Settings");
    private readonly string _file = Path.Combine(AppPaths.DataFolder, "settings.json");

    public string? GitHubToken => Unprotect(Load().GitHubToken);

    public string? TwelveDataApiKey => Unprotect(Load().TwelveDataApiKey);

    public void SaveGitHubToken(string? token) => Save(Load() with { GitHubToken = ProtectOrNull(token) });

    public void SaveTwelveDataApiKey(string? key) => Save(Load() with { TwelveDataApiKey = ProtectOrNull(key) });

    public Application.ShopPrices.ShopFilter ShopFilter => Load() is { ShopExcludedChains: { } chains } s
        ? new(chains, s.ShopStoreWords ?? [])
        : Application.ShopPrices.ShopFilter.Default;

    public void SaveShopFilter(Application.ShopPrices.ShopFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Save(Load() with { ShopExcludedChains = [.. filter.ExcludedChains.Order(StringComparer.CurrentCulture)], ShopStoreWords = [.. filter.StoreWords] });
    }

    public Application.Receipts.Reading.AiReaderSettings AiReader
    {
        get
        {
            var s = Load();
            var provider = s.AiProvider ?? Application.Receipts.Reading.AiProvider.Anthropic;
            return new(s.AiEnabled, provider, AiModel(provider), Unprotect(s.AiKeys?.GetValueOrDefault(provider.ToString())));
        }
    }

    public bool HasAiKey(Application.Receipts.Reading.AiProvider provider) =>
        Load().AiKeys?.ContainsKey(provider.ToString()) == true;

    public string AiModel(Application.Receipts.Reading.AiProvider provider) =>
        Load().AiModels?.GetValueOrDefault(provider.ToString()) is { Length: > 0 } model
            ? model
            : Application.Receipts.Reading.AiProviders.DefaultModel(provider);

    public void SaveAiReader(bool enabled, Application.Receipts.Reading.AiProvider provider, string model)
    {
        var s = Load();
        var models = new Dictionary<string, string>(s.AiModels ?? []);
        if (string.IsNullOrWhiteSpace(model) || model.Trim() == Application.Receipts.Reading.AiProviders.DefaultModel(provider))
        {
            models.Remove(provider.ToString());
        }
        else
        {
            models[provider.ToString()] = model.Trim();
        }

        Save(s with { AiEnabled = enabled, AiProvider = provider, AiModels = models });
    }

    public void SaveAiKey(Application.Receipts.Reading.AiProvider provider, string? key)
    {
        var s = Load();
        var keys = new Dictionary<string, string>(s.AiKeys ?? []);
        if (ProtectOrNull(key) is { } stored)
        {
            keys[provider.ToString()] = stored;
        }
        else
        {
            keys.Remove(provider.ToString());
        }

        Save(s with { AiKeys = keys });
    }

    public IReadOnlyCollection<string> CollapsedGroups => Load().CollapsedGroups ?? [];

    public void SaveCollapsedGroups(IEnumerable<string> titles) => Save(Load() with { CollapsedGroups = [.. titles] });

    public Application.Queries.OwnerFilter? OwnerFilter =>
        Load() is { OwnerFilterKind: { } kind } s ? new(kind, s.OwnerFilterMemberId) : null;

    public AppTheme Theme => Load().Theme ?? AppTheme.Dark;

    public void SaveTheme(AppTheme theme) => Save(Load() with { Theme = theme });

    public bool ShoppingByName => Load().ShoppingByName;

    public void SaveShoppingByName(bool byName) => Save(Load() with { ShoppingByName = byName });

    public IReadOnlySet<string> ShoppingClosedGroups => (Load().ShoppingClosedGroups ?? []).ToHashSet(StringComparer.Ordinal);

    public void SaveShoppingGroupClosed(string group, bool closed)
    {
        var settings = Load();
        var keys = new HashSet<string>(settings.ShoppingClosedGroups ?? [], StringComparer.Ordinal);
        if (closed ? keys.Add(group) : keys.Remove(group))
        {
            Save(settings with { ShoppingClosedGroups = [.. keys.Order(StringComparer.Ordinal)] });
        }
    }

    public IReadOnlySet<Application.Brochures.BrochureChain> ExcludedBrochureChains => (Load().BrochureExcludedChains ?? []).ToHashSet();

    public void SaveBrochureChainIncluded(Application.Brochures.BrochureChain chain, bool included)
    {
        var settings = Load();
        Save(settings with { BrochureExcludedChains = Toggled(settings.BrochureExcludedChains, chain, !included) });
    }

    public IReadOnlySet<Application.Brochures.BrochureChain> ClosedBrochureChains => (Load().BrochureClosedChains ?? []).ToHashSet();

    public void SaveBrochureChainClosed(Application.Brochures.BrochureChain chain, bool closed)
    {
        var settings = Load();
        Save(settings with { BrochureClosedChains = Toggled(settings.BrochureClosedChains, chain, closed) });
    }

    /// <summary>The chains with <paramref name="chain"/> in them or not.</summary>
    private static List<Application.Brochures.BrochureChain> Toggled(List<Application.Brochures.BrochureChain>? chains, Application.Brochures.BrochureChain chain, bool listed) =>
        [.. (chains ?? []).Where(c => c != chain).Concat(listed ? [chain] : []).Order()];

    public void SaveOwnerFilter(Application.Queries.OwnerFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Save(Load() with { OwnerFilterKind = filter.Kind, OwnerFilterMemberId = filter.MemberId });
    }

    private static string? ProtectOrNull(string? secret) => string.IsNullOrWhiteSpace(secret) ? null : Protect(secret.Trim());

    private void Save(Settings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(settings));
    }

    private Settings Load()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file)) ?? new Settings() : new Settings();
        }
        catch (JsonException)
        {
            return new Settings();
        }
    }

    private static string Protect(string value) => OperatingSystem.IsWindows()
        ? "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser))
        : value;

    private static string? Unprotect(string? stored)
    {
        if (stored is null || !stored.StartsWith("dpapi:", StringComparison.Ordinal))
        {
            return stored;
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[6..]), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>ShopExcludedChains is null until the user changes the filter, so the defaults apply.</summary>
    private sealed record Settings(
        string? GitHubToken = null,
        string? TwelveDataApiKey = null,
        List<string>? ShopExcludedChains = null,
        List<string>? ShopStoreWords = null,
        List<string>? CollapsedGroups = null,
        bool AiEnabled = false,
        Application.Receipts.Reading.AiProvider? AiProvider = null,
        Dictionary<string, string>? AiModels = null,
        Dictionary<string, string>? AiKeys = null,
        Application.Queries.OwnerFilterKind? OwnerFilterKind = null,
        Guid? OwnerFilterMemberId = null,
        AppTheme? Theme = null,
        bool ShoppingByName = false,
        List<string>? ShoppingClosedGroups = null,
        List<Application.Brochures.BrochureChain>? BrochureExcludedChains = null,
        List<Application.Brochures.BrochureChain>? BrochureClosedChains = null);
}
