using System.Text.Json;
using FamilyFinance.Application.Brochures;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>Where the brochures read are kept on this device.</summary>
public sealed record BrochureOptions(string CacheFolder);

/// <summary>
/// The brochures read, in one JSON file in the cache folder: a week's three chains are about 1,500 offers, a few hundred KB.
/// They are only a cache: losing the file means the brochures are read again.
/// </summary>
internal sealed class JsonBrochureReadings(BrochureOptions options) : IBrochureReadings, IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Raised whenever the reading changes (2: Lidl points prices left out; 3: small prices with their own struck price; 4: product texts held together by labels; 5: Fantastico points texts left out), so that brochures read the old way are read again.
    /// </summary>
    private const int Version = 5;

    private string File => Path.Combine(options.CacheFolder, $"readings.v{Version}.json");

    public async Task<IReadOnlyList<BrochureReading>> ListAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SaveAsync(BrochureReading reading, CancellationToken cancellationToken) =>
        ChangeAsync(all => [.. all.Where(r => !Same(r.Brochure, reading.Brochure)), reading], cancellationToken);

    public Task RemoveEndedBeforeAsync(DateOnly day, CancellationToken cancellationToken) =>
        ChangeAsync(all => [.. all.Where(r => r.Brochure.ValidTo >= day)], cancellationToken);

    public void Dispose() => _gate.Dispose();

    private async Task ChangeAsync(Func<IReadOnlyList<BrochureReading>, List<BrochureReading>> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = await LoadAsync(cancellationToken).ConfigureAwait(false);
            var changed = change(all);
            if (changed.Count == all.Count && changed.SequenceEqual(all))
            {
                return;
            }

            Directory.CreateDirectory(options.CacheFolder);
            var partial = File + ".part";
            var stream = System.IO.File.Create(partial);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, changed, Json, cancellationToken).ConfigureAwait(false);
            }

            System.IO.File.Move(partial, File, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<BrochureReading>> LoadAsync(CancellationToken cancellationToken)
    {
        if (!System.IO.File.Exists(File))
        {
            return [];
        }

        try
        {
            var stream = System.IO.File.OpenRead(File);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<List<BrochureReading>>(stream, Json, cancellationToken).ConfigureAwait(false) ?? [];
            }
        }
        catch (JsonException)
        {
            return []; // a damaged cache: the brochures are read again
        }
    }

    private static bool Same(Brochure a, Brochure b) => a.Chain == b.Chain && a.Id == b.Id && a.ValidFrom == b.ValidFrom;
}
