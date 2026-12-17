using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace OnlineShop.Infrastructure.Persistence;

/// <summary>
/// What the model needs on SQL Server so it behaves as it does on PostgreSQL; applied only when the context runs on
/// SQL Server, so the PostgreSQL model (and its migrations) never changes.
/// </summary>
internal static partial class SqlServerModel
{
    /// <summary>
    /// Text compares exactly, as in PostgreSQL. SQL Server's usual collations ignore case and characters such as the
    /// Persian half-space (ZWNJ), so two different slugs or emails would collide in a unique index or match each
    /// other in a lookup. Binary order also sorts text by code point (no linguistic order).
    /// </summary>
    public const string Collation = "Latin1_General_100_BIN2";

    public static void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.Properties<string>().UseCollation(Collation);

    /// <summary>
    /// Index filters and check constraints are written once for PostgreSQL and SQLite (<c>is_deleted = false</c>);
    /// SQL Server has no boolean literals. A unique SQL Server index also treats NULLs as equal, so a filtered unique
    /// index on a nullable column would allow only one row without a value (one guest cart): those columns get an
    /// explicit <c>IS NOT NULL</c>, the PostgreSQL behaviour.
    /// </summary>
    public static void Adapt(ModelBuilder builder)
    {
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            foreach (var index in entity.GetIndexes())
            {
                var filter = index.GetFilter();
                if (filter is null)
                    continue;
                var adapted = Booleans(filter);
                if (index.IsUnique)
                    adapted = WithNotNull(adapted, index.Properties.Where(p => p.IsNullable).Select(Column));
                if (adapted != filter)
                    ((IMutableIndex)index).SetFilter(adapted);
            }

            foreach (var check in entity.GetCheckConstraints().ToList())
            {
                var sql = Booleans(check.Sql);
                if (sql == check.Sql)
                    continue;
                var name = check.ModelName;
                entity.RemoveCheckConstraint(name);
                entity.AddCheckConstraint(name, sql);
            }
        }
    }

    /// <summary><c>= false</c> / <c>= true</c> (any spacing and case) become <c>= 0</c> / <c>= 1</c>.</summary>
    public static string Booleans(string sql) =>
        BooleanLiteral().Replace(sql, m => m.Groups[1].Value + (m.Groups[2].Value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "1" : "0"));

    /// <summary>Puts <c>column IS NOT NULL AND</c> in front for each column the filter does not already require.</summary>
    public static string WithNotNull(string filter, IEnumerable<string> nullableColumns)
    {
        var missing = nullableColumns
            .Where(c => !Regex.IsMatch(filter, $@"(\[{Regex.Escape(c)}\]|\b{Regex.Escape(c)}\b)\s+IS\s+NOT\s+NULL\b", RegexOptions.IgnoreCase))
            .Select(c => $"{c} IS NOT NULL")
            .ToList();
        return missing.Count == 0 ? filter : string.Join(" AND ", missing) + " AND " + filter;
    }

    private static string Column(IReadOnlyProperty property) =>
        property.GetColumnName(StoreObjectIdentifier.Table(property.DeclaringType.GetTableName()!, property.DeclaringType.GetSchema()))
        ?? property.GetColumnName();

    [GeneratedRegex(@"(=\s*)(false|true)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BooleanLiteral();
}
