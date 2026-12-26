using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySql.EntityFrameworkCore.Extensions;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;
using OnlineShop.Domain.Accounts;
using OnlineShop.Domain.Assistant;
using OnlineShop.Domain.Audit;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Common;
using OnlineShop.Domain.Content;
using OnlineShop.Domain.Customers;
using OnlineShop.Domain.Inventory;
using OnlineShop.Domain.Pricing;
using OnlineShop.Domain.Settings;
using OnlineShop.Domain.Sales;
using OnlineShop.Domain.Search;
using OnlineShop.Domain.Seo;
using OnlineShop.Domain.Staff;
using OnlineShop.Infrastructure.Identity;

namespace OnlineShop.Infrastructure.Persistence;

/// <summary>
/// The one EF Core context: Identity tables, every Application entity and the Data Protection keys. The model is
/// written for PostgreSQL; <see cref="SqlServerModel"/> and <see cref="MySqlModel"/> adapt it on the other providers.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser>(options), IApplicationDbContext, IDataProtectionKeyContext
{
    /// <summary>
    /// Filter for unique indexes so a soft-deleted row does not block reusing its value.
    /// Column names are snake_case (<c>UseSnakeCaseNamingConvention</c>); the SQL is valid in PostgreSQL and SQLite
    /// (<see cref="SqlServerModel"/> rewrites it for SQL Server; <see cref="MySqlModel"/> replaces filtered indexes on MySQL).
    /// </summary>
    internal const string NotDeletedFilter = "is_deleted = false";

    internal const string OrderStatusCheckConstraintName = "CK_Orders_Status";
    internal const string PaymentStatusCheckConstraintName = "CK_Payments_Status";
    internal const string StockMovementKindCheckConstraintName = "CK_StockMovements_Kind";

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<SubCategory> SubCategories => Set<SubCategory>();
    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductSpec> ProductSpecs => Set<ProductSpec>();
    public DbSet<SpecOption> SpecOptions => Set<SpecOption>();
    public DbSet<ProductSpecValue> ProductSpecValues => Set<ProductSpecValue>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<SearchSynonym> SearchSynonyms => Set<SearchSynonym>();
    public DbSet<Redirect> Redirects => Set<Redirect>();
    public DbSet<ProductVideo> ProductVideos => Set<ProductVideo>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderEvent> OrderEvents => Set<OrderEvent>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();
    public DbSet<ReturnLine> ReturnLines => Set<ReturnLine>();
    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<CreditNote> CreditNotes => Set<CreditNote>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();

    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    public DbSet<JournalLine> JournalLines => Set<JournalLine>();

    public DbSet<AccountingSettings> AccountingSettings => Set<AccountingSettings>();

    public DbSet<CashTransaction> CashTransactions => Set<CashTransaction>();
    public DbSet<SalesSettings> SalesSettings => Set<SalesSettings>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<PhoneVerificationCode> PhoneVerificationCodes => Set<PhoneVerificationCode>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<CompareItem> CompareItems => Set<CompareItem>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<WishlistAlert> WishlistAlerts => Set<WishlistAlert>();
    public DbSet<NewsletterSubscriber> NewsletterSubscribers => Set<NewsletterSubscriber>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();
    public DbSet<ContactReply> ContactReplies => Set<ContactReply>();
    public DbSet<AssistantConversation> AssistantConversations => Set<AssistantConversation>();
    public DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();
    public DbSet<AssistantDay> AssistantDays => Set<AssistantDay>();
    public DbSet<AssistantText> AssistantTexts => Set<AssistantText>();
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<LandingPage> LandingPages => Set<LandingPage>();
    public DbSet<ContentPage> ContentPages => Set<ContentPage>();
    public DbSet<StaffInvitation> StaffInvitations => Set<StaffInvitation>();
    public DbSet<StaffAuditEntry> StaffAuditEntries => Set<StaffAuditEntry>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<LocaleCurrency> LocaleCurrencies => Set<LocaleCurrency>();
    public DbSet<StoreBranding> StoreBranding => Set<StoreBranding>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<TrustBadge> TrustBadges => Set<TrustBadge>();
    public DbSet<Domain.Analytics.VisitCount> VisitCounts => Set<Domain.Analytics.VisitCount>();

    public DbSet<Domain.Analytics.NotFoundHit> NotFoundHits => Set<Domain.Analytics.NotFoundHit>();
    public DbSet<TaxSettings> TaxSettings => Set<TaxSettings>();
    public DbSet<ShippingMethod> ShippingMethods => Set<ShippingMethod>();
    public DbSet<DiscountCode> DiscountCodes => Set<DiscountCode>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockLevel> StockLevels => Set<StockLevel>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeLine> StocktakeLines => Set<StocktakeLine>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseReceipt> PurchaseReceipts => Set<PurchaseReceipt>();
    public DbSet<PurchaseReceiptLine> PurchaseReceiptLines => Set<PurchaseReceiptLine>();
    public DbSet<StockItemInfo> StockItems => Set<StockItemInfo>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<SearchDocument> SearchDocuments => Set<SearchDocument>();
    public DbSet<SearchOutboxEntry> SearchOutbox => Set<SearchOutboxEntry>();
    public DbSet<SearchEngineOutboxEntry> SearchEngineOutbox => Set<SearchEngineOutboxEntry>();
    public DbSet<SearchTermStat> SearchTermStats => Set<SearchTermStat>();
    public DbSet<ProductImageVector> ProductImageVectors => Set<ProductImageVector>();

    /// <summary>ASP.NET Core Data Protection keys, shared by all app instances (cookies, antiforgery tokens).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Money columns: a fixed precision keeps every database provider consistent (no unbounded numeric).
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        if (Database.IsSqlServer())
            SqlServerModel.ConfigureConventions(configurationBuilder);
        else if (Database.IsMySql())
            MySqlModel.ConfigureConventions(configurationBuilder);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        ConfigureIdentityTables(builder);
        ConfigureCatalog(builder);
        ConfigureSeo(builder);
        ConfigureCart(builder);
        ConfigureOrders(builder);
        ConfigureCheckout(builder);
        ConfigurePhoneCodes(builder);
        ConfigureAddresses(builder);
        ConfigureStaff(builder);
        ConfigureCurrencies(builder);
        ConfigureInventory(builder);
        ConfigureStocktakes(builder);
        ConfigurePurchasing(builder);
        ConfigureReservations(builder);
        ConfigureSearch(builder);
        ConfigureContent(builder);
        ApplySoftDeleteQueryFilters(builder);
        if (Database.IsSqlServer())
            SqlServerModel.Adapt(builder);
        else if (Database.IsMySql())
            MySqlModel.Adapt(builder);
    }

    /// <summary>The SQL check that keeps the Kind column in sync with every <see cref="StockMovementKind"/> value.</summary>
    internal static string BuildStockMovementKindCheckSql() =>
        $"kind IN ({string.Join(", ", Enum.GetNames<StockMovementKind>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="StocktakeStatus"/> value.</summary>
    internal static string BuildStocktakeStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<StocktakeStatus>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="PurchaseReceiptStatus"/> value.</summary>
    internal static string BuildPurchaseReceiptStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<PurchaseReceiptStatus>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="StockReservationStatus"/> value.</summary>
    internal static string BuildReservationStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<StockReservationStatus>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="ReviewStatus"/> value.</summary>
    internal static string BuildReviewStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<ReviewStatus>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="PaymentStatus"/> value.</summary>
    internal static string BuildPaymentStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<PaymentStatus>().Select(n => $"'{n}'"))})";

    /// <summary>The SQL check that keeps the Status column in sync with every <see cref="OrderStatus"/> value.</summary>
    internal static string BuildOrderStatusCheckSql() =>
        $"status IN ({string.Join(", ", Enum.GetNames<OrderStatus>().Select(n => $"'{n}'"))})";

    /// <summary>
    /// Identity sets explicit PascalCase table names ("AspNetUsers") that the snake_case convention does not rename;
    /// in PostgreSQL those would need quoting in every hand-written query.
    /// </summary>
    private static void ConfigureIdentityTables(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.Property(u => u.DisplayName).HasMaxLength(100);
            e.Property(u => u.PreferredLocale).HasMaxLength(8);
            e.Property(u => u.PhoneNumber).HasMaxLength(20);
            // Accounts sign in with email OR phone: each must be unique when present.
            e.HasIndex(u => u.NormalizedEmail).HasDatabaseName("ux_users_normalized_email")
                .IsUnique().HasFilter("normalized_email IS NOT NULL");
            e.HasIndex(u => u.PhoneNumber).HasDatabaseName("ux_users_phone_number")
                .IsUnique().HasFilter("phone_number IS NOT NULL");
        });
        b.Entity<IdentityRole>().ToTable("roles");
        b.Entity<IdentityUserRole<string>>().ToTable("user_roles");
        b.Entity<IdentityUserClaim<string>>().ToTable("user_claims");
        b.Entity<IdentityUserLogin<string>>().ToTable("user_logins");
        b.Entity<IdentityUserToken<string>>().ToTable("user_tokens");
        b.Entity<IdentityRoleClaim<string>>().ToTable("role_claims");
    }

    private static void ConfigureCatalog(ModelBuilder b)
    {
        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique().HasFilter(NotDeletedFilter);
        });

        b.Entity<SubCategory>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.HasIndex(x => new { x.CategoryId, x.Slug }).IsUnique().HasFilter(NotDeletedFilter);
            e.HasOne(s => s.Category)
                .WithMany(c => c.SubCategories)
                .HasForeignKey(s => s.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProductGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.SubCategoryId, x.Name });
            e.HasOne(g => g.SubCategory)
                .WithMany(s => s.Groups)
                .HasForeignKey(g => g.SubCategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Product>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(300);
            e.Property(x => x.SKU).HasMaxLength(64);
            e.HasIndex(x => x.SKU).IsUnique().HasFilter(NotDeletedFilter);
            e.HasIndex(x => x.Name);
            // Special offers: the ones still running, and the expiry job.
            e.HasIndex(x => x.SaleEndsUtc);
            // Newest first (the home page's rail), read backwards: no sort of the whole catalogue for a dozen products.
            e.HasIndex(x => new { x.CreatedUtc, x.PublicNumber });
            e.HasOne(p => p.ProductGroup)
                .WithMany(pg => pg.Products)
                .HasForeignKey(p => p.ProductGroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProductImage>(e =>
        {
            e.Property(x => x.Url).HasMaxLength(2048);
            e.Property(x => x.Alt).HasMaxLength(300);
            e.OwnsMany(x => x.AltTranslations, t =>
            {
                t.ToTable("product_image_alt_translations");
                t.WithOwner().HasForeignKey("ProductImageId");
                t.HasKey("ProductImageId", nameof(ImageAltTranslation.Locale));
                t.Property(x => x.Locale).HasMaxLength(8);
                t.Property(x => x.Alt).HasMaxLength(300);
            });
            e.HasOne(i => i.Product)
                .WithMany(p => p.Images)
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.ImageUrl).HasMaxLength(2048);
            e.OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "category_translations", "CategoryId"));
        });
        b.Entity<SubCategory>().OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "sub_category_translations", "SubCategoryId"));

        b.Entity<LandingPage>(e =>
        {
            e.ToTable("landing_pages");
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.Intro).HasMaxLength(10_000);
            e.Property(x => x.MetaTitle).HasMaxLength(MetaTitleLength);
            e.Property(x => x.MetaDescription).HasMaxLength(MetaDescriptionLength);
            e.Property(x => x.Query).HasMaxLength(2000);
            e.HasIndex(x => x.Slug).IsUnique().HasFilter(NotDeletedFilter);
            e.OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "landing_page_translations", "LandingPageId"));
        });
        b.Entity<ProductGroup>().OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "product_group_translations", "ProductGroupId"));
        b.Entity<Brand>(e =>
        {
            e.ToTable("brands");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.LogoUrl).HasMaxLength(2048);
            e.HasIndex(x => x.Slug).IsUnique().HasFilter(NotDeletedFilter);
            e.OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "brand_translations", "BrandId"));
        });

        b.Entity<ProductVariant>(e =>
        {
            e.ToTable("product_variants");
            e.Property(x => x.Sku).HasMaxLength(64);
            e.HasIndex(x => x.Sku).IsUnique().HasFilter(NotDeletedFilter);
            e.HasIndex(x => x.ProductId);
            e.HasOne(v => v.Product)
                .WithMany(p => p.Variants)
                .HasForeignKey(v => v.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
            e.OwnsMany(x => x.Options, o =>
            {
                o.ToTable("product_variant_options");
                o.WithOwner().HasForeignKey("VariantId");
                o.HasKey("VariantId", nameof(VariantOption.SpecId));
                o.HasOne<ProductSpec>().WithMany().HasForeignKey(x => x.SpecId).OnDelete(DeleteBehavior.Restrict);
                o.HasOne<SpecOption>().WithMany().HasForeignKey(x => x.OptionId).OnDelete(DeleteBehavior.Restrict);
                // "Which variants are beige": the base of colour/size filters.
                o.HasIndex(x => x.OptionId);
            });
        });

        b.Entity<Category>().OwnsMany(x => x.TemplateSpecs, t => ConfigureTemplate(t, "category_template_specs", "CategoryId"));
        b.Entity<SubCategory>().OwnsMany(x => x.TemplateSpecs, t => ConfigureTemplate(t, "sub_category_template_specs", "SubCategoryId"));

        b.Entity<Product>(e =>
        {
            e.HasOne(p => p.Brand)
                .WithMany()
                .HasForeignKey(p => p.BrandId)
                .OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Slug).HasMaxLength(200);
            // Numbers are never reused, so the index ignores soft deletes on purpose.
            e.HasIndex(x => x.PublicNumber).IsUnique();
            e.OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "product_translations", "ProductId"));
        });

        ConfigureSpecs(b);
        ConfigureAssistant(b);
    }

    /// <summary>One row per item and language; the item's own columns hold the default language.</summary>
    private static void ConfigureTranslation<TOwner>(OwnedNavigationBuilder<TOwner, CatalogTranslation> t, string table, string ownerKey)
        where TOwner : class
    {
        t.ToTable(table);
        t.WithOwner().HasForeignKey(ownerKey);
        t.HasKey(ownerKey, nameof(CatalogTranslation.Locale));
        t.Property(x => x.Locale).HasMaxLength(8);
        t.Property(x => x.Name).HasMaxLength(300);
        t.Property(x => x.Slug).HasMaxLength(200);
        t.Property(x => x.MetaTitle).HasMaxLength(MetaTitleLength);
        t.Property(x => x.MetaDescription).HasMaxLength(MetaDescriptionLength);
        t.Property(x => x.Tags).HasMaxLength(TagsLength);
    }

    internal const int MetaTitleLength = 200;
    internal const int MetaDescriptionLength = 400;
    internal const int TagsLength = 500;

    private static void ConfigureSeo(ModelBuilder b)
    {
        b.Entity<Product>(e =>
        {
            e.Property(x => x.Gtin).HasMaxLength(14);
            e.Property(x => x.Mpn).HasMaxLength(70);
            e.Property(x => x.MetaTitle).HasMaxLength(MetaTitleLength);
            e.Property(x => x.MetaDescription).HasMaxLength(MetaDescriptionLength);
            e.Property(x => x.Tags).HasMaxLength(TagsLength);
            // Barcode scans and feeds look products up by GTIN.
            e.HasIndex(x => x.Gtin);
        });
        b.Entity<ProductVariant>(e =>
        {
            e.Property(x => x.Gtin).HasMaxLength(14);
            e.HasIndex(x => x.Gtin);
        });

        b.Entity<ProductVideo>(e =>
        {
            e.ToTable("product_videos");
            e.Property(x => x.Url).HasMaxLength(2048);
            e.Property(x => x.PosterUrl).HasMaxLength(2048);
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasIndex(x => x.ProductId);
            e.HasOne(v => v.Product)
                .WithMany(p => p.Videos)
                .HasForeignKey(v => v.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
            e.OwnsMany(x => x.TitleTranslations, t =>
            {
                t.ToTable("product_video_title_translations");
                t.WithOwner().HasForeignKey("ProductVideoId");
                t.HasKey("ProductVideoId", nameof(VideoTitleTranslation.Locale));
                t.Property(x => x.Locale).HasMaxLength(8);
                t.Property(x => x.Title).HasMaxLength(200);
            });
        });

        b.Entity<SearchSynonym>(e =>
        {
            e.ToTable("search_synonyms");
            e.Property(x => x.Locale).HasMaxLength(8);
            e.Property(x => x.Terms).HasMaxLength(1000);
            e.HasIndex(x => x.Locale);
        });

        b.Entity<Redirect>(e =>
        {
            e.ToTable("redirects");
            e.Property(x => x.FromPath).HasMaxLength(500);
            e.Property(x => x.ToPath).HasMaxLength(2048);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => x.FromPath).IsUnique().HasFilter(NotDeletedFilter);
        });
    }

    private static void ConfigureTemplate<TOwner>(OwnedNavigationBuilder<TOwner, TemplateSpec> t, string table, string ownerKey)
        where TOwner : class
    {
        t.ToTable(table);
        t.WithOwner().HasForeignKey(ownerKey);
        t.HasKey(ownerKey, nameof(TemplateSpec.SpecId));
        t.HasOne<ProductSpec>().WithMany().HasForeignKey(x => x.SpecId).OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureSpecs(ModelBuilder b)
    {
        b.Entity<ProductSpec>(e =>
        {
            e.ToTable("product_specs");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.GroupName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(32);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Better).HasConversion<string>().HasMaxLength(8);
            e.HasIndex(x => x.Code).IsUnique().HasFilter(NotDeletedFilter);
            e.OwnsMany(x => x.Translations, t =>
            {
                t.ToTable("product_spec_translations");
                t.WithOwner().HasForeignKey("SpecId");
                t.HasKey("SpecId", nameof(SpecTranslation.Locale));
                t.Property(x => x.Locale).HasMaxLength(8);
                t.Property(x => x.Name).HasMaxLength(200);
                t.Property(x => x.GroupName).HasMaxLength(200);
                t.Property(x => x.Unit).HasMaxLength(32);
            });
        });

        b.Entity<SpecOption>(e =>
        {
            e.ToTable("spec_options");
            e.Property(x => x.Code).HasMaxLength(64);
            e.Property(x => x.Value).HasMaxLength(200);
            e.HasIndex(x => new { x.SpecId, x.Code }).IsUnique().HasFilter(NotDeletedFilter);
            e.HasOne(o => o.Spec)
                .WithMany(a => a.Options)
                .HasForeignKey(o => o.SpecId)
                .OnDelete(DeleteBehavior.Cascade);
            e.OwnsMany(x => x.Translations, t =>
            {
                t.ToTable("spec_option_translations");
                t.WithOwner().HasForeignKey("OptionId");
                t.HasKey("OptionId", nameof(SpecOptionTranslation.Locale));
                t.Property(x => x.Locale).HasMaxLength(8);
                t.Property(x => x.Value).HasMaxLength(200);
            });
        });

        b.Entity<ProductSpecValue>(e =>
        {
            e.ToTable("product_spec_values");
            e.Property(x => x.TextValue).HasMaxLength(500);
            // Filter and facet lookups: "which products have option X / a number in this range for spec Y".
            e.HasIndex(x => new { x.ProductId, x.SpecId }).IsUnique().HasFilter(NotDeletedFilter);
            e.HasIndex(x => new { x.SpecId, x.OptionId });
            e.HasIndex(x => new { x.SpecId, x.NumberValue });
            e.HasOne(v => v.Product)
                .WithMany(p => p.SpecValues)
                .HasForeignKey(v => v.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(v => v.Spec)
                .WithMany()
                .HasForeignKey(v => v.SpecId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(v => v.Option)
                .WithMany()
                .HasForeignKey(v => v.OptionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureCurrencies(ModelBuilder b)
    {
        b.Entity<Currency>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(3);
            e.Property(x => x.Symbol).HasMaxLength(12);
            // Rates span many orders of magnitude (1 IRR = 0.0000005 USD): more scale than the money convention.
            e.Property(x => x.Rate).HasPrecision(28, 12);
            e.Property(x => x.RoundingStep).HasPrecision(18, 6);
            e.HasIndex(x => x.Code).IsUnique().HasFilter(NotDeletedFilter);
        });
        b.Entity<StoreBranding>(e =>
        {
            e.ToTable("store_branding");
            e.Property(x => x.PrimaryColor).HasMaxLength(7);
            e.Property(x => x.Corners).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Font).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.HomeLayout).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.LogoUrl).HasMaxLength(2048);
            e.Property(x => x.HeroImageUrl).HasMaxLength(2048);
        });
        b.Entity<StoreSettings>(e =>
        {
            e.ToTable("store_settings");
            e.Property(x => x.Name).HasMaxLength(Domain.Settings.StoreSettings.NameMaxLength);
            e.Property(x => x.ContactEmail).HasMaxLength(Domain.Settings.StoreSettings.EmailMaxLength);
            e.Property(x => x.ContactPhone).HasMaxLength(Domain.Settings.StoreSettings.PhoneMaxLength);
            e.Property(x => x.Address).HasMaxLength(Domain.Settings.StoreSettings.AddressMaxLength);
            e.Property(x => x.TimeZone).HasMaxLength(Domain.Settings.StoreSettings.TimeZoneMaxLength);
            e.Property(x => x.DisabledLogins).HasMaxLength(Domain.Settings.StoreSettings.KeysMaxLength);
            e.Property(x => x.DisabledGateways).HasMaxLength(Domain.Settings.StoreSettings.KeysMaxLength);
            e.Property(x => x.DisabledFeeds).HasMaxLength(Domain.Settings.StoreSettings.KeysMaxLength);
            e.Property(x => x.GtmId).HasMaxLength(20);
            e.Property(x => x.Ga4Id).HasMaxLength(20);
            e.Property(x => x.MetaPixelId).HasMaxLength(20);
            e.Property(x => x.MatomoUrl).HasMaxLength(Application.Settings.MarketingTagRules.MatomoUrlMaxLength);
            e.Property(x => x.GoogleSiteVerification).HasMaxLength(Application.Settings.SiteVerificationRules.MaxLength);
            e.Property(x => x.BingSiteVerification).HasMaxLength(Application.Settings.SiteVerificationRules.MaxLength);
            e.Property(x => x.MatomoSiteId).HasMaxLength(6);
        });
        b.Entity<Domain.Analytics.VisitCount>(e =>
        {
            // Counters only (no personal data); PageViewService adds to them with one INSERT … ON CONFLICT.
            e.ToTable("visit_counts");
            e.HasKey(x => new { x.Day, x.Kind, x.Target });
            e.Property(x => x.Kind).HasMaxLength(8);
            e.Property(x => x.Target).HasMaxLength(Domain.Analytics.VisitCount.TargetMaxLength);
        });
        b.Entity<Domain.Analytics.NotFoundHit>(e =>
        {
            // The 404 report: one row per address, added to with INSERT … ON CONFLICT (NotFoundLog); no visitor data.
            e.ToTable("not_found_hits");
            e.HasKey(x => x.Path);
            e.Property(x => x.Path).HasMaxLength(Domain.Analytics.NotFoundHit.PathMaxLength);
            e.Property(x => x.LastReferrer).HasMaxLength(Domain.Analytics.NotFoundHit.PathMaxLength);
            e.HasIndex(x => x.LastSeenUtc);
        });
        b.Entity<TrustBadge>(e =>
        {
            e.ToTable("trust_badges");
            e.Property(x => x.Name).HasMaxLength(TrustBadge.NameMaxLength);
            e.Property(x => x.LinkUrl).HasMaxLength(TrustBadge.UrlMaxLength);
            e.Property(x => x.ImageUrl).HasMaxLength(TrustBadge.UrlMaxLength);
        });
        b.Entity<TaxSettings>(e =>
        {
            e.ToTable("tax_settings");
            e.Property(x => x.Rate).HasPrecision(5, 2);
        });
        b.Entity<SalesSettings>(e =>
        {
            e.ToTable("sales_settings");
            e.Property(x => x.SellerName).HasMaxLength(200);
            e.Property(x => x.SellerAddress).HasMaxLength(500);
            e.Property(x => x.SellerTaxNumber).HasMaxLength(100);
            e.Property(x => x.InvoiceNote).HasMaxLength(500);
        });
        b.Entity<LocaleCurrency>(e =>
        {
            e.HasKey(x => x.Locale);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.Property(x => x.CurrencyCode).HasMaxLength(3);
        });
    }

    private static void ConfigureCart(ModelBuilder b)
    {
        b.Entity<Cart>(e =>
        {
            e.HasIndex(x => x.CustomerId).IsUnique().HasFilter(NotDeletedFilter);
            e.Property(x => x.CustomerId).HasMaxLength(450);
            e.Property(x => x.GuestTokenHash).HasMaxLength(64);
            e.HasIndex(x => x.GuestTokenHash).IsUnique().HasFilter(NotDeletedFilter);
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(c => c.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CartItem>(e =>
        {
            e.HasIndex(x => new { x.CartId, x.ItemId }).IsUnique().HasFilter(NotDeletedFilter);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(i => i.VariantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.Cart)
                .WithMany(c => c.Items)
                .HasForeignKey(i => i.CartId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.Product)
                .WithMany()
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigurePhoneCodes(ModelBuilder b)
    {
        b.Entity<PhoneVerificationCode>(e =>
        {
            e.Property(c => c.PhoneNumber).HasMaxLength(20);
            e.Property(c => c.Purpose).HasConversion<string>().HasMaxLength(16);
            e.Property(c => c.UserId).HasMaxLength(450);
            e.Property(c => c.CodeHash).HasMaxLength(64);
            e.Property(c => c.Salt).HasMaxLength(32);
            // Every lookup is "latest codes for this number".
            e.HasIndex(c => new { c.PhoneNumber, c.Purpose, c.CreatedUtc });
        });
    }

    private static void ConfigureAddresses(ModelBuilder b)
    {
        b.Entity<CustomerAddress>(e =>
        {
            e.ToTable("customer_addresses");
            e.Property(a => a.CustomerId).HasMaxLength(450);
            e.Property(a => a.Label).HasMaxLength(50);
            e.Property(a => a.RecipientName).HasMaxLength(100);
            e.Property(a => a.PhoneNumber).HasMaxLength(20);
            e.Property(a => a.CountryCode).HasMaxLength(2).IsFixedLength();
            e.Property(a => a.Region).HasMaxLength(100);
            e.Property(a => a.City).HasMaxLength(100);
            e.Property(a => a.Line1).HasMaxLength(300);
            e.Property(a => a.Line2).HasMaxLength(300);
            e.Property(a => a.PostalCode).HasMaxLength(20);
            e.HasIndex(a => a.CustomerId);
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(a => a.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WishlistItem>(e =>
        {
            e.ToTable("wishlist_items");
            e.HasKey(w => new { w.CustomerId, w.ProductId });
            e.Property(w => w.CustomerId).HasMaxLength(450);
            e.HasOne<AppUser>().WithMany().HasForeignKey(w => w.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Product>().WithMany().HasForeignKey(w => w.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.Property(w => w.SeenPrice).HasPrecision(18, 2);
        });

        b.Entity<WishlistAlert>(e =>
        {
            e.ToTable("wishlist_alerts");
            e.HasKey(a => a.CustomerId);
            e.Property(a => a.CustomerId).HasMaxLength(450);
            e.Property(a => a.Locale).HasMaxLength(8);
            e.HasOne<AppUser>().WithMany().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<NewsletterSubscriber>(e =>
        {
            e.ToTable("newsletter_subscribers");
            e.Property(x => x.Email).HasMaxLength(NewsletterSubscriber.EmailMaxLength);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Email).IsUnique().HasFilter(NotDeletedFilter);
            e.HasIndex(x => new { x.Status, x.CreatedUtc });
        });

        b.Entity<ContactMessage>(e =>
        {
            e.ToTable("contact_messages");
            e.Property(x => x.Name).HasMaxLength(ContactMessage.NameMaxLength);
            e.Property(x => x.Email).HasMaxLength(NewsletterSubscriber.EmailMaxLength);
            e.Property(x => x.PhoneNumber).HasMaxLength(32);
            e.Property(x => x.Subject).HasMaxLength(ContactMessage.SubjectMaxLength);
            e.Property(x => x.Body).HasMaxLength(ContactMessage.BodyMaxLength);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.Property(x => x.CustomerId).HasMaxLength(450);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.Status, x.CreatedUtc });
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.Email);
            // Personal data: erased with the account (the service also erases messages sent with the same email).
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Replies).WithOne().HasForeignKey(r => r.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ContactReply>(e =>
        {
            e.ToTable("contact_replies");
            e.Property(x => x.Body).HasMaxLength(ContactMessage.BodyMaxLength);
            e.Property(x => x.StaffUserId).HasMaxLength(450);
            e.HasIndex(x => new { x.MessageId, x.CreatedUtc });
        });

        b.Entity<ProductReview>(e =>
        {
            e.ToTable("product_reviews", tb =>
            {
                tb.HasCheckConstraint("CK_ProductReviews_Status", BuildReviewStatusCheckSql());
                tb.HasCheckConstraint("CK_ProductReviews_Rating", "rating BETWEEN 1 AND 5");
            });
            e.Property(r => r.CustomerId).HasMaxLength(450);
            e.Property(r => r.AuthorName).HasMaxLength(60);
            e.Property(r => r.Title).HasMaxLength(120);
            e.Property(r => r.Body).HasMaxLength(2000);
            e.Property(r => r.Locale).HasMaxLength(8);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(r => r.ModeratedBy).HasMaxLength(450);
            // One review per customer and product.
            e.HasIndex(r => new { r.ProductId, r.CustomerId }).IsUnique().HasFilter(NotDeletedFilter);
            // The product page lists approved reviews; the moderation queue lists by status.
            e.HasIndex(r => new { r.ProductId, r.Status });
            e.HasIndex(r => new { r.Status, r.CreatedUtc });
            e.HasIndex(r => r.CustomerId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Product>().WithMany().HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CompareItem>(e =>
        {
            e.ToTable("compare_items");
            e.HasKey(c => new { c.CustomerId, c.ProductId });
            e.Property(c => c.CustomerId).HasMaxLength(450);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Product>().WithMany().HasForeignKey(c => c.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureStaff(ModelBuilder b)
    {
        b.Entity<StaffInvitation>(e =>
        {
            e.ToTable("staff_invitations");
            e.Property(i => i.Email).HasMaxLength(254);
            e.Property(i => i.NormalizedEmail).HasMaxLength(254);
            e.Property(i => i.PhoneNumber).HasMaxLength(20);
            e.Property(i => i.Roles).HasMaxLength(200);
            e.Property(i => i.InvitedByUserId).HasMaxLength(450);
            e.Property(i => i.AcceptedByUserId).HasMaxLength(450);
            e.Ignore(i => i.RoleList);
            // Lookups are "open invitation for this email / phone".
            e.HasIndex(i => i.NormalizedEmail);
            e.HasIndex(i => i.PhoneNumber);
            e.HasOne<AppUser>().WithMany().HasForeignKey(i => i.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_entries");
            e.Property(a => a.ActorUserId).HasMaxLength(450);
            e.Property(a => a.Action).HasConversion<string>().HasMaxLength(16);
            e.Property(a => a.EntityType).HasMaxLength(100);
            e.Property(a => a.EntityId).HasMaxLength(200);
            e.Property(a => a.Label).HasMaxLength(250);
            e.Property(a => a.Request).HasMaxLength(300);
            e.HasIndex(a => a.CreatedUtc);
            e.HasIndex(a => new { a.EntityType, a.EntityId });
            e.HasIndex(a => a.ActorUserId);
        });

        b.Entity<StaffAuditEntry>(e =>
        {
            e.ToTable("staff_audit_entries");
            e.Property(a => a.ActorUserId).HasMaxLength(450);
            e.Property(a => a.TargetUserId).HasMaxLength(450);
            e.Property(a => a.TargetIdentifier).HasMaxLength(254);
            e.Property(a => a.Details).HasMaxLength(300);
            e.Property(a => a.Action).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(a => a.CreatedUtc);
        });
    }

    private static void ConfigureInventory(ModelBuilder b)
    {
        b.Entity<Warehouse>(e =>
        {
            e.ToTable("warehouses");
            e.Property(w => w.Code).HasMaxLength(64);
            e.Property(w => w.Name).HasMaxLength(100);
            e.Property(w => w.Address).HasMaxLength(300);
            e.HasIndex(w => w.Code).IsUnique().HasFilter(NotDeletedFilter);
        });

        b.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements", tb => tb.HasCheckConstraint(StockMovementKindCheckConstraintName,
                BuildStockMovementKindCheckSql()));
            e.Property(m => m.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.Reference).HasMaxLength(100);
            e.Property(m => m.Note).HasMaxLength(500);
            e.Property(m => m.UserId).HasMaxLength(450);
            e.Property(m => m.UnitCost).HasPrecision(18, 4);
            // The ledger of one item, of one warehouse, and the latest lines overall.
            e.HasIndex(m => new { m.ItemId, m.CreatedUtc });
            e.HasIndex(m => new { m.WarehouseId, m.CreatedUtc });
            e.HasIndex(m => m.CreatedUtc);
            e.HasIndex(m => m.TransferId);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(m => m.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(m => m.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StockLevel>(e =>
        {
            e.ToTable("stock_levels", tb => tb.HasCheckConstraint("CK_StockLevels_Quantity", "quantity >= 0"));
            // Keyed by the item (variant id, else product id): a nullable variant column could not be part of a key.
            e.HasKey(l => new { l.WarehouseId, l.ItemId });
            e.HasIndex(l => l.ItemId);
            e.HasIndex(l => l.ProductId);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(l => l.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureStocktakes(ModelBuilder b)
    {
        b.Entity<Stocktake>(e =>
        {
            e.ToTable("stocktakes", tb => tb.HasCheckConstraint("CK_Stocktakes_Status", BuildStocktakeStatusCheckSql()));
            e.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(s => s.Note).HasMaxLength(500);
            e.Property(s => s.OpenedByUserId).HasMaxLength(450);
            e.Property(s => s.ClosedByUserId).HasMaxLength(450);
            // Numbers are never reused, so the index ignores soft deletes on purpose.
            e.HasIndex(s => s.Number).IsUnique();
            // At most one open stocktake per warehouse.
            e.HasIndex(s => s.WarehouseId).IsUnique().HasFilter("status = 'Open' AND is_deleted = false");
            e.HasOne<Warehouse>().WithMany().HasForeignKey(s => s.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(s => s.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(s => s.Lines).WithOne().HasForeignKey(l => l.StocktakeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<StocktakeLine>(e =>
        {
            e.ToTable("stocktake_lines");
            e.HasKey(l => new { l.StocktakeId, l.ItemId });
            e.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>Costs keep four decimals: an average of several purchases is rarely a whole cent.</summary>
    private static void ConfigurePurchasing(ModelBuilder b)
    {
        b.Entity<Supplier>(e =>
        {
            e.ToTable("suppliers");
            e.Property(s => s.Name).HasMaxLength(150);
            e.Property(s => s.ContactName).HasMaxLength(150);
            e.Property(s => s.Phone).HasMaxLength(30);
            e.Property(s => s.Email).HasMaxLength(254);
            e.Property(s => s.Address).HasMaxLength(300);
            e.Property(s => s.Note).HasMaxLength(500);
            e.HasIndex(s => s.Name);
        });

        b.Entity<PurchaseReceipt>(e =>
        {
            e.ToTable("purchase_receipts", tb => tb.HasCheckConstraint("CK_PurchaseReceipts_Status", BuildPurchaseReceiptStatusCheckSql()));
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(p => p.SupplierReference).HasMaxLength(100);
            e.Property(p => p.Note).HasMaxLength(500);
            e.Property(p => p.Currency).HasMaxLength(3);
            e.Property(p => p.CreatedByUserId).HasMaxLength(450);
            e.Property(p => p.ClosedByUserId).HasMaxLength(450);
            // Numbers are never reused, so the index ignores soft deletes on purpose.
            e.HasIndex(p => p.Number).IsUnique();
            e.HasIndex(p => p.SupplierId);
            e.HasOne<Supplier>().WithMany().HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(p => p.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(p => p.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(p => p.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(p => p.Lines).WithOne().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PurchaseReceiptLine>(e =>
        {
            e.ToTable("purchase_receipt_lines", tb => tb.HasCheckConstraint("CK_PurchaseReceiptLines_Values", "quantity > 0 AND unit_cost >= 0"));
            e.HasKey(l => new { l.ReceiptId, l.ItemId });
            e.Property(l => l.UnitCost).HasPrecision(18, 4);
            e.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StockItemInfo>(e =>
        {
            e.ToTable("stock_items", tb => tb.HasCheckConstraint("CK_StockItems_Values", "(average_cost IS NULL OR average_cost >= 0) AND (minimum_stock IS NULL OR minimum_stock >= 0)"));
            e.HasKey(i => i.ItemId);
            e.Property(i => i.AverageCost).HasPrecision(18, 4);
            e.HasIndex(i => i.ProductId);
            e.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(i => i.VariantId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureContent(ModelBuilder b)
    {
        b.Entity<ContentPage>(e =>
        {
            e.ToTable("content_pages");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Summary).HasMaxLength(1000);
            e.Property(x => x.Body).HasMaxLength(100_000);
            e.Property(x => x.MetaTitle).HasMaxLength(MetaTitleLength);
            e.Property(x => x.MetaDescription).HasMaxLength(MetaDescriptionLength);
            e.Property(x => x.Tags).HasMaxLength(TagsLength);
            e.Property(x => x.CoverImageUrl).HasMaxLength(2048);
            e.Property(x => x.AuthorName).HasMaxLength(100);
            e.Property(x => x.RelatedProducts).HasMaxLength(500);
            e.HasIndex(x => new { x.Kind, x.Slug }).IsUnique().HasFilter(NotDeletedFilter);
            e.Property(x => x.Legal).HasConversion<string>().HasMaxLength(16);
            // One page per legal role.
            e.HasIndex(x => x.Legal).IsUnique().HasFilter("legal IS NOT NULL AND " + NotDeletedFilter);
            // The blog lists published posts, newest first.
            e.HasIndex(x => new { x.Kind, x.IsPublished, x.PublishedUtc });
            e.OwnsMany(x => x.Translations, t =>
            {
                t.ToTable("content_page_translations");
                t.WithOwner().HasForeignKey("ContentPageId");
                t.HasKey("ContentPageId", nameof(ContentTranslation.Locale));
                t.Property(x => x.Locale).HasMaxLength(8);
                t.Property(x => x.Title).HasMaxLength(300);
                t.Property(x => x.Slug).HasMaxLength(200);
                t.Property(x => x.Summary).HasMaxLength(1000);
                t.Property(x => x.Body).HasMaxLength(100_000);
                t.Property(x => x.MetaTitle).HasMaxLength(MetaTitleLength);
                t.Property(x => x.MetaDescription).HasMaxLength(MetaDescriptionLength);
                t.Property(x => x.Tags).HasMaxLength(TagsLength);
            });
        });
    }

    private static void ConfigureReservations(ModelBuilder b)
    {
        b.Entity<StockReservation>(e =>
        {
            e.ToTable("stock_reservations", tb =>
            {
                tb.HasCheckConstraint("CK_StockReservations_Status", BuildReservationStatusCheckSql());
                tb.HasCheckConstraint("CK_StockReservations_Quantity", "quantity > 0");
            });
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(r => r.Reference).HasMaxLength(100);
            e.HasIndex(r => r.Reference);
            // The expiry job looks for active reservations whose time ran out.
            e.HasIndex(r => new { r.Status, r.ExpiresUtc });
            e.HasIndex(r => r.ItemId);
            e.HasOne<Product>().WithMany().HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(r => r.VariantId).OnDelete(DeleteBehavior.Restrict);
        });

        // Reserved is a count of held units: never below zero.
        b.Entity<Product>().ToTable(tb => tb.HasCheckConstraint("CK_Products_Reserved", "reserved >= 0"));
        b.Entity<ProductVariant>().ToTable(tb => tb.HasCheckConstraint("CK_ProductVariants_Reserved", "reserved >= 0"));
    }

    /// <summary>
    /// The search tables. On PostgreSQL the documents table also has a generated full-text column and GIN indexes,
    /// added in its migration (provider-specific SQL stays in the provider's migrations).
    /// </summary>
    private static void ConfigureSearch(ModelBuilder b)
    {
        b.Entity<SearchDocument>(e =>
        {
            e.ToTable("search_documents");
            e.HasKey(d => new { d.ProductId, d.Locale });
            e.Property(d => d.Locale).HasMaxLength(10);
            e.Property(d => d.Title).HasMaxLength(500);
            e.Property(d => d.Keywords).HasMaxLength(2000);
            e.Property(d => d.Details).HasMaxLength(4000);
            e.Property(d => d.Codes).HasMaxLength(4000);
            e.Property(d => d.Description).HasMaxLength(4000);
            e.HasIndex(d => d.Locale);
            e.HasOne<Product>().WithMany().HasForeignKey(d => d.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SearchOutboxEntry>(e =>
        {
            e.ToTable("search_outbox");
            e.Property(o => o.Target).HasConversion<string>().HasMaxLength(16);
        });

        b.Entity<SearchEngineOutboxEntry>(e => e.ToTable("search_engine_outbox"));

        b.Entity<ProductImageVector>(e =>
        {
            // Image search: no foreign key, so removing an image never waits on this table; ImageVectorService drops
            // the rows of images that are gone and of an older model.
            e.ToTable("product_image_vectors");
            e.HasKey(v => v.ProductImageId);
            e.Property(v => v.Model).HasMaxLength(ProductImageVector.ModelMaxLength);
        });

        b.Entity<SearchTermStat>(e =>
        {
            e.ToTable("search_term_stats");
            e.HasKey(t => new { t.Locale, t.Term });
            e.Property(t => t.Locale).HasMaxLength(10);
            e.Property(t => t.Term).HasMaxLength(100);
            e.HasIndex(t => new { t.Locale, t.Searches });
        });
    }

    private static void ConfigureOrders(ModelBuilder b)
    {
        b.Entity<Order>(e =>
        {
            // Orders are financial records: deleting a user must never delete their orders. Guests order without one.
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(o => o.CustomerId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CustomerId, x.OrderedUtc });
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.Status, x.PaymentDueUtc });

            e.Property(o => o.Status)
                .HasConversion<string>()
                .HasMaxLength(32);
            e.Property(o => o.Locale).HasMaxLength(8);
            e.Property(o => o.Email).HasMaxLength(256);
            e.Property(o => o.RecipientName).HasMaxLength(100);
            e.Property(o => o.PhoneNumber).HasMaxLength(32);
            e.Property(o => o.CountryCode).HasMaxLength(2);
            e.Property(o => o.Region).HasMaxLength(100);
            e.Property(o => o.City).HasMaxLength(100);
            e.Property(o => o.Line1).HasMaxLength(300);
            e.Property(o => o.Line2).HasMaxLength(300);
            e.Property(o => o.PostalCode).HasMaxLength(20);
            e.Property(o => o.Note).HasMaxLength(1000);
            e.Property(o => o.ShippingMethodName).HasMaxLength(300);
            e.Property(o => o.DiscountCodeText).HasMaxLength(40);
            e.Property(o => o.TrackingCarrier).HasMaxLength(100);
            e.Property(o => o.TrackingCode).HasMaxLength(100);
            e.HasIndex(x => x.OrderedUtc);
            e.Property(o => o.Currency).HasMaxLength(3);
            e.Property(o => o.ExchangeRate).HasPrecision(28, 12);
            e.Property(o => o.TaxRate).HasPrecision(5, 2);
            // Where the buyer came from (utm_* and referring host, first and last touch); not personal data.
            foreach (var name in new[] { nameof(Order.FirstSource), nameof(Order.FirstMedium), nameof(Order.FirstCampaign), nameof(Order.FirstReferrer),
                         nameof(Order.LastSource), nameof(Order.LastMedium), nameof(Order.LastCampaign), nameof(Order.LastReferrer) })
                e.Property<string?>(name).HasMaxLength(Application.Analytics.Attribution.MaxLength);
            e.Property(o => o.FirstChannel).HasConversion<string>().HasMaxLength(16);
            e.Property(o => o.LastChannel).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.LastChannel, x.OrderedUtc });
            // Snapshots: the method or code may be deleted later; the order keeps its copy.
            e.HasOne<ShippingMethod>().WithMany().HasForeignKey(o => o.ShippingMethodId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<DiscountCode>().WithMany().HasForeignKey(o => o.DiscountCodeId).OnDelete(DeleteBehavior.SetNull);

            e.ToTable(tb => tb.HasCheckConstraint(OrderStatusCheckConstraintName, BuildOrderStatusCheckSql()));
        });

        b.Entity<OrderItem>(e =>
        {
            e.Property(x => x.ProductName).HasMaxLength(300);
            e.Property(x => x.Sku).HasMaxLength(64);
            e.Property(x => x.VariantLabel).HasMaxLength(300);
            e.HasOne(i => i.Order)
                .WithMany(o => o.Items)
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            // ProductName/UnitPrice are snapshots; the FK only guarantees the product existed.
            e.HasOne<Product>()
                .WithMany()
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureCheckout(ModelBuilder b)
    {
        b.Entity<PushSubscription>(e =>
        {
            e.ToTable("push_subscriptions");
            e.Property(x => x.CustomerId).HasMaxLength(450);
            e.Property(x => x.Endpoint).HasMaxLength(2048);
            e.Property(x => x.P256dh).HasMaxLength(200);
            e.Property(x => x.Auth).HasMaxLength(200);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => x.CustomerId);
            // Personal data: gone with the account.
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoices");
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.OrderId).IsUnique();
            e.Property(x => x.SellerName).HasMaxLength(200);
            e.Property(x => x.SellerAddress).HasMaxLength(500);
            e.Property(x => x.SellerTaxNumber).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            // Invoices are financial records: an order with an invoice is never deleted.
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ReturnRequest>(e =>
        {
            e.ToTable("return_requests");
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.OrderId);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.Answer).HasMaxLength(1000);
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ReturnRequestId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ReturnLine>(e =>
        {
            e.ToTable("return_lines");
            e.HasOne<OrderItem>().WithMany().HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Refund>(e =>
        {
            e.ToTable("refunds");
            e.HasIndex(x => x.OrderId);
            e.Property(x => x.Method).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ActorUserId).HasMaxLength(450);
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ReturnRequest>().WithMany().HasForeignKey(x => x.ReturnRequestId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.GatewayReference).HasMaxLength(200);
            e.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CreditNote>(e =>
        {
            e.ToTable("credit_notes");
            e.HasIndex(x => x.Number).IsUnique();
            // One credit note per refund (a second issuer finds it taken).
            e.HasIndex(x => x.RefundId).IsUnique();
            e.HasIndex(x => x.OrderId);
            e.Property(x => x.SellerName).HasMaxLength(200);
            e.Property(x => x.SellerAddress).HasMaxLength(500);
            e.Property(x => x.SellerTaxNumber).HasMaxLength(100);
            // Financial records: never deleted with what they document.
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Refund>().WithMany().HasForeignKey(x => x.RefundId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LedgerAccount>(e =>
        {
            e.ToTable("ledger_accounts");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SystemRole).HasMaxLength(40);
            e.HasIndex(x => x.Code).IsUnique().HasFilter(NotDeletedFilter);
            e.HasIndex(x => x.SystemRole).IsUnique().HasFilter("system_role IS NOT NULL");
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<JournalEntry>(e =>
        {
            e.ToTable("journal_entries");
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.SourceKey).HasMaxLength(100);
            e.Property(x => x.ActorUserId).HasMaxLength(450);
            // One unbroken sequence of posted numbers; each source booked at most once.
            e.HasIndex(x => x.Number).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => x.SourceKey).IsUnique().HasFilter("source_key IS NOT NULL");
            e.Property(x => x.SourceType).HasMaxLength(20);
            e.HasIndex(x => new { x.SourceType, x.SourceId });
            e.HasIndex(x => x.Date);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.EntryId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<JournalLine>(e =>
        {
            e.ToTable("journal_lines");
            e.Property(x => x.Memo).HasMaxLength(300);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.ExchangeRate).HasPrecision(28, 12);
            e.HasIndex(x => new { x.EntryId, x.LineNumber });
            e.HasIndex(x => x.AccountId);
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AccountingSettings>(e => e.ToTable("accounting_settings"));
        b.Entity<CashTransaction>(e =>
        {
            e.ToTable("cash_transactions");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Party).HasMaxLength(200);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.ActorUserId).HasMaxLength(450);
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.EntryId).IsUnique();
            e.HasIndex(x => x.MoneyAccountId);
            e.HasIndex(x => x.CounterAccountId);
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.CounterAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Payment>(e =>
        {
            e.ToTable("payments", tb => tb.HasCheckConstraint(PaymentStatusCheckConstraintName, BuildPaymentStatusCheckSql()));
            e.Property(x => x.Gateway).HasMaxLength(32);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Locale).HasMaxLength(10);
            e.Property(x => x.Reference).HasMaxLength(200);
            e.Property(x => x.TransactionId).HasMaxLength(200);
            e.Property(x => x.CardMask).HasMaxLength(32);
            e.Property(x => x.Failure).HasMaxLength(200);
            e.HasIndex(x => x.OrderId);
            e.HasIndex(x => new { x.Status, x.StartedUtc });
            e.HasIndex(x => new { x.Gateway, x.Reference });
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OrderEvent>(e =>
        {
            e.ToTable("order_events");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.ActorUserId).HasMaxLength(450);
            e.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.OrderId, x.CreatedUtc });
        });
        b.Entity<ShippingMethod>(e =>
        {
            e.ToTable("shipping_methods");
            e.Property(x => x.Name).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Countries).HasMaxLength(500);
            e.Property(x => x.CostPerKg).HasPrecision(18, 2);
            e.Ignore(x => x.CountryList);
            e.OwnsMany(x => x.Translations, t => ConfigureTranslation(t, "shipping_method_translations", "ShippingMethodId"));
        });
        b.Entity<DiscountCode>(e =>
        {
            e.ToTable("discount_codes");
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasIndex(x => x.Code).IsUnique().HasFilter(NotDeletedFilter);
        });
    }

    /// <summary>The AI assistant: conversations (personal data, deleted after some weeks), daily counts and the shop's texts.</summary>
    private static void ConfigureAssistant(ModelBuilder b)
    {
        b.Entity<AssistantConversation>(e =>
        {
            e.ToTable("assistant_conversations");
            e.Property(x => x.CustomerId).HasMaxLength(450);
            e.Property(x => x.GuestTokenHash).HasMaxLength(64);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.HasIndex(x => new { x.CustomerId, x.LastMessageUtc });
            e.HasIndex(x => x.GuestTokenHash);
            // What is due for deleting, some weeks after the last word.
            e.HasIndex(x => x.LastMessageUtc);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AssistantMessage>(e =>
        {
            e.ToTable("assistant_messages");
            e.Property(x => x.Body).HasMaxLength(AssistantMessage.BodyMaxLength);
            e.Property(x => x.Products).HasMaxLength(AssistantMessage.ProductsMaxLength);
            e.HasIndex(x => new { x.ConversationId, x.Number }).IsUnique();
            e.HasIndex(x => x.CreatedUtc);
            e.HasOne<AssistantConversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AssistantDay>(e =>
        {
            // Counts only (no personal data): they outlive the conversations.
            e.ToTable("assistant_days");
            e.HasKey(x => x.Day);
        });
        b.Entity<AssistantText>(e =>
        {
            e.ToTable("assistant_texts");
            e.HasKey(x => x.Locale);
            e.Property(x => x.Locale).HasMaxLength(8);
            e.Property(x => x.Greeting).HasMaxLength(AssistantText.GreetingMaxLength);
            e.Property(x => x.Knowledge).HasMaxLength(AssistantText.KnowledgeMaxLength);
        });
    }

    private static void ApplySoftDeleteQueryFilters(ModelBuilder b)
    {
        foreach (var entityType in b.Model.GetEntityTypes())
        {
            if (!typeof(BaseEntity).IsAssignableFrom(entityType.ClrType) || entityType.BaseType is not null)
                continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var body = Expression.Not(Expression.Property(parameter, nameof(BaseEntity.IsDeleted)));
            entityType.SetQueryFilter(Expression.Lambda(body, parameter));
        }
    }
}
