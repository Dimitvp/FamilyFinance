namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Required columns added to a table that was already synced. Rows logged before that have no value for them, so a
/// device that joins later would wait for it forever (the receipts from before "PaymentsChecked", and with them their
/// lines and payments). It writes instead what the migration gave those rows on the devices that already had them.
/// A migration that adds a required column to a synced table adds it here too; a test reminds of it.
/// </summary>
internal static class LateColumns
{
    private static readonly Dictionary<string, (string Column, object Value)[]> Defaults = new(StringComparer.Ordinal)
    {
        ["Accounts"] = [("IsPrivate", false)],
        ["Goals"] = [("SetAsides", "[]")],
        ["Receipts"] = [("PaymentsChecked", false)],
    };

    /// <summary>The late columns of <paramref name="table"/> with their stored (database) values.</summary>
    public static IReadOnlyList<(string Column, object Value)> Of(string table) => Defaults.GetValueOrDefault(table) ?? [];
}
