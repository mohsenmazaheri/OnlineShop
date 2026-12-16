using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Analytics;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Analytics;

/// <summary>
/// Adds to <c>visit_counts</c> with one statement both PostgreSQL and SQLite understand (INSERT … ON CONFLICT), so
/// concurrent views of the same page never lose a count or fail on the key.
/// </summary>
public sealed class VisitCounter(AppDbContext db) : IVisitCounter, INotFoundCounter
{
    public Task AddAsync(DateOnly day, string kind, string target, bool visit, CancellationToken cancellationToken = default) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO visit_counts (day, kind, target, views, visits) VALUES ({day}, {kind}, {target}, {1L}, {(visit ? 1L : 0L)})
             ON CONFLICT (day, kind, target) DO UPDATE SET views = visit_counts.views + excluded.views, visits = visit_counts.visits + excluded.visits
             """,
            cancellationToken);

    /// <summary>
    /// Counts a known address; a new one is added only below the cap (a flood of made-up addresses stops there), with
    /// ON CONFLICT for two first hits at once. The SELECT keeps its WHERE, which SQLite needs before ON CONFLICT.
    /// </summary>
    public async Task AddAsync(string path, string? referrer, DateTime now, int cap, CancellationToken cancellationToken = default)
    {
        var updated = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE not_found_hits SET hits = hits + 1, last_seen_utc = {now}, last_referrer = {referrer} WHERE path = {path}",
            cancellationToken);
        if (updated > 0) return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO not_found_hits (path, hits, first_seen_utc, last_seen_utc, last_referrer)
             SELECT {path}, {1L}, {now}, {now}, {referrer} WHERE (SELECT COUNT(*) FROM not_found_hits) < {cap}
             ON CONFLICT (path) DO UPDATE SET hits = not_found_hits.hits + 1, last_seen_utc = excluded.last_seen_utc, last_referrer = excluded.last_referrer
             """,
            cancellationToken);
    }
}
