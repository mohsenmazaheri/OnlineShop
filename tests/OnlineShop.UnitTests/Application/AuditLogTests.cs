using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Audit;
using OnlineShop.Domain.Audit;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Persistence.Interceptors;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class AuditLogTests : IDisposable
{
    private sealed class FakeActor : IAuditActor
    {
        public string? StaffUserId { get; set; } = "staff-1";
        public string? Request { get; set; } = "PUT /api/v1/admin/catalog";
    }

    private readonly SqliteTestDatabase _database = new(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeActor _actor = new();

    public void Dispose() => _database.Dispose();

    /// <summary>A context with the production interceptors in the production order.</summary>
    private AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite(_database.Connection)
        .UseSnakeCaseNamingConvention()
        .AddInterceptors(new AuditableEntityInterceptor(_database.Clock), new SearchOutboxInterceptor(_database.Clock), new AuditLogInterceptor(_actor, _database.Clock))
        .Options);

    private async Task<List<AuditEntry>> EntriesAsync()
    {
        await using var db = _database.CreateContext();
        return await db.AuditEntries.OrderBy(e => e.CreatedUtc).ThenBy(e => e.Id).ToListAsync();
    }

    [Fact]
    public async Task Staff_changes_are_recorded_with_values_before_and_after()
    {
        Guid id;
        await using (var db = Context())
        {
            var category = new Category { Name = "Phones", Slug = "phones" };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            id = category.Id;
        }
        _database.Clock.Advance(TimeSpan.FromMinutes(1));
        await using (var db = Context())
        {
            var category = await db.Categories.SingleAsync(c => c.Id == id);
            category.Name = "Mobiles";
            category.Translations.Add(new CatalogTranslation { Locale = "en", Name = "Mobiles EN", Slug = "mobiles" });
            await db.SaveChangesAsync();
        }
        _database.Clock.Advance(TimeSpan.FromMinutes(1));
        await using (var db = Context())
        {
            // Only a translation changes: still labelled with the category's name.
            (await db.Categories.SingleAsync(c => c.Id == id)).Translations.Single().Name = "Mobile phones";
            await db.SaveChangesAsync();
        }
        _database.Clock.Advance(TimeSpan.FromMinutes(1));
        await using (var db = Context())
        {
            db.Categories.Remove(await db.Categories.SingleAsync(c => c.Id == id));
            await db.SaveChangesAsync();
        }

        var entries = await EntriesAsync();

        Assert.Equal([AuditAction.Created, AuditAction.Updated, AuditAction.Updated, AuditAction.Deleted], entries.Select(e => e.Action));
        Assert.All(entries, e => Assert.Equal(("staff-1", "Category", id.ToString(), "PUT /api/v1/admin/catalog"), (e.ActorUserId, e.EntityType, e.EntityId, e.Request)));
        Assert.Equal(["Phones", "Mobiles", "Mobiles", "Mobiles"], entries.Select(e => e.Label));
        Assert.Equal([new AuditChange("Translations[en].Name", "Mobiles EN", "Mobile phones")], AuditLogService.Changes(entries[2].Changes));
        Assert.Contains(new AuditChange("Name", null, "Phones"), AuditLogService.Changes(entries[0].Changes));
        Assert.Equal(
            [new AuditChange("Name", "Phones", "Mobiles"), new AuditChange("Translations[en].Name", null, "Mobiles EN"), new AuditChange("Translations[en].Slug", null, "mobiles")],
            AuditLogService.Changes(entries[1].Changes));
        Assert.Empty(AuditLogService.Changes(entries[3].Changes));
    }

    [Fact]
    public async Task Customers_workers_and_unchanged_saves_leave_no_trace()
    {
        _actor.StaffUserId = null;
        await using (var db = Context())
        {
            db.Brands.Add(new Brand { Name = "Orvia", Slug = "orvia" });
            await db.SaveChangesAsync();
        }
        _actor.StaffUserId = "staff-1";
        await using (var db = Context())
        {
            var brand = await db.Brands.SingleAsync();
            brand.Name = "Orvia";
            await db.SaveChangesAsync();
        }

        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task Personal_data_shows_only_which_values_changed()
    {
        await using (var db = Context())
        {
            db.Orders.Add(new Order
            {
                Number = 1001, OrderedUtc = _database.Clock.GetUtcNow().UtcDateTime, Locale = "fa", RecipientName = "Sara", PhoneNumber = "+989121234567",
                ShippingMethodName = "Post", Currency = "IRR", Total = 10,
            });
            await db.SaveChangesAsync();
        }

        var entry = Assert.Single(await EntriesAsync());
        Assert.Equal(("Order", "1001"), (entry.EntityType, entry.Label));
        var changes = AuditLogService.Changes(entry.Changes);
        Assert.Contains(new AuditChange("RecipientName", null, AuditLogInterceptor.Hidden), changes);
        Assert.DoesNotContain(changes, c => c.After == "Sara" || c.After == "+989121234567");
    }

    [Fact]
    public void Values_are_written_as_invariant_text()
    {
        Assert.Null(AuditLogInterceptor.Text(null));
        Assert.Equal("12.5", AuditLogInterceptor.Text(12.5m));
        Assert.Equal("2026-12-15T09:00:00.0000000Z", AuditLogInterceptor.Text(new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("a, b", AuditLogInterceptor.Text(new List<string> { "a", "b" }));
        Assert.Equal("(binary)", AuditLogInterceptor.Text(new byte[] { 1 }));
        Assert.Empty(AuditLogService.Changes("not json"));
    }

    [Fact]
    public async Task The_log_is_listed_newest_first_with_filters_and_names()
    {
        var staff = new FakeStaffIdentity();
        staff.Add("staff-1", "owner@shop.test", null, "Admin");
        await using (var db = Context())
        {
            db.Brands.Add(new Brand { Name = "Orvia", Slug = "orvia" });
            await db.SaveChangesAsync();
        }
        _database.Clock.Advance(TimeSpan.FromDays(1));
        _actor.StaffUserId = "staff-2";
        await using (var db = Context())
        {
            db.Categories.Add(new Category { Name = "Laptops", Slug = "laptops" });
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var service = new AuditLogService(read, staff);
        var all = await service.ListAsync(new AuditQuery());
        Assert.Equal(["Category", "Brand"], all.Items.Select(i => i.EntityType));
        Assert.Equal(["Brand", "Category"], all.EntityTypes);
        Assert.Equal("owner@shop.test", all.Items[1].ActorName);
        Assert.Null(all.Items[0].ActorName);
        Assert.Equal(2, all.Actors.Count);

        Assert.Equal("Brand", Assert.Single((await service.ListAsync(new AuditQuery(ActorUserId: "staff-1"))).Items).EntityType);
        Assert.Equal("Category", Assert.Single((await service.ListAsync(new AuditQuery(EntityType: "Category"))).Items).EntityType);
        Assert.Equal("Brand", Assert.Single((await service.ListAsync(new AuditQuery(To: new DateOnly(2026, 12, 15)))).Items).EntityType);
        Assert.Equal("Category", Assert.Single((await service.ListAsync(new AuditQuery(From: new DateOnly(2026, 12, 16), Search: "Lapt"))).Items).EntityType);
        Assert.Empty((await service.ListAsync(new AuditQuery(Action: AuditAction.Deleted))).Items);
    }
}
