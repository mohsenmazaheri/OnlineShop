using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Analytics;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Analytics;

/// <summary>
/// Adds to <c>visit_counts</c> with one statement both PostgreSQL and SQLite understand (INSERT … ON CONFLICT), so
/// concurrent views of the same page never lose a count or fail on the key.
/// </summary>
public sealed class VisitCounter(AppDbContext db) : IVisitCounter
{
    public Task AddAsync(DateOnly day, string kind, string target, bool visit, CancellationToken cancellationToken = default) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO visit_counts (day, kind, target, views, visits) VALUES ({day}, {kind}, {target}, {1L}, {(visit ? 1L : 0L)})
             ON CONFLICT (day, kind, target) DO UPDATE SET views = visit_counts.views + excluded.views, visits = visit_counts.visits + excluded.visits
             """,
            cancellationToken);
}
