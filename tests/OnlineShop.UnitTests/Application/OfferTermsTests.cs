using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Sales;

namespace OnlineShop.UnitTests.Application;

public sealed class OfferTermsTests : DemoCatalogTestBase
{
    private StoreOptions Shop { get; } = new() { Locales = "fa,en", DefaultLocale = "fa", Currency = "EUR", ShippingCountries = "DE,AT" };

    [Fact]
    public async Task Offers_promise_the_active_delivery_methods_to_the_shipping_countries_and_the_return_window()
    {
        await using var db = Database.CreateContext();
        // The methods were made while the shop also shipped to Switzerland.
        var methods = new ShippingMethodService(db, Options.Create(new StoreOptions { Locales = "fa,en", DefaultLocale = "fa", ShippingCountries = "DE,AT,CH" }));
        Assert.True((await methods.CreateAsync(ShippingAndDiscountAdminTests.Request("Post", 5) with { CostPerKg = 2, FreeOver = 100 })).IsSuccess);
        Assert.True((await methods.CreateAsync(ShippingAndDiscountAdminTests.Request("Courier", 9, countries: ["AT", "CH"]))).IsSuccess);
        Assert.True((await methods.CreateAsync(ShippingAndDiscountAdminTests.Request("Pickup", 0, pickup: true))).IsSuccess);
        Assert.True((await methods.CreateAsync(ShippingAndDiscountAdminTests.Request("Old", 3) with { IsActive = false })).IsSuccess);
        Assert.True((await methods.CreateAsync(ShippingAndDiscountAdminTests.Request("Swiss only", 4, countries: ["CH"]))).IsSuccess);
        await new SalesSettingsService(db).SaveAsync(new SalesSettingsView(null, null, null, null, 21));

        var terms = await new OfferTermsService(new ShippingMethodService(db, Options.Create(Shop)), new SalesSettingsService(db), Options.Create(Shop)).GetAsync();

        // Pickup, inactive methods and methods to no shipping country are left out; a zone keeps only the shop's countries.
        Assert.Equal(2, terms.Shipping.Count);
        var post = terms.Shipping[0];
        Assert.Equal(["DE", "AT"], post.Countries);
        Assert.Equal((5m, 2m, 100m, 2, 4), (post.Cost, post.CostPerKg, post.FreeOver!.Value, post.MinDays!.Value, post.MaxDays!.Value));
        Assert.Equal(["AT"], terms.Shipping[1].Countries);
        Assert.Equal(["DE", "AT"], terms.ReturnCountries);
        Assert.Equal(21, terms.ReturnDays);
    }

    [Fact]
    public async Task A_shop_without_settings_promises_no_delivery_and_the_default_return_window()
    {
        await using var db = Database.CreateContext();
        var terms = await new OfferTermsService(new ShippingMethodService(db, Options.Create(Shop)), new SalesSettingsService(db), Options.Create(Shop)).GetAsync();
        Assert.Empty(terms.Shipping);
        Assert.Equal(SalesSettingsService.Defaults.ReturnDays, terms.ReturnDays);
    }
}
