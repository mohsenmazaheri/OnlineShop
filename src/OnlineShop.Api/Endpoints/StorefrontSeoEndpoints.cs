using Microsoft.Extensions.Options;
using OnlineShop.Api.Common;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Seo;

namespace OnlineShop.Api.Endpoints;

/// <summary>Sitemap data, landing pages and address checks (the storefront's SEO pages, phases 6f and 11d).</summary>
public static class StorefrontSeoEndpoints
{
    public static IEndpointRouteBuilder MapStorefrontSeoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/catalog/sitemap", async (SitemapService sitemap, CancellationToken ct) => TypedResults.Ok(await sitemap.PartsAsync(ct)))
            .WithTags("Storefront")
            .WithName("GetSitemapParts")
            .WithSummary("How many sitemaps the products need, and which kinds have no pages (the sitemap index lists the rest).");

        app.MapGet("/api/v1/catalog/offer-terms", async (OfferTermsService terms, CancellationToken ct) => TypedResults.Ok(await terms.GetAsync(ct)))
            .WithTags("Storefront")
            .WithName("GetOfferTerms")
            .WithSummary("The delivery methods and return window every offer promises (product structured data).");

        app.MapGet("/api/v1/catalog/sitemap/{kind}", async (SitemapKind kind, int? page, SitemapService sitemap, CancellationToken ct) =>
                TypedResults.Ok(await sitemap.ListAsync(kind, page ?? 1, ct)))
            .WithTags("Storefront")
            .WithName("GetSitemapEntries")
            .WithSummary("The pages of one sitemap (Products, Categories, Brands, Landing) with their address in every translated language; products by page (from 1).");

        app.MapGet("/api/v1/catalog/landing/{slug}", async (string slug, string? locale, LandingPageService pages, IOptions<StoreOptions> store, CancellationToken ct) =>
                (await pages.GetAsync(slug, store.Value.ContentLocale(locale), ct)).ToHttpResult())
            .WithTags("Storefront")
            .WithName("GetLandingPage")
            .WithSummary("A published landing page by its slug (any language), in the requested language, with its fixed browse query.")
            .Produces<LandingPageContent>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/v1/catalog/path-status", async (string? path, int? page, PublicPathService paths, CancellationToken ct) => TypedResults.Ok(await paths.FindAsync(path, page, ct)))
            .WithTags("Storefront")
            .WithName("GetPathStatus")
            .WithSummary("Whether a storefront address after the locale (c/{category}[/{sub}], b/{brand}, l/{slug}, blog/{slug} or a content page slug) exists, and for a product listing whether it reaches page (from 2 on); the web answers 404 when not.");

        var admin = app.MapGroup("/api/v1/admin/landing-pages").WithTags("Admin: content")
            .RequireAuthorization(Permissions.Policy(Permissions.ContentManage));
        admin.MapGet("/", async (LandingPageService pages, CancellationToken ct) => TypedResults.Ok(await pages.ListAsync(ct)))
            .WithName("ListLandingPages").WithSummary("Every landing page with its texts in each shop language.");
        admin.MapPost("/", async (SaveLandingPageRequest request, LandingPageService pages, CancellationToken ct) => (await pages.CreateAsync(request, ct)).ToHttpResult())
            .Validate<SaveLandingPageRequest>()
            .WithName("CreateLandingPage").WithSummary("Create a landing page (the query may be a listing's address).")
            .Produces<LandingPageView>();
        admin.MapPut("/{id:guid}", async (Guid id, SaveLandingPageRequest request, LandingPageService pages, CancellationToken ct) =>
                (await pages.UpdateAsync(id, request, ct)).ToHttpResult())
            .Validate<SaveLandingPageRequest>()
            .WithName("UpdateLandingPage").WithSummary("Change a landing page.")
            .Produces<LandingPageView>();
        admin.MapDelete("/{id:guid}", async (Guid id, LandingPageService pages, CancellationToken ct) => (await pages.DeleteAsync(id, ct)).ToHttpResult())
            .WithName("DeleteLandingPage").WithSummary("Delete a landing page (its address then answers 404; add a redirect if it was popular).");

        return app;
    }
}
