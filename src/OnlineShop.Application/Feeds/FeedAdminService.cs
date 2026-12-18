using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Feeds;

/// <summary>One address a service reads: per language and currency for a file, a single one for an API.</summary>
public sealed record FeedAddress(string? Locale, string? Currency, string Url);

/// <summary>
/// A feed in the admin's list. <see cref="Available"/> is false when the shop cannot serve it (Iranian services need
/// rial or toman prices); such a feed answers 404 even when on.
/// </summary>
public sealed record FeedView(string Key, string Name, FeedMarket Market, FeedKind Kind, bool On, bool Available, IReadOnlyList<FeedAddress> Addresses);

public sealed record SaveFeedsRequest(IReadOnlyList<string> Off);

/// <summary>The product feeds page of the admin (settings.manage): which feeds there are, their addresses, on/off.</summary>
public sealed class FeedAdminService(
    ProductFeedService feeds,
    CurrencyService currencies,
    IStoreSettings settings,
    StoreSettingsService storeSettings,
    IOptions<StoreOptions> store)
{
    public const string FeedPath = "/api/v1/feeds/";

    /// <summary>Every feed with its addresses, whether it is on, and whether the shop's currencies allow it.</summary>
    public async Task<IReadOnlyList<FeedView>> ListAsync(CancellationToken cancellationToken = default)
    {
        await storeSettings.LoadAsync(cancellationToken);
        var offered = await currencies.GetPublicAsync(cancellationToken);
        var iran = FeedMarkets.Toman(offered) is not null;
        var root = store.Value.PublicUrl.TrimEnd('/') + FeedPath;
        return feeds.All.Select(feed => new FeedView(
            feed.Key,
            feed.Name,
            feed.Market,
            feed.Kind,
            settings.FeedOn(feed.Key),
            feed.Market != FeedMarket.Iran || iran,
            feed.Kind == FeedKind.Api
                ? [new FeedAddress(null, null, root + feed.Key)]
                : store.Value.LocaleList
                    .SelectMany(locale => offered.Currencies.Select(c => new FeedAddress(locale, c.Code, $"{root}{feed.Key}/{locale}/{c.Code}.xml")))
                    .ToList()))
            .ToList();
    }

    /// <summary>Turns the listed feeds off and the others on.</summary>
    public async Task<Result<IReadOnlyList<FeedView>>> SaveAsync(SaveFeedsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var off = request.Off ?? [];
        if (off.Any(key => feeds.Find(key) is null))
            return AppError.Validation(StoreSettingsErrors.KeysInvalid, "Unknown feed.");
        await storeSettings.SaveFeedsAsync(off, cancellationToken);
        return Result.Success(await ListAsync(cancellationToken));
    }
}
