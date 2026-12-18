using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Customers;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class CustomerDirectoryTests : IDisposable
{
    private readonly IdentityTestHost _host = new(s => s.AddScoped<StaffIdentity>().AddScoped<CustomerDirectory>());

    public void Dispose() => _host.Dispose();

    private CustomerDirectory Directory => _host.Get<CustomerDirectory>();

    private CustomerAdminService Service()
    {
        var db = _host.Get<AppDbContext>();
        return new CustomerAdminService(db, Directory, _host.Get<StaffIdentity>(),
            new AddressService(db, new PhoneNumberNormalizer(), Options.Create(new OnlineShop.Application.Common.StoreOptions())));
    }

    private async Task<AppUser> UserAsync(string? name = null, string? phone = null, params string[] roles)
    {
        var roleManager = _host.Get<RoleManager<IdentityRole>>();
        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }
        var user = await _host.CreateUserAsync(phone: phone);
        user.DisplayName = name;
        await _host.Users.UpdateAsync(user);
        await _host.Users.AddToRolesAsync(user, [AppRoles.Customer, .. roles]);
        _host.Database.Clock.Advance(TimeSpan.FromMinutes(1));
        return user;
    }

    [Fact]
    public async Task Lists_customers_newest_first_without_staff_or_erased_accounts()
    {
        var older = await UserAsync("Sara");
        var newer = await UserAsync("Reza");
        await UserAsync("Manager", null, AppRoles.Manager);
        var erased = await UserAsync("Gone");
        erased.ErasedUtc = _host.Database.Clock.GetUtcNow().UtcDateTime;
        await _host.Users.UpdateAsync(erased);

        var (items, total) = await Directory.SearchAsync(null, 1, 30);

        Assert.Equal(2, total);
        Assert.Equal([newer.Id, older.Id], items.Select(c => c.UserId));
    }

    [Fact]
    public async Task Finds_a_customer_by_part_of_the_email_name_or_phone_in_any_writing()
    {
        var sara = await UserAsync("Sara Ahmadi", "+989121234567");
        await UserAsync("Reza", "+989351112233");

        Assert.Equal([sara.Id], (await Directory.SearchAsync(sara.Email![..8].ToUpperInvariant(), 1, 30)).Items.Select(c => c.UserId));
        Assert.Equal([sara.Id], (await Directory.SearchAsync("Ahmadi", 1, 30)).Items.Select(c => c.UserId));
        Assert.Equal([sara.Id], (await Directory.SearchAsync("0912 123", 1, 30)).Items.Select(c => c.UserId));
        Assert.Equal([sara.Id], (await Directory.SearchAsync("+98 912 1234", 1, 30)).Items.Select(c => c.UserId));
        Assert.Empty((await Directory.SearchAsync("nobody", 1, 30)).Items);
    }

    [Fact]
    public async Task Pages_through_the_customers()
    {
        for (var i = 0; i < 3; i++)
            await UserAsync($"C{i}");

        var (items, total) = await Directory.SearchAsync(null, 2, 2);

        Assert.Equal(3, total);
        Assert.Equal("C0", Assert.Single(items).DisplayName);
    }

    [Fact]
    public async Task Shows_a_customer_with_orders_and_suspends_and_reactivates_them_but_never_staff()
    {
        var sara = await UserAsync("Sara");
        var manager = await UserAsync("Manager", null, AppRoles.Manager);
        var db = _host.Get<AppDbContext>();
        var now = _host.Database.Clock.GetUtcNow().UtcDateTime;
        db.Orders.AddRange(
            new Order { Number = 1001, CustomerId = sara.Id, OrderedUtc = now, Locale = "en", Currency = "EUR", Total = 30, Status = OrderStatus.Paid },
            new Order { Number = 1002, CustomerId = sara.Id, OrderedUtc = now, Locale = "en", Currency = "EUR", Total = 12.5m, Status = OrderStatus.Pending });
        await db.SaveChangesAsync();
        var service = Service();

        var list = await service.ListAsync(null, 1);
        Assert.Equal(2, Assert.Single(list.Items).Orders);
        var details = (await service.GetAsync(sara.Id)).Value;
        Assert.Equal(("Sara", 2), (details.Name, details.OrderCount));
        Assert.Equal([1002L, 1001L], details.Orders.Select(o => o.Number));
        Assert.Empty(details.Addresses);

        Assert.True((await service.SuspendAsync(sara.Id)).IsSuccess);
        Assert.True((await Directory.FindAsync(sara.Id))!.Suspended);
        Assert.True(await _host.Users.IsLockedOutAsync((await _host.Users.FindByIdAsync(sara.Id))!));
        Assert.Equal(CustomerErrors.AlreadySuspended, (await service.SuspendAsync(sara.Id)).Error!.Code);
        Assert.True((await service.ReactivateAsync(sara.Id)).IsSuccess);
        Assert.Equal(CustomerErrors.NotSuspended, (await service.ReactivateAsync(sara.Id)).Error!.Code);

        // Staff are managed on the staff page, never here.
        Assert.Equal(CustomerErrors.NotFound, (await service.GetAsync(manager.Id)).Error!.Code);
        Assert.Equal(CustomerErrors.NotFound, (await service.SuspendAsync(manager.Id)).Error!.Code);
        Assert.Equal(CustomerErrors.NotFound, (await service.GetAsync("no-such-user")).Error!.Code);
    }
}
