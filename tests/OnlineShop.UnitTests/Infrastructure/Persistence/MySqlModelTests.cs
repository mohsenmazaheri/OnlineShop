using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Customers;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.UnitTests.Infrastructure.Persistence;

public sealed class MySqlModelTests
{
    /// <summary>The model as the app builds it for MySQL (nothing connects: only the model is read).</summary>
    private static IModel MySql()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySQL("Server=127.0.0.1;Port=3307;Database=never_opened;User ID=test")
            .UseSnakeCaseNamingConvention()
            .Options;
        using var db = new AppDbContext(options);
        return db.GetService<IDesignTimeModel>().Model;
    }

    [Fact]
    public void No_index_keeps_a_filter_MySQL_cannot_store()
    {
        var indexes = MySql().GetEntityTypes().SelectMany(e => e.GetIndexes()).ToList();

        Assert.NotEmpty(indexes);
        Assert.All(indexes, i => Assert.Null(i.GetFilter()));
    }

    [Fact]
    public void A_filtered_unique_index_covers_generated_columns_that_hold_the_value_only_while_the_filter_holds()
    {
        var brand = MySql().FindEntityType(typeof(Brand))!;

        var slug = brand.GetIndexes().Single(i => i.GetDatabaseName() == "ix_brands_slug");
        var key = Assert.Single(slug.Properties);
        Assert.True(slug.IsUnique);
        Assert.StartsWith(MySqlModel.KeyColumnPrefix, key.Name, StringComparison.Ordinal);
        Assert.Equal("(CASE WHEN is_deleted = false THEN `slug` END)", key.GetComputedColumnSql());
        Assert.False(key.GetIsStored());
        Assert.True(key.IsNullable);
        Assert.Equal(brand.FindProperty(nameof(Brand.Slug))!.GetMaxLength(), key.GetMaxLength());
        Assert.Equal(MySqlModel.Collation, key.GetCollation());
    }

    [Fact]
    public void Key_columns_take_the_stored_type_of_their_source()
    {
        var model = MySql();
        var cart = model.FindEntityType(typeof(Cart))!;
        var page = model.FindEntityType(typeof(OnlineShop.Domain.Content.ContentPage))!;

        var customer = Assert.Single(cart.GetIndexes().Single(i => i.GetDatabaseName() == "ix_carts_customer_id").Properties);
        Assert.Equal(typeof(string), customer.ClrType);
        Assert.Equal(cart.FindProperty(nameof(Cart.CustomerId))!.GetMaxLength(), customer.GetMaxLength());
        // An enum kept as text is text in its key column too.
        var kind = page.GetIndexes().Single(i => i.GetDatabaseName() == "ix_content_pages_kind_slug").Properties[0];
        Assert.Equal(typeof(string), kind.ClrType);
        Assert.Equal(MySqlModel.Collation, kind.GetCollation());
    }

    [Fact]
    public void Long_text_in_a_unique_index_is_kept_as_a_hash()
    {
        var push = MySql().FindEntityType(typeof(PushSubscription))!;

        var byEndpoint = push.GetIndexes().Single(i => i.GetDatabaseName() == "ix_push_subscriptions_endpoint");
        var key = Assert.Single(byEndpoint.Properties);
        Assert.True(byEndpoint.IsUnique);
        Assert.Equal("SHA2(`endpoint`, 256)", key.GetComputedColumnSql());
        Assert.Equal(64, key.GetMaxLength());
    }

    [Fact]
    public void Every_index_fits_in_an_InnoDB_key_and_every_text_column_compares_exactly()
    {
        var model = MySql();

        foreach (var index in model.GetEntityTypes().SelectMany(e => e.GetIndexes()))
        {
            var characters = index.Properties.Where(p => (p.GetProviderClrType() ?? p.ClrType) == typeof(string)).Sum(p => p.GetMaxLength() ?? 255);
            Assert.True(characters <= MySqlModel.MaxKeyCharacters, $"{index.GetDatabaseName()}: {characters} characters");
        }
        var text = model.GetEntityTypes().SelectMany(e => e.GetProperties()).Where(p => p.ClrType == typeof(string)).ToList();
        Assert.All(text, p => Assert.Equal(MySqlModel.Collation, p.GetCollation()));
    }

    [Fact]
    public void Other_providers_keep_their_filtered_indexes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=:memory:").UseSnakeCaseNamingConvention().Options;
        using var db = new AppDbContext(options);

        var brand = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Brand))!;
        Assert.Equal("is_deleted = false", brand.GetIndexes().Single(i => i.GetDatabaseName() == "ix_brands_slug").GetFilter());
        Assert.DoesNotContain(brand.GetProperties(), p => p.Name.StartsWith(MySqlModel.KeyColumnPrefix, StringComparison.Ordinal));
    }
}
