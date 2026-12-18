using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Catalog;

/// <summary>
/// The top level of the catalog tree (category → sub-category → product group → product), listed at
/// <c>/{locale}/c/{slug}</c>. Name and slug are in the default language; <see cref="Translations"/> holds the others.
/// </summary>
public class Category : BaseEntity
{
    public required string Name { get; set; }
    public string Slug { get; set; } = string.Empty;

    /// <summary>Tile image for menus and the home page (a site-relative path or an absolute URL); optional.</summary>
    public string? ImageUrl { get; set; }

    public ICollection<SubCategory> SubCategories { get; set; } = new List<SubCategory>();

    /// <summary>The specs its products usually have (the spec template).</summary>
    public ICollection<TemplateSpec> TemplateSpecs { get; set; } = new List<TemplateSpec>();
    public ICollection<CatalogTranslation> Translations { get; set; } = new List<CatalogTranslation>();
}
