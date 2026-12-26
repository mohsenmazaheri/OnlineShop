using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Catalog.Compare;
using OnlineShop.Application.Common;
using OnlineShop.Application.Content;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Assistant;

/// <summary>Whose question it is: orders are looked up only for this account, whatever the model asks for.</summary>
public sealed record AssistantAsker(string? UserId, string Locale, string? Currency);

/// <summary>The services the assistant reads the shop through: the same ones the storefront uses.</summary>
public sealed record AssistantSources(
    IProductBrowse Browse,
    IProductQueries Products,
    ProductComparisonService Comparison,
    ICategoryQueries Categories,
    ShippingMethodService Shipping,
    SalesSettingsService Sales,
    ContentService Content,
    IEnumerable<IPaymentGateway> Gateways,
    OrderQueries Orders,
    CurrencyService Currencies,
    StoreSettingsService Contact,
    IStoreSettings Settings,
    IOptions<StoreOptions> Store,
    TimeProvider Clock);

/// <summary>
/// Opens the shop to the assistant for one question: read-only tools over the same services the storefront uses, with
/// the visitor's own rights. Nothing here takes a customer's id from the model.
/// </summary>
public sealed class AssistantToolbox(AssistantSources shop)
{
    public async Task<AssistantDesk> OpenAsync(AssistantAsker asker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asker);
        var offered = await shop.Currencies.GetPublicAsync(cancellationToken);
        var code = offered.Currencies.Any(c => c.Code == asker.Currency) ? asker.Currency : offered.LocaleDefaults.GetValueOrDefault(asker.Locale, offered.Base);
        var currency = offered.Currencies.FirstOrDefault(c => c.Code == code) ?? offered.Currencies[0];
        return new AssistantDesk(shop, asker, new AssistantMoney(currency));
    }

    /// <summary>What stands in the instructions: the shop's name and what it sells.</summary>
    public async Task<AssistantShop> ShopAsync(AssistantDesk desk, string knowledge, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(desk);
        var menu = await shop.Categories.GetMenuAsync(desk.Asker.Locale, cancellationToken);
        return new AssistantShop(shop.Settings.Name, desk.Asker.Locale, desk.Money.Unit,
            menu.Select(c => c.SubCategories.Count == 0 ? c.Name : $"{c.Name} ({string.Join(", ", c.SubCategories.Select(s => s.Name))})").ToList(), knowledge);
    }
}
