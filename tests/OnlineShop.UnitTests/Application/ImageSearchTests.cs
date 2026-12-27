using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Search;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class ImageVectorsTests
{
    [Fact]
    public void Vectors_survive_storage_unchanged()
    {
        float[] vector = [0.5f, -0.25f, 1e-7f, 3f];

        Assert.Equal(vector, ImageVectors.FromBytes(ImageVectors.ToBytes(vector)));
        Assert.Equal(16, ImageVectors.ToBytes(vector).Length);
    }

    [Fact]
    public void Normalized_vectors_compare_by_their_cosine()
    {
        var a = ImageVectors.Normalize([3f, 4f]);
        var b = ImageVectors.Normalize([4f, 3f]);

        Assert.Equal([0.6f, 0.8f], a);
        Assert.Equal(1f, ImageVectors.Similarity(a, a), 5);
        Assert.Equal(0.96f, ImageVectors.Similarity(a, b), 5);
        Assert.Equal([0f, 0f], ImageVectors.Normalize([0f, 0f]));
    }

    [Fact]
    public void Ranking_keeps_the_best_image_of_each_product_above_the_minimum()
    {
        Guid shoe = Guid.NewGuid(), bag = Guid.NewGuid(), hat = Guid.NewGuid();
        var photo = ImageVectors.Normalize([1f, 0f]);
        List<ImageVectorEntry> entries =
        [
            new(shoe, ImageVectors.Normalize([1f, 1f])), // 0.71
            new(bag, ImageVectors.Normalize([1f, 0.1f])), // 0.995
            new(shoe, ImageVectors.Normalize([1f, 0.2f])), // 0.98: the shoe's best image
            new(hat, ImageVectors.Normalize([0f, 1f])), // 0: below any minimum above zero
        ];

        Assert.Equal([bag, shoe], ImageSearchService.Rank(photo, entries, 0.5, 1, 10));
        Assert.Equal([bag], ImageSearchService.Rank(photo, entries, 0.5, 1, 1));
        Assert.Empty(ImageSearchService.Rank(photo, entries, 0.999, 1, 10));
        Assert.Equal([bag], ImageSearchService.Rank(photo, entries, 0.5, 0.01, 10)); // the shoe is 0.015 below the best
        Assert.Equal([bag, shoe, hat], ImageSearchService.Rank(photo, entries, 0, 1, 10));
    }
}

public sealed class ImageVectorIndexTests
{
    [Fact]
    public async Task Loads_once_while_fresh_and_again_after_a_change_the_model_or_time()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        using var index = new ImageVectorIndex(clock);
        var loads = 0;
        Task<IReadOnlyList<ImageVectorEntry>> Load(CancellationToken _)
        {
            loads++;
            return Task.FromResult<IReadOnlyList<ImageVectorEntry>>([new(Guid.NewGuid(), [1f])]);
        }

        await index.GetAsync("m1", Load);
        await index.GetAsync("m1", Load);
        Assert.Equal(1, loads);

        index.Invalidate();
        await index.GetAsync("m1", Load);
        Assert.Equal(2, loads);

        await index.GetAsync("m2", Load);
        Assert.Equal(3, loads);

        clock.Advance(ImageVectorIndex.MaxAge);
        await index.GetAsync("m2", Load);
        Assert.Equal(4, loads);
    }
}

/// <summary>Products with fake images ("/test/{name}"), the vector service and the search over them.</summary>
public sealed class ImageSearchServiceTests : IDisposable
{
    private static long _nextNumber = 70_000;
    private readonly SqliteTestDatabase _database = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeImageEmbedder _embedder = new();
    private readonly ImageVectorIndex _index;

    public ImageSearchServiceTests()
    {
        _index = new ImageVectorIndex(_database.Clock);
        _embedder.Vectors["red-shoe"] = [1f, 0f, 0f];
        _embedder.Vectors["red-shoe-side"] = [1f, 0.3f, 0f];
        _embedder.Vectors["blue-bag"] = [0f, 1f, 0f];
        _embedder.Vectors["green-hat"] = [0f, 0f, 1f];
        _embedder.Vectors["photo-of-a-shoe"] = [1f, 0.1f, 0f];
    }

    public void Dispose()
    {
        _index.Dispose();
        _database.Dispose();
    }

    private ImageVectorService Vectors(AppDbContext db) => new(db, _embedder, new FakeProductImageFiles(), _index, _database.Clock);

    private ImageSearchService Search(AppDbContext db, bool on = true, int maxPhotoBytes = 1000) =>
        new(db, on ? new FakeFeatures(Feature.ImageSearch) : new FakeFeatures(), _embedder, _index, new ProductQueries(db),
            Options.Create(new ImageSearchOptions { MinimumSimilarity = 0.5, MaximumGap = 0.5, MaxResults = 10, MaxPhotoBytes = maxPhotoBytes }),
            Options.Create(new StoreOptions()));

    private static async Task<Product> ProductAsync(AppDbContext db, string name, bool published = true, params string[] images)
    {
        var product = new Product
        {
            Name = name, SKU = name, Slug = name, PublicNumber = Interlocked.Increment(ref _nextNumber), Price = 10, Stock = 3,
            IsPublished = published, ProductGroup = new ProductGroup { Name = name, SubCategory = new SubCategory { Name = name, Slug = name, Category = new Category { Name = name, Slug = $"c-{name}" } } },
        };
        for (var i = 0; i < images.Length; i++)
            product.Images.Add(new ProductImage { Url = $"/test/{images[i]}", SortOrder = i });
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return product;
    }

