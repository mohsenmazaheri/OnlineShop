using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Sales;

/// <summary>
/// A shipping method as product pages describe it (schema.org <c>OfferShippingDetails</c>): where it ships and how its
/// cost is made (base currency, the rule of <see cref="CheckoutPricing.ShippingCost"/>).
/// </summary>
public sealed record ShippingTerms(
    IReadOnlyList<string> Countries, decimal Cost, decimal CostPerKg, decimal? FreeOver, int? MinDays, int? MaxDays);

/// <summary>
/// What every offer of the shop promises (Google merchant listings): the active delivery methods and the return window
/// (<see cref="ReturnDays"/> 0: no returns), for the countries the shop ships to.
/// </summary>
public sealed record OfferTerms(IReadOnlyList<ShippingTerms> Shipping, IReadOnlyList<string> ReturnCountries, int ReturnDays);

/// <summary>Reads the shop's offer terms from the shipping methods and the sales settings.</summary>
public sealed class OfferTermsService(ShippingMethodService methods, SalesSettingsService sales, IOptions<StoreOptions> store)
{
    /// <summary>The non-pickup active methods (limited to the shop's shipping countries) and the return window.</summary>
    public async Task<OfferTerms> GetAsync(CancellationToken cancellationToken = default)
    {
        var countries = store.Value.ShippingCountryList;
        var shipping = (await methods.ActiveAsync(cancellationToken))
            .Where(m => !m.IsPickup)
            .Select(m => new ShippingTerms(
                m.CountryList.Count == 0 ? countries : m.CountryList.Where(c => countries.Contains(c, StringComparer.Ordinal)).ToList(),
                m.Cost, m.CostPerKg, m.FreeOver, m.MinDays, m.MaxDays))
            .Where(t => t.Countries.Count > 0)
            .ToList();
        var settings = await sales.GetAsync(cancellationToken);
        return new OfferTerms(shipping, countries, settings.ReturnDays);
    }
}
