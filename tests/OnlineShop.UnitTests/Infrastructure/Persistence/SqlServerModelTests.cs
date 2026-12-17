using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.UnitTests.Infrastructure.Persistence;

public sealed class SqlServerModelTests
{
    /// <summary>The model as the app builds it for SQL Server (nothing connects: only the model is read).</summary>
    private static IModel SqlServer()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=never_opened;Integrated Security=true")
            .UseSnakeCaseNamingConvention()
            .Options;
        using var db = new AppDbContext(options);
        return db.GetService<IDesignTimeModel>().Model;
    }

    [Theory]
    [InlineData("is_deleted = false", "is_deleted = 0")]
    [InlineData("status = 'Open' AND is_deleted = false", "status = 'Open' AND is_deleted = 0")]
    [InlineData("active=TRUE", "active=1")]
    [InlineData("number IS NOT NULL", "number IS NOT NULL")]
    [InlineData("name = 'falsehood'", "name = 'falsehood'")]
    public void Boolean_literals_become_bits(string sql, string expected) =>
        Assert.Equal(expected, SqlServerModel.Booleans(sql));

    [Fact]
    public void Nullable_columns_of_a_unique_filter_must_have_a_value()
    {
        Assert.Equal("customer_id IS NOT NULL AND is_deleted = 0", SqlServerModel.WithNotNull("is_deleted = 0", ["customer_id"]));
        Assert.Equal("legal IS NOT NULL AND is_deleted = 0", SqlServerModel.WithNotNull("legal IS NOT NULL AND is_deleted = 0", ["legal"]));
        Assert.Equal("[legal] IS NOT NULL", SqlServerModel.WithNotNull("[legal] IS NOT NULL", ["legal"]));
        Assert.Equal("is_deleted = 0", SqlServerModel.WithNotNull("is_deleted = 0", []));
    }

    [Fact]
    public void Filters_have_no_boolean_literals_and_guest_carts_may_share_a_missing_customer()
    {
        var model = SqlServer();

        var filters = model.GetEntityTypes().SelectMany(e => e.GetIndexes()).Select(i => i.GetFilter()).OfType<string>().ToList();
        Assert.NotEmpty(filters);
        Assert.DoesNotContain(filters, f => f.Contains("false", StringComparison.OrdinalIgnoreCase) || f.Contains("true", StringComparison.OrdinalIgnoreCase));

        var cart = model.FindEntityType(typeof(Cart))!;
        var byCustomer = cart.GetIndexes().Single(i => i.Properties.Single().Name == nameof(Cart.CustomerId));
        Assert.Equal("customer_id IS NOT NULL AND is_deleted = 0", byCustomer.GetFilter());
    }

    [Fact]
    public void Every_text_column_compares_exactly()
    {
        var text = SqlServer().GetEntityTypes().SelectMany(e => e.GetProperties()).Where(p => p.ClrType == typeof(string)).ToList();

        Assert.NotEmpty(text);
        Assert.All(text, p => Assert.Equal(SqlServerModel.Collation, p.GetCollation()));
    }

    [Fact]
    public void Other_providers_keep_the_portable_sql()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=:memory:").UseSnakeCaseNamingConvention().Options;
        using var db = new AppDbContext(options);

        var cart = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Cart))!;
        Assert.Equal("is_deleted = false", cart.GetIndexes().Single(i => i.Properties.Single().Name == nameof(Cart.CustomerId)).GetFilter());
        Assert.Null(cart.FindProperty(nameof(Cart.GuestTokenHash))!.GetCollation());
    }
}
