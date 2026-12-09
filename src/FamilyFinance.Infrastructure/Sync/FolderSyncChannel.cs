using System.Text.Json;
using FamilyFinance.Application.Sync;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Exchange through a shared folder: each device appends its own changes to its own file
/// (<c>&lt;device&gt;.jsonl</c>, one change per line) and reads everyone else's. No file is written by two devices,
/// so a sync tool (or a USB stick) cannot produce a conflict. For testing the sync without a server — the files
/// are not encrypted yet.
/// </summary>
public sealed class FolderSyncChannel(string folder) : ISyncChannel
{
    private const string Extension = ".jsonl";

    public async Task PublishAsync(string device, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(device);
        ArgumentNullException.ThrowIfNull(events);
        Directory.CreateDirectory(folder);
        var lines = events.Select(e => JsonSerializer.Serialize(new Line(e.Table, e.RowKey, e.Column, e.Value, e.Clock.ToString())));
        await File.AppendAllLinesAsync(Path.Combine(folder, device + Extension), lines, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChangeEvent>> ReceiveAsync(string device, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(device);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var events = new List<ChangeEvent>();
        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Where(f => Path.GetFileNameWithoutExtension(f) != device))
        {
            foreach (var text in await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false))
            {
                if (Parse(text) is not { } line)
                {
                    break; // a line still being written by its device; the rest comes next time
                }

                events.Add(new ChangeEvent(line.Table, line.Row, line.Column, line.Value, HlcTimestamp.Parse(line.Clock)));
            }
        }

        return events;
    }

    /// <summary>The files are read whole every time; nothing to remember.</summary>
    public Task AcknowledgeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static Line? Parse(string text)
    {
        try
        {
            return text.Length == 0 ? null : JsonSerializer.Deserialize<Line>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Line(string Table, string Row, string Column, string? Value, string Clock);
}
