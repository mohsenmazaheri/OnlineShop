using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace OnlineShop.Infrastructure.Persistence;

/// <summary>
/// What the model needs on MySQL so it behaves as it does on PostgreSQL; applied only when the context runs on MySQL,
/// so the PostgreSQL model (and its migrations) never changes.
/// </summary>
internal static class MySqlModel
{
    /// <summary>
    /// Text compares exactly, as in PostgreSQL. MySQL's default (<c>utf8mb4_0900_ai_ci</c>) ignores case and accents, so
    /// two different slugs or emails would collide in a unique index or match each other in a lookup. Binary order also
    /// sorts text by code point (no linguistic order).
    /// </summary>
    public const string Collation = "utf8mb4_bin";

    /// <summary>Prefix of the generated columns that stand in for filtered or long unique indexes.</summary>
    public const string KeyColumnPrefix = "UniqueKey";

    /// <summary>An InnoDB index key holds at most 3072 bytes: 768 characters of utf8mb4 text.</summary>
    public const int MaxKeyCharacters = 768;

    /// <summary>Length of a SHA-256 hash in hex, the stand-in for long text in a unique index.</summary>
    private const int HashLength = 64;

    public static void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<string>().UseCollation(Collation);
        // The provider maps DateOnly to date but reads it as DateOnly, which MySql.Data cannot (it returns a DateTime).
        builder.Properties<DateOnly>().HaveConversion<DateOnlyAsDateTime>().HaveColumnType("date");
    }

    /// <summary>A <c>date</c> column read and written as a DateTime at midnight.</summary>
    internal sealed class DateOnlyAsDateTime() : ValueConverter<DateOnly, DateTime>(
        day => day.ToDateTime(TimeOnly.MinValue), value => DateOnly.FromDateTime(value));

    /// <summary>
    /// MySQL has no filtered (partial) indexes. A unique index with a filter (<c>is_deleted = false</c>: a deleted row
    /// does not block its value) becomes a unique index over (virtual) generated columns that hold each value only while
    /// the filter is true and NULL otherwise; MySQL allows any number of NULLs in a unique index, so only the rows the
    /// filter selects compete, as in PostgreSQL. Other filtered indexes simply cover every row.
    /// </summary>
    public static void Adapt(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes().ToList())
        {
            foreach (var index in entity.GetIndexes().Where(i => i.GetFilter() is not null).ToList())
            {
                var filter = index.GetFilter()!;
                if (!index.IsUnique)
                {
                    index.SetFilter(null);
                    continue;
                }

                var name = index.GetDatabaseName();
                var keys = new List<IMutableProperty>();
                for (var i = 0; i < index.Properties.Count; i++)
                {
                    var source = index.Properties[i];
                    var stored = StoredType(source);
                    var key = entity.AddProperty($"{KeyColumnPrefix}{Pascal(name)}{i}", Nullable(stored));
                    key.SetComputedColumnSql(KeySql(filter, Column(source)));
                    // Virtual: MySQL refuses a stored generated column over a column whose foreign key cascades.
                    key.SetIsStored(false);
                    if (source.GetMaxLength() is { } length)
                        key.SetMaxLength(length);
                    if (source.GetPrecision() is { } precision)
                        key.SetPrecision(precision);
                    if (source.GetScale() is { } scale)
                        key.SetScale(scale);
                    if (source.GetColumnType() is { } columnType)
                        key.SetColumnType(columnType);
                    if (stored == typeof(string))
                        key.SetCollation(Collation);
                    keys.Add(key);
                }

                Replace(entity, index, keys);
            }

            foreach (var index in entity.GetIndexes().Where(i => KeyCharacters(i) > MaxKeyCharacters).ToList())
                Replace(entity, index, Hashed(entity, index));
        }
    }

    /// <summary>
    /// A unique index too long for InnoDB keeps its long text columns as SHA-256 hashes (generated columns; equal text,
    /// equal hash), so uniqueness still holds. Lookups by that text then read the table, which suits the one case (push
    /// endpoints, a handful per customer). A long index that is not unique has no such stand-in: shorten its columns.
    /// </summary>
    private static List<IMutableProperty> Hashed(IMutableEntityType entity, IMutableIndex index)
    {
        if (!index.IsUnique)
            throw new InvalidOperationException($"Index {index.GetDatabaseName()} on {entity.GetTableName()} is longer than MySQL allows ({MaxKeyCharacters} characters).");
        var keys = new List<IMutableProperty>();
        for (var i = 0; i < index.Properties.Count; i++)
        {
            var source = index.Properties[i];
            if (!IsLongText(source))
            {
                keys.Add(source);
                continue;
            }
            if (source.Name.StartsWith(KeyColumnPrefix, StringComparison.Ordinal) && source.GetComputedColumnSql() is { } sql)
            {
                // Already a filtered key column: hash what it holds (SHA2 of NULL is NULL).
                source.SetComputedColumnSql($"SHA2({sql}, 256)");
                source.SetMaxLength(HashLength);
                keys.Add(source);
                continue;
            }
            var key = entity.AddProperty($"{KeyColumnPrefix}{Pascal(index.GetDatabaseName())}{i}", typeof(string));
            key.SetComputedColumnSql($"SHA2(`{Column(source)}`, 256)");
            key.SetIsStored(false);
            key.SetMaxLength(HashLength);
            key.SetCollation(Collation);
            keys.Add(key);
        }
        return keys;
    }

    private static void Replace(IMutableEntityType entity, IMutableIndex index, IReadOnlyList<IMutableProperty> keys)
    {
        var name = index.GetDatabaseName();
        var unique = index.IsUnique;
        entity.RemoveIndex(index);
        var replacement = name is null ? entity.AddIndex(keys) : entity.AddIndex(keys, name);
        replacement.IsUnique = unique;
        replacement.SetDatabaseName(name);
    }

    /// <summary>The characters of text an index key may hold.</summary>
    private static long KeyCharacters(IReadOnlyIndex index) =>
        index.Properties.Where(IsText).Sum(p => (long)Length(p));

    private static bool IsLongText(IReadOnlyProperty property) => IsText(property) && Length(property) > HashLength * 4;

    private static bool IsText(IReadOnlyProperty property) => (property.GetProviderClrType() ?? property.ClrType) == typeof(string);

    /// <summary>Text without a length is varchar(255) in a key or index (the provider's mapping).</summary>
    private static int Length(IReadOnlyProperty property) => property.GetMaxLength() ?? DefaultKeyLength;

    private const int DefaultKeyLength = 255;

    /// <summary>
    /// The key column's type: what the model converts the source to (an enum kept as text is text), else the source's
    /// own type, so the provider maps both alike (a Guid stays char(36)).
    /// </summary>
    private static Type StoredType(IReadOnlyProperty source)
    {
        var type = System.Nullable.GetUnderlyingType(source.ClrType) ?? source.ClrType;
        return source.GetValueConverter()?.ProviderClrType
            ?? (type.IsEnum ? source.GetProviderClrType() : null)
            ?? source.ClrType;
    }

    /// <summary>The generated column's SQL: the value while the filter holds, else NULL.</summary>
    public static string KeySql(string filter, string column) => $"(CASE WHEN {filter} THEN `{column}` END)";

    private static Type Nullable(Type type) =>
        type.IsValueType && System.Nullable.GetUnderlyingType(type) is null ? typeof(Nullable<>).MakeGenericType(type) : type;

    private static string Pascal(string? name) =>
        string.Concat((name ?? "").Split('_', StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    private static string Column(IReadOnlyProperty property) =>
        property.GetColumnName(StoreObjectIdentifier.Table(property.DeclaringType.GetTableName()!, property.DeclaringType.GetSchema()))
        ?? property.GetColumnName();
}
