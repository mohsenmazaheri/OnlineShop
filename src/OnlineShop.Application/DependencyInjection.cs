using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Media;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Settings;
using OnlineShop.Application.Staff;

namespace OnlineShop.Application;

/// <summary>Registers the application layer's services, options and validators.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Search: the database's engine (Infrastructure replaces the simple one on PostgreSQL) answers unless
    /// Search:Provider names an external engine, which then answers while healthy, with the database as fallback.
    /// The provider is read at runtime, so tests and environment variables can switch it.
    /// </summary>
    private static void AddSearch(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<Search.SearchOptions>()
            .Bind(configuration.GetSection(Search.SearchOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddScoped<Search.IDatabaseProductSearch, Search.SimpleProductSearch>();
        services.AddSingleton<Search.SearchEngineHealth>();
        services.AddScoped<Search.EngineProductSearch>();
        services.AddScoped<Search.SearchEngineSyncService>();
        services.AddScoped<Search.SearchEngineRefresh>();
        services.AddScoped<Catalog.Browse.IListingEngine, Search.EngineListing>();
        services.AddScoped<Search.IProductSearch>(sp =>
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Search.SearchOptions>>().Value.UsesEngine
                ? sp.GetRequiredService<Search.EngineProductSearch>()
                : sp.GetRequiredService<Search.IDatabaseProductSearch>());
    }

    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StoreOptions>()
            .Bind(configuration.GetSection(StoreOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName));

        services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>(includeInternalTypes: true);

        services.AddScoped<ICategoryQueries, CategoryQueries>();
        services.AddScoped<IProductQueries, ProductQueries>();
        services.AddScoped<Catalog.Browse.MemoryListing>();
        services.AddScoped<Catalog.Browse.IProductBrowse, Catalog.Browse.ProductBrowseService>();
        AddSearch(services, configuration);
        services.AddScoped<Catalog.Compare.ProductComparisonService>();
        services.AddScoped<Catalog.SaleExpiryService>();
        services.AddScoped<Catalog.LandingPageService>();
        services.AddScoped<Catalog.SitemapService>();
        services.AddScoped<Content.ContentService>();
        services.AddScoped<Seo.PublicPathService>();
        services.AddScoped<Sales.CartService>();
        services.AddScoped<Sales.ShippingMethodService>();
        services.AddScoped<Sales.TaxSettingsService>();
        services.AddScoped<Sales.DiscountCodeService>();
        services.AddScoped<Sales.CheckoutService>();
        services.AddScoped<Sales.OrderNotifier>();
        services.AddScoped<Sales.ShopAlerts>();
        services.AddScoped<Sales.OrderQueries>();
        services.AddScoped<Sales.OrderLifecycleService>();
        services.AddScoped<Sales.SalesSettingsService>();
        services.AddScoped<Sales.OfferTermsService>();
        services.AddScoped<Sales.ReturnService>();
        services.AddScoped<Sales.CreditNoteService>();
        services.AddSingleton<Notifications.IWebPushSender, Notifications.NoWebPushSender>();
        services.AddScoped<Customers.PushSubscriptionService>();
        services.AddOptions<Payments.PaymentOptions>()
            .Bind(configuration.GetSection(Payments.PaymentOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<Payments.PaymentService>();
        services.AddScoped<Accounting.LedgerService>();
        services.AddScoped<Accounting.AutomaticPostingService>();
        services.AddScoped<Accounting.CashService>();
        services.AddScoped<Accounting.AccountingReportService>();
        services.AddScoped<Dashboard.DashboardService>();
        services.AddScoped<Audit.AuditLogService>();
        services.AddScoped<Accounting.ReportExport>();
        services.AddScoped<Catalog.Compare.CompareListService>();
        services.AddScoped<Catalog.Reviews.ReviewService>();
        services.AddScoped<Customers.WishlistService>();
        services.AddScoped<Messaging.NewsletterService>();
        services.AddScoped<Messaging.WishlistAlertService>();
        services.AddScoped<Messaging.ContactService>();
        // AI assistant: the model behind it is the infrastructure's (IAssistantAgent).
        services.AddOptions<Assistant.AssistantOptions>().Bind(configuration.GetSection(Assistant.AssistantOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<Assistant.AssistantSources>();
        services.AddScoped<Assistant.AssistantToolbox>();
        services.AddScoped<Assistant.AssistantService>();
        services.AddScoped<Assistant.AssistantDeskService>();
        services.AddScoped<Assistant.AssistantMaintenanceService>();
        services.AddScoped<Sales.OrderMessageService>();
        services.AddScoped<Search.ProductTextSearch>();
        services.AddScoped<Search.SearchTermLog>();
        services.AddScoped<Search.SearchIndexService>();
        services.AddScoped<Search.SearchSuggestionService>();
        services.AddScoped<CatalogTreeService>();
        services.AddScoped<ProductAdminService>();
        services.AddScoped<CatalogImageService>();
        services.AddScoped<CatalogVideoService>();
        services.AddScoped<BrandAdminService>();
        services.AddScoped<SpecAdminService>();
        services.AddScoped<ProductVariantService>();
        services.AddScoped<Seo.SynonymService>();
        services.AddScoped<Seo.RedirectService>();
        services.AddScoped<Seo.SlugRedirectService>();
        services.AddScoped<Seo.TitleReportService>();
        services.AddSingleton<Catalog.Transfer.ITableFile, Catalog.Transfer.CsvTableFile>();
        services.AddSingleton<Catalog.Transfer.TableFiles>();
        services.AddScoped<Catalog.Transfer.ProductExportService>();
        services.AddScoped<Catalog.Transfer.ProductImportService>();
        services.AddScoped<MediaService>();
        services.TryAddScoped<ICurrentUser, NoCurrentUser>();
        services.TryAddScoped<Audit.IAuditActor, Audit.NoAuditActor>();
        services.AddScoped<Inventory.StockLedger>();
        services.AddScoped<Inventory.WarehouseService>();
        services.AddScoped<Inventory.InventoryService>();
        services.AddScoped<Inventory.StocktakeService>();
        services.AddScoped<Inventory.SupplierService>();
        services.AddScoped<Inventory.PurchaseService>();
        services.AddScoped<Inventory.StockReservationService>();
        services.AddOptions<Inventory.InventoryOptions>()
            .Bind(configuration.GetSection(Inventory.InventoryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<MediaOptions>().Bind(configuration.GetSection(MediaOptions.SectionName));
        services.AddScoped<LoginIdentifierParser>();
        services.AddScoped<AccountService>();
        services.AddScoped<PhoneCodeService>();
        services.AddSingleton<SecurityEvents>();
        services.AddScoped<ExternalLoginService>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<PersonalDataService>();
        services.AddScoped<AddressService>();
        services.AddScoped<Customers.CustomerAdminService>();
        services.AddScoped<StaffService>();
        services.AddScoped<CurrencyService>();
        services.AddScoped<BrandingService>();
        services.AddScoped<StoreSettingsService>();
        services.AddScoped<TrustBadgeService>();
        services.AddScoped<Analytics.PageViewService>();
        services.AddScoped<Analytics.AnalyticsReportService>();
        services.AddScoped<Analytics.MarketingReportService>();
        services.AddScoped<Analytics.NotFoundLog>();
        // Product feeds (10g): one IProductFeed per service, all reading the same items.
        services.AddSingleton<Feeds.FeedItemCache>();
        services.AddScoped<Feeds.IFeedCatalog, Feeds.FeedCatalog>();
        services.AddScoped<Feeds.FeedMarkets>();
        services.AddScoped<Feeds.IProductFeed, Feeds.GoogleShoppingFeed>();
        services.AddScoped<Feeds.IProductFeed, Feeds.MetaCatalogFeed>();
        services.AddScoped<Feeds.IProductFeed, Feeds.TorobFeed>();
        services.AddScoped<Feeds.IProductFeed, Feeds.EmallsFeed>();
        services.AddScoped<Feeds.ProductFeedService>();
        services.AddScoped<Feeds.FeedAdminService>();
        services.TryAddSingleton<IStoreSettings, StoreSettingsState>();
        services.TryAddSingleton<StoreTime>();
        // Features that need a model: off unless the operator turns them on (Features.StoreFeatures).
        services.AddOptions<Search.ImageSearchOptions>()
            .Bind(configuration.GetSection(Search.ImageSearchOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton<Search.IImageEmbedder, Search.NoImageEmbedder>();
        services.TryAddSingleton<Search.ImageVectorIndex>();
        services.AddScoped<Search.ImageSearchService>();
        services.AddScoped<Search.ImageVectorService>();
        services.TryAddSingleton<Features.IShopEnvironment, Features.RealShopEnvironment>();
        services.TryAddSingleton<Features.IStoreFeatures, Features.StoreFeatures>();
        services.TryAddSingleton<IExchangeRateSource, NoExchangeRateSource>();
        services.AddOptions<SecurityOptions>().Bind(configuration.GetSection(SecurityOptions.SectionName));
        services.AddOptions<PhoneCodeOptions>()
            .Bind(configuration.GetSection(PhoneCodeOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Replaced when an SMS provider is configured (phase 2b).
        services.TryAddSingleton<ISmsCapability, NoSmsCapability>();
        return services;
    }
}
