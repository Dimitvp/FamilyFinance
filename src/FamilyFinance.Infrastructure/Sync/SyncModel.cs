using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>A table column as the change log sees it: the stored type, not the domain type.</summary>
internal sealed record SyncColumn(string Name, Type ProviderType, string? StoreType, bool IsNullable);

/// <summary>A foreign key of a synced table, so a row is not created before (or after the deletion of) its parent.</summary>
/// <param name="LetsGo">
/// Deleting the parent only empties the key here (a payment keeps living without its receipt), so a row pointing
/// to a deleted parent is written without it, not dropped.
/// </param>
internal sealed record SyncForeignKey(IReadOnlyList<string> Columns, string PrincipalTable, IReadOnlyList<string> PrincipalColumns, bool LetsGo = false);

internal sealed record SyncTable(string Name, IReadOnlyList<SyncColumn> Key, IReadOnlyDictionary<string, SyncColumn> Columns, IReadOnlyList<SyncForeignKey> ForeignKeys)
{
    public IEnumerable<SyncColumn> Required => Columns.Values.Where(c => !c.IsNullable);
}

/// <summary>
/// Which tables the change log follows, read from the EF model so a new entity is synced without extra code.
/// Tables whose key is made by the database (a running number) are left out: two devices would make the
/// same number for different rows. They need a client-made key (Guid) before they can be synced.
/// </summary>
internal sealed class SyncModel
{
    private static readonly HashSet<Type> OwnTypes = [typeof(SyncEventRecord), typeof(SyncStateRecord), typeof(SyncPendingRow)];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IModel, SyncModel> Cache = [];
    private readonly Dictionary<string, SyncTable> _tables;

    /// <summary>Text stays readable (Cyrillic is not escaped); the values never reach HTML.</summary>
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The map for a model, built once per model.</summary>
    public static SyncModel For(IModel model) => Cache.GetValue(model, m => new SyncModel(m));

    private SyncModel(IModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _tables = model.GetEntityTypes()
            .Where(t => !OwnTypes.Contains(t.ClrType) && t.GetTableName() is not null && t.FindPrimaryKey() is not null)
            .GroupBy(t => t.GetTableName()!)
            .Select(Build)
            .OfType<SyncTable>()
            .ToDictionary(t => t.Name, StringComparer.Ordinal);
        Excluded = [.. model.GetEntityTypes()
            .Where(t => !OwnTypes.Contains(t.ClrType) && t.GetTableName() is { } name && !_tables.ContainsKey(name))
            .Select(t => t.GetTableName()!)
            .Distinct()
            .Order(StringComparer.Ordinal)];
    }

    public IReadOnlyList<string> Excluded { get; }

    public IReadOnlyCollection<SyncTable> Tables => _tables.Values;

    public SyncTable? Find(string table) => _tables.GetValueOrDefault(table);

    public static bool IsOwn(Type clrType) => OwnTypes.Contains(clrType);

    public static Type ProviderType(IProperty property)
    {
        var type = property.GetTypeMapping().Converter?.ProviderClrType ?? property.ClrType;
        return Nullable.GetUnderlyingType(type) ?? type;
    }

    public static object? ToProvider(IProperty property, object? value) =>
        value is null ? null : property.GetTypeMapping().Converter is { } converter ? converter.ConvertToProvider(value) : value;

    public static string? Serialize(object? providerValue) =>
        providerValue is null ? null : JsonSerializer.Serialize(providerValue, providerValue.GetType(), Json);

    public static object? Deserialize(string? json, Type providerType) =>
        json is null ? null : JsonSerializer.Deserialize(json, providerType);

    public static string RowKey(IEnumerable<object?> providerValues) =>
        JsonSerializer.Serialize(providerValues.ToArray(), Json);

    public static object?[] ParseRowKey(string rowKey, IReadOnlyList<SyncColumn> key)
    {
        using var document = JsonDocument.Parse(rowKey);
        var items = document.RootElement.EnumerateArray().ToArray();
        if (items.Length != key.Count)
        {
            throw new FormatException($"Row key {rowKey} does not match the table's key.");
        }

        return [.. items.Select((item, i) => item.Deserialize(key[i].ProviderType))];
    }

    private static SyncTable? Build(IGrouping<string, IEntityType> types)
    {
        var columns = new Dictionary<string, SyncColumn>(StringComparer.Ordinal);
        var foreignKeys = new List<SyncForeignKey>();
        IReadOnlyList<SyncColumn>? key = null;
        foreach (var type in types)
        {
            var table = StoreObjectIdentifier.Table(types.Key, type.GetSchema());
            SyncColumn Column(IProperty p) => new(p.GetColumnName(table)!, ProviderType(p), p.GetColumnType(table), p.IsColumnNullable(table));
            foreach (var property in type.GetFlattenedProperties())
            {
                if (property.GetColumnName(table) is not null)
                {
                    columns.TryAdd(property.GetColumnName(table)!, Column(property));
                }
            }

            var primaryKey = type.FindPrimaryKey()!;
            if (primaryKey.Properties.Any(p => p.ValueGenerated != ValueGenerated.Never && ProviderType(p) != typeof(Guid) && !p.IsForeignKey()))
            {
                return null; // running numbers made by the database
            }

            key ??= [.. primaryKey.Properties.Select(Column)];
            foreignKeys.AddRange(type.GetForeignKeys()
                .Where(fk => fk.PrincipalEntityType.GetTableName() is { } principal && principal != types.Key)
                .Select(fk => new SyncForeignKey(
                    [.. fk.Properties.Select(p => p.GetColumnName(table)!)],
                    fk.PrincipalEntityType.GetTableName()!,
                    [.. fk.PrincipalKey.Properties.Select(p => p.GetColumnName(StoreObjectIdentifier.Table(fk.PrincipalEntityType.GetTableName()!, fk.PrincipalEntityType.GetSchema()))!)],
                    fk.DeleteBehavior is DeleteBehavior.SetNull or DeleteBehavior.ClientSetNull && fk.Properties.All(p => p.IsNullable))));
        }

        return key is null ? null : new SyncTable(types.Key, key, columns, foreignKeys);
    }
}
