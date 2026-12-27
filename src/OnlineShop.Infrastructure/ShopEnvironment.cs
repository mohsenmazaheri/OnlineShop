using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Infrastructure.Persistence.Seeding;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;

namespace OnlineShop.Infrastructure;

/// <summary>A showcase = a developer's machine with a local address, or a shop filled with the demo catalogue.</summary>
public sealed class ShopEnvironment(IHostEnvironment environment, IOptions<StoreOptions> store, IOptions<DemoCatalogOptions> demo) : IShopEnvironment
{
    public bool IsShowcase { get; } = DemoUserSeeder.IsLocalDevelopment(environment, store.Value.PublicUrl) || demo.Value.Enabled;
}
