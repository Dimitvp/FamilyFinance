using System.Globalization;
using System.Net;
using FamilyFinance.Application.ShopPrices;

namespace FamilyFinance.Infrastructure.ShopPrices;

/// <summary>Where the KZP archives are fetched from and kept.</summary>
public sealed record KzpOptions(string CacheFolder, string BaseUrl = KzpShopPriceSource.DefaultBaseUrl, int DaysBack = 7);

/// <summary>
/// Downloads the daily archive "https://kolkostruva.bg/opendata_files/YYYY-MM-DD.zip", keeps the newest ones on disk
/// and parses each only once per settlement: the offers read are kept next to the archive (<see cref="ShopOfferCache"/>),
/// so a new start reads those instead of the whole archive. Today's archive appears during the day, so it falls back to
/// earlier days. The settlement is the household's choice (<see cref="ShopSettlement"/>).
/// </summary>
public sealed class KzpShopPriceSource(HttpClient http, KzpOptions options, TimeProvider time, ShopSettlement settlement)
    : IShopPriceSource, ISettlementFinder, IDisposable
{
    public const string DefaultBaseUrl = "https://kolkostruva.bg/opendata_files/";

    private const int ArchivesKept = 3;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ShopPriceSnapshot? _loaded;

    public async Task<ShopPriceSnapshot?> LatestAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
            if (_loaded is not null && _loaded.Settlement != settlement.Code)
            {
                _loaded = null;
            }

            if (!refresh && _loaded is not null)
            {
                return _loaded;
            }

            Directory.CreateDirectory(options.CacheFolder);
            for (var day = today; day > today.AddDays(-options.DaysBack); day = day.AddDays(-1))
            {
                if (_loaded?.Date == day)
                {
                    return _loaded;
                }

                var file = ArchivePath(day);
                if (File.Exists(file) || await TryDownloadAsync(day, file, cancellationToken).ConfigureAwait(false))
                {
                    return _loaded = await LoadAsync(file, day).ConfigureAwait(false);
                }
            }

            return _loaded ?? await NewestCachedAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ShopPriceSnapshot> ImportAsync(string zipPath, CancellationToken cancellationToken)
    {
        var day = DateFromName(zipPath) ?? DateOnly.FromDateTime(File.GetLastWriteTime(zipPath));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(options.CacheFolder);
            var file = ArchivePath(day);
            File.Copy(zipPath, file, overwrite: true);
            var snapshot = await LoadAsync(file, day).ConfigureAwait(false);
            if (_loaded is null || _loaded.Date <= day)
            {
                _loaded = snapshot;
            }

            Prune();
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Searches the newest archive (downloading one when none is kept yet) for shops whose address names the place.</summary>
    public async Task<IReadOnlyList<SettlementMatch>> FindAsync(string name, CancellationToken cancellationToken)
    {
        if (!Archives().Any())
        {
            await LatestAsync(refresh: false, cancellationToken).ConfigureAwait(false);
        }

        if (Archives().FirstOrDefault() is not { File: { } file })
        {
            return [];
        }

        return await Task.Run(() =>
        {
            using var zip = File.OpenRead(file);
            return (IReadOnlyList<SettlementMatch>)[.. KzpOpenData.FindSettlements(zip, name).Select(m => new SettlementMatch(m.Code, m.Stores, m.Example))];
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _gate.Dispose();
        http.Dispose();
    }

    /// <summary>"…/1c012525-2026-11-26.zip" → 26.11.2026.</summary>
    public static DateOnly? DateFromName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length >= 10
            && DateOnly.TryParseExact(name[^10..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
    }

    private async Task<bool> TryDownloadAsync(DateOnly day, string file, CancellationToken cancellationToken)
    {
        var url = new Uri(new Uri(options.BaseUrl), day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip");
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
            {
                return false;
            }

            var partial = file + ".part";
            await using (var target = File.Create(partial))
            {
                await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            File.Move(partial, file, overwrite: true);
            Prune();
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>Parsing a day's ~60 chain files takes a few seconds, so it runs off the caller's thread — and only once per day and settlement.</summary>
    private Task<ShopPriceSnapshot> LoadAsync(string file, DateOnly day) => Task.Run(() =>
    {
        var code = settlement.Code;
        var cache = ShopOfferCache.PathFor(file, code);
        var offers = ShopOfferCache.TryRead(cache, file) ?? ReadArchiveAndKeep(file, code, cache);
        return new ShopPriceSnapshot(day, code, offers);
    });

    private static IReadOnlyList<ShopOffer> ReadArchiveAndKeep(string file, string code, string cache)
    {
        IReadOnlyList<ShopOffer> offers;
        using (var zip = File.OpenRead(file))
        {
            offers = KzpOpenData.ReadArchive(zip, code);
        }

        try
        {
            ShopOfferCache.Write(cache, offers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not kept (a full or read-only disk): the next start reads the archive again, nothing else changes.
        }

        return offers;
    }

    private async Task<ShopPriceSnapshot?> NewestCachedAsync()
    {
        foreach (var (file, day) in Archives())
        {
            return await LoadAsync(file, day).ConfigureAwait(false);
        }

        return null;
    }

    private void Prune()
    {
        foreach (var (file, _) in Archives().Skip(ArchivesKept))
        {
            File.Delete(file);
        }

        // The kept offers go with their archive.
        var kept = Archives().Select(a => Path.GetFileNameWithoutExtension(a.File) + ".").ToList();
        foreach (var cache in Directory.EnumerateFiles(options.CacheFolder, "*.offers")
                     .Where(c => !kept.Exists(prefix => Path.GetFileName(c).StartsWith(prefix, StringComparison.Ordinal))))
        {
            File.Delete(cache);
        }
    }

    private IEnumerable<(string File, DateOnly Day)> Archives() =>
        Directory.EnumerateFiles(options.CacheFolder, "*.zip")
            .Select(f => (File: f, Day: DateFromName(f)))
            .Where(x => x.Day is not null)
            .Select(x => (x.File, x.Day!.Value))
            .OrderByDescending(x => x.Item2);

    private string ArchivePath(DateOnly day) =>
        Path.Combine(options.CacheFolder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip");
}
