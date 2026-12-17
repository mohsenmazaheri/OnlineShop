using Microsoft.EntityFrameworkCore;
using MySql.EntityFrameworkCore.Extensions;
using OnlineShop.Application.Analytics;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Analytics;

/// <summary>
/// Adds to <c>visit_counts</c> with one statement, so concurrent views of the same page never lose a count or fail on
/// the key: INSERT … ON CONFLICT in PostgreSQL and SQLite, MERGE … WITH (HOLDLOCK) in SQL Server (the lock keeps two
/// first hits from both inserting), INSERT … ON DUPLICATE KEY UPDATE in MySQL.
/// </summary>
public sealed class VisitCounter(AppDbContext db) : IVisitCounter, INotFoundCounter
{
    public Task AddAsync(DateOnly day, string kind, string target, bool visit, CancellationToken cancellationToken = default)
    {
        var visits = visit ? 1L : 0L;
        if (db.Database.IsMySql())
        {
            return db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO visit_counts (day, kind, target, views, visits) VALUES ({day}, {kind}, {target}, {1L}, {visits})
                 ON DUPLICATE KEY UPDATE views = views + 1, visits = visits + {visits}
                 """,
                cancellationToken);
        }
        return db.Database.IsSqlServer()
            ? db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 MERGE visit_counts WITH (HOLDLOCK) AS t
                 USING (SELECT {day} AS day, {kind} AS kind, {target} AS target) AS s
                 ON t.day = s.day AND t.kind = s.kind AND t.target = s.target
                 WHEN MATCHED THEN UPDATE SET views = t.views + 1, visits = t.visits + {visits}
                 WHEN NOT MATCHED THEN INSERT (day, kind, target, views, visits) VALUES (s.day, s.kind, s.target, {1L}, {visits});
                 """,
                cancellationToken)
            : db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO visit_counts (day, kind, target, views, visits) VALUES ({day}, {kind}, {target}, {1L}, {visits})
                 ON CONFLICT (day, kind, target) DO UPDATE SET views = visit_counts.views + excluded.views, visits = visit_counts.visits + excluded.visits
                 """,
                cancellationToken);
    }

    /// <summary>
    /// Counts a known address; a new one is added only below the cap (a flood of made-up addresses stops there), with
    /// ON CONFLICT (MERGE in SQL Server, ON DUPLICATE KEY in MySQL) for two first hits at once. The SELECT keeps its WHERE, which SQLite needs
    /// before ON CONFLICT.
    /// </summary>
    public async Task AddAsync(string path, string? referrer, DateTime now, int cap, CancellationToken cancellationToken = default)
    {
        var updated = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE not_found_hits SET hits = hits + 1, last_seen_utc = {now}, last_referrer = {referrer} WHERE path = {path}",
            cancellationToken);
        if (updated > 0) return;
        if (db.Database.IsSqlServer())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 IF (SELECT COUNT(*) FROM not_found_hits) < {cap}
                 MERGE not_found_hits WITH (HOLDLOCK) AS t
                 USING (SELECT {path} AS path) AS s ON t.path = s.path
                 WHEN MATCHED THEN UPDATE SET hits = t.hits + 1, last_seen_utc = {now}, last_referrer = {referrer}
                 WHEN NOT MATCHED THEN INSERT (path, hits, first_seen_utc, last_seen_utc, last_referrer) VALUES (s.path, {1L}, {now}, {now}, {referrer});
                 """,
                cancellationToken);
            return;
        }
        if (db.Database.IsMySql())
        {
            // MySQL reads the count through a derived table (a subquery may not name the table being inserted into).
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO not_found_hits (path, hits, first_seen_utc, last_seen_utc, last_referrer)
                 SELECT {path}, {1L}, {now}, {now}, {referrer} FROM (SELECT COUNT(*) AS n FROM not_found_hits) AS c WHERE c.n < {cap}
                 ON DUPLICATE KEY UPDATE hits = hits + 1, last_seen_utc = {now}, last_referrer = {referrer}
                 """,
                cancellationToken);
            return;
        }
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO not_found_hits (path, hits, first_seen_utc, last_seen_utc, last_referrer)
             SELECT {path}, {1L}, {now}, {now}, {referrer} WHERE (SELECT COUNT(*) FROM not_found_hits) < {cap}
             ON CONFLICT (path) DO UPDATE SET hits = not_found_hits.hits + 1, last_seen_utc = excluded.last_seen_utc, last_referrer = excluded.last_referrer
             """,
            cancellationToken);
    }
}
