using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Catalog;

/// <summary>
/// The lowest level of the catalog tree: every product belongs to exactly one group. Groups have no page of their own;
/// listings filter by them (<c>group=</c>). Texts in the default language; <see cref="Translations"/> holds the others.
/// </summary>
public class ProductGroup : BaseEntity
{
    public required string Name { get; set; }
    public string? Description { get; set; }

    public Guid SubCategoryId { get; set; }
    public SubCategory SubCategory { get; set; } = default!;

    public ICollection<Product> Products { get; set; } = new List<Product>();
    public ICollection<CatalogTranslation> Translations { get; set; } = new List<CatalogTranslation>();
}