    private static async Task<Result<ImageSearchResult>> FindAsync(ImageSearchService search, string photo)
    {
        using var stream = FakeImageEmbedder.Image(photo);
        return await search.SearchAsync(stream, stream.Length, "en");
    }

    [Fact]
    public async Task Makes_vectors_of_published_products_once_and_remembers_unreadable_images()
    {
        await using var db = _database.CreateContext();
        await ProductAsync(db, "shoe", images: ["red-shoe", "not-an-image"]);
        await ProductAsync(db, "draft", published: false, images: ["blue-bag"]);
        await ProductAsync(db, "external", images: []);

        Assert.Equal(2, await Vectors(db).IndexAsync(10));
        Assert.Equal(0, await Vectors(db).IndexAsync(10));
        Assert.Equal(2, _embedder.Calls); // each image read once: the unreadable one is not tried again

        var rows = await db.ProductImageVectors.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("fake-1", r.Model));
        Assert.Single(rows, r => r.Vector is null);
    }

    [Fact]
    public async Task A_model_that_turns_out_unreadable_keeps_the_vectors_already_made()
    {
        await using var db = _database.CreateContext();
        await ProductAsync(db, "shoe", images: ["red-shoe"]);
        Assert.Equal(1, await Vectors(db).IndexAsync(10));

        _embedder.Unreadable = true;

        Assert.Equal(0, await Vectors(db).IndexAsync(10));
        Assert.Equal("fake-1", (await db.ProductImageVectors.AsNoTracking().SingleAsync()).Model);
    }

    [Fact]
    public async Task Works_in_batches_and_does_nothing_without_a_model()
    {
        await using var db = _database.CreateContext();
        await ProductAsync(db, "shoe", images: ["red-shoe", "red-shoe-side", "red-shoe"]);

        _embedder.IsAvailable = false;
        Assert.Equal(0, await Vectors(db).IndexAsync(10));

        _embedder.IsAvailable = true;
        Assert.Equal(2, await Vectors(db).IndexAsync(2));
        Assert.Equal(1, await Vectors(db).IndexAsync(2));
        Assert.Equal(0, await Vectors(db).IndexAsync(2));
    }

    [Fact]
    public async Task Another_model_or_a_removed_image_drops_the_old_vectors()
    {
        await using var db = _database.CreateContext();
        var shoe = await ProductAsync(db, "shoe", images: ["red-shoe", "red-shoe-side"]);
        await Vectors(db).IndexAsync(10);

        var image = await db.ProductImages.FirstAsync(i => i.ProductId == shoe.Id && i.SortOrder == 1);
        db.ProductImages.Remove(image); // soft delete
        await db.SaveChangesAsync();
        await Vectors(db).IndexAsync(10);
        Assert.Equal(1, await db.ProductImageVectors.CountAsync());

        _embedder.ModelId = "fake-2";
        Assert.Equal(1, await Vectors(db).IndexAsync(10));
        Assert.Equal("fake-2", (await db.ProductImageVectors.AsNoTracking().SingleAsync()).Model);
    }

    [Fact]
    public async Task Finds_the_products_that_look_like_the_photo_closest_first()
    {
        await using var db = _database.CreateContext();
        var shoe = await ProductAsync(db, "shoe", images: ["green-hat", "red-shoe-side"]);
        var sandal = await ProductAsync(db, "sandal", images: ["red-shoe"]);
        await ProductAsync(db, "bag", images: ["blue-bag"]);
        await ProductAsync(db, "hidden", published: false, images: ["red-shoe"]);
        await Vectors(db).IndexAsync(10);

        var found = await FindAsync(Search(db), "photo-of-a-shoe");

        Assert.True(found.IsSuccess);
        Assert.Equal([sandal.PublicNumber, shoe.PublicNumber], found.Value.Products.Select(p => p.Number));
    }

    [Fact]
    public async Task Sees_new_vectors_at_once()
    {
        await using var db = _database.CreateContext();
        await ProductAsync(db, "sandal", images: ["red-shoe"]);
        await Vectors(db).IndexAsync(10);
        Assert.Single((await FindAsync(Search(db), "photo-of-a-shoe")).Value.Products);

        await ProductAsync(db, "boot", images: ["red-shoe-side"]);
        await Vectors(db).IndexAsync(10);

        Assert.Equal(2, (await FindAsync(Search(db), "photo-of-a-shoe")).Value.Products.Count);
    }

    [Fact]
    public async Task Refuses_when_off_too_large_or_not_a_photo()
    {
        await using var db = _database.CreateContext();

        Assert.Equal(ImageSearchErrors.Unavailable, (await FindAsync(Search(db, on: false), "photo-of-a-shoe")).Error!.Code);
        Assert.Equal(ImageSearchErrors.TooLarge, (await FindAsync(Search(db, maxPhotoBytes: 3), "photo-of-a-shoe")).Error!.Code);
        Assert.Equal(ImageSearchErrors.Invalid, (await FindAsync(Search(db), "a text file")).Error!.Code);
        using var empty = new MemoryStream();
        Assert.Equal(ImageSearchErrors.Invalid, (await Search(db).SearchAsync(empty, 0, "en")).Error!.Code);
    }
}
