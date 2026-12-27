using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Features;
using OnlineShop.Application.Search;
using OnlineShop.Infrastructure.Search;
using OnlineShop.UnitTests.TestSupport;
using SkiaSharp;
using Xunit.Abstractions;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class ClipInputTests
{
    [Fact]
    public void A_picture_becomes_the_centre_square_normalised_per_colour()
    {
        // A wide picture: red in the middle, blue at both ends that the centre square leaves out.
        using var bitmap = new SKBitmap(600, 200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(195, 0, 210, 200, red);
        }

        var input = ClipInput.FromBitmap(bitmap);

        const int plane = ClipInput.Size * ClipInput.Size;
        Assert.Equal(3 * plane, input.Length);
        var centre = (ClipInput.Size / 2 * ClipInput.Size) + (ClipInput.Size / 2);
        Assert.Equal((1f - ClipInput.Mean[0]) / ClipInput.Deviation[0], input[centre], 3);
        Assert.Equal((0f - ClipInput.Mean[1]) / ClipInput.Deviation[1], input[plane + centre], 3);
        Assert.Equal((0f - ClipInput.Mean[2]) / ClipInput.Deviation[2], input[(2 * plane) + centre], 3);
        Assert.Equal((1f - ClipInput.Mean[0]) / ClipInput.Deviation[0], input[ClipInput.Size * 100], 2); // left edge of the square is still red
    }

    [Fact]
    public void Transparent_parts_count_as_white_and_files_that_are_no_image_are_refused()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(50, 50, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        var input = ClipInput.FromEncoded(data.ToArray());

        Assert.NotNull(input);
        Assert.Equal((1f - ClipInput.Mean[2]) / ClipInput.Deviation[2], input[(2 * ClipInput.Size * ClipInput.Size) + 5], 3);
        Assert.Null(ClipInput.FromEncoded("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()));
        Assert.Null(ClipInput.FromEncoded([]));
        Assert.NotNull(ClipInput.FromEncoded(TestImages.Jpeg(300, 120)));
    }
}

public sealed class ProductImageFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "os-image-files-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryFileStorage _storage = new();

    public ProductImageFilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "site", "demo", "products"));
        File.WriteAllText(Path.Combine(_root, "site", "demo", "products", "cup.svg"),
            "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 50'><rect width='100' height='50' fill='#c00'/></svg>");
        File.WriteAllText(Path.Combine(_root, "secret.svg"), "<svg xmlns='http://www.w3.org/2000/svg'/>");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ProductImageFiles Files(string? site = "site") =>
        new(_storage, Options.Create(new ImageSearchOptions { SiteFilesPath = site }), new Host(_root));

    [Fact]
    public async Task Uploaded_images_are_read_at_600_pixels()
    {
        var key = Guid.NewGuid().ToString("N");
        _storage.Files[$"{key}/600.webp"] = [1, 2, 3];

        await using var stream = await Files().OpenAsync($"/api/v1/media/{key}/1200.webp");

        Assert.NotNull(stream);
        Assert.Equal(3, stream.Length);
        Assert.Null(await Files().OpenAsync($"/api/v1/media/{Guid.NewGuid():N}/1200.webp"));
    }

    [Fact]
    public async Task Demo_illustrations_are_drawn_over_white()
    {
        await using var stream = await Files().OpenAsync("/demo/products/cup.svg");

        Assert.NotNull(stream);
        using var bitmap = SKBitmap.Decode(stream);
        Assert.Equal(ProductImageFiles.SvgSize, bitmap.Width);
        Assert.Equal(ProductImageFiles.SvgSize / 2, bitmap.Height);
        Assert.Equal(new SKColor(0xcc, 0, 0), bitmap.GetPixel(10, 10));
    }

    [Theory]
    [InlineData("/demo/../secret.svg")]
    [InlineData("/demo/products/../../../secret.svg")]
    [InlineData("/secret.svg")]
    [InlineData("/demo/products/cup.txt")]
    [InlineData("https://cdn.example/demo/a.svg")]
    [InlineData("/demo/products/missing.svg")]
    public async Task Nothing_outside_the_demo_folder_is_opened(string url) =>
        Assert.Null(await Files().OpenAsync(url));

    [Fact]
    public async Task Without_a_site_folder_demo_images_get_no_vector() =>
        Assert.Null(await Files(site: null).OpenAsync("/demo/products/cup.svg"));

    private sealed class Host(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "OnlineShop.Api";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

public sealed class ClipImageEmbedderTests(ITestOutputHelper output)
{
    /// <summary>The real model (deploy/models/README.md); the tests that need it do nothing without it.</summary>
    private static readonly string? ModelPath = Environment.GetEnvironmentVariable("IMAGESEARCH_TEST_MODEL");

    private static ClipImageEmbedder Embedder(string path) =>
        new(Options.Create(new ImageSearchOptions { ModelPath = path }), new FixedHost(), NullLogger<ClipImageEmbedder>.Instance);

    [Fact]
    public async Task Without_a_model_file_image_search_is_off()
    {
        using var embedder = Embedder(Path.Combine(Path.GetTempPath(), "no-such-model.onnx"));

        Assert.False(embedder.IsAvailable);
        Assert.Equal("none", embedder.ModelId);
        Assert.Null(await embedder.EmbedAsync(new MemoryStream(TestImages.Png(10, 10))));
    }

    [Fact]
    public async Task A_broken_model_file_turns_image_search_off()
    {
        var file = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}.onnx");
        await File.WriteAllTextAsync(file, "not a model");
        try
        {
            using var embedder = Embedder(file);
            Assert.True(embedder.IsAvailable);
            Assert.StartsWith("clip-", embedder.ModelId, StringComparison.Ordinal);

            Assert.Null(await embedder.EmbedAsync(new MemoryStream(TestImages.Png(10, 10))));
            Assert.False(embedder.IsAvailable);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Asking_whether_the_model_is_there_never_reads_the_file_and_an_unreadable_one_turns_image_search_off()
    {
        var file = Path.Combine(Path.GetTempPath(), $"locked-{Guid.NewGuid():N}.onnx");
        try
        {
            // Nobody else can open the file: an answer proves that it was not read.
            await using var locked = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var embedder = Embedder(file);
            Assert.True(embedder.IsAvailable);

            Assert.Equal("none", embedder.ModelId);
            Assert.False(embedder.IsAvailable);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task The_real_model_finds_each_demo_product_from_a_photo_of_it()
    {
        if (ModelPath is null)
            return;
        using var embedder = Embedder(ModelPath);
        var folder = Path.Combine(RepositoryRoot(), "apps", "web", "public", "demo", "products");
        var vectors = new Dictionary<string, float[]>();
        foreach (var file in Directory.GetFiles(folder, "*.svg"))
        {
            await using var png = ProductImageFiles.DrawSvg(file)!;
            vectors[Path.GetFileNameWithoutExtension(file)] = (await embedder.EmbedAsync(png))!;
        }

        var found = 0;
        var answers = 0;
        var own = new List<float>();
        var others = new List<float>();
        foreach (var (name, _) in vectors)
        {
            // A "photo": a JPEG of part of the picture, shifted and smaller, as a phone would take it.
            await using var png = ProductImageFiles.DrawSvg(Path.Combine(folder, name + ".svg"))!;
            using var picture = SKBitmap.Decode(png);
            using var cropped = new SKBitmap(400, 300);
            using (var canvas = new SKCanvas(cropped))
            {
                using var image = SKImage.FromBitmap(picture);
                canvas.DrawImage(image, SKRect.Create(40, 60, 440, 330), SKRect.Create(400, 300), new SKSamplingOptions(SKFilterMode.Linear), null);
            }
            using var jpeg = cropped.Encode(SKEncodedImageFormat.Jpeg, 70);
            var photo = (await embedder.EmbedAsync(new MemoryStream(jpeg.ToArray())))!;

            var scores = vectors.ToDictionary(v => v.Key, v => ImageVectors.Similarity(photo, v.Value));
            if (scores.MaxBy(s => s.Value).Key == name)
                found++;
            own.Add(scores[name]);
            var options = new ImageSearchOptions();
            var shown = ImageSearchService.Rank(photo, [.. vectors.Select(v => new ImageVectorEntry(Guid.NewGuid(), v.Value))], options.MinimumSimilarity, options.MaximumGap, options.MaxResults);
            answers += shown.Count;
            others.AddRange(scores.Where(s => s.Key != name).Select(s => s.Value));
        }

        output.WriteLine($"found {found}/{vectors.Count}; own min {own.Min():F3} avg {own.Average():F3}; others avg {others.Average():F3} max {others.Max():F3}; shown per photo {answers / (double)vectors.Count:F1}");
        Assert.True(found >= vectors.Count * 0.9, $"found {found} of {vectors.Count}");
        Assert.True(own.Min() >= new ImageSearchOptions().MinimumSimilarity);
        Assert.True(answers < vectors.Count * 5, "the gap keeps each answer to a few look-alikes");
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlineShop.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class FixedHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "OnlineShop.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

public sealed class ImageVectorWorkerTests
{
    [Fact]
    public async Task Works_through_every_image_in_batches_only_while_the_option_is_on()
    {
        using var database = new SqliteTestDatabase(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var embedder = new FakeImageEmbedder();
        embedder.Vectors["shoe"] = [1f, 0f];
        await using (var db = database.CreateContext())
        {
            var product = new Domain.Catalog.Product
            {
                Name = "shoe", SKU = "shoe", Slug = "shoe", PublicNumber = 90_001, Price = 10, IsPublished = true,
                ProductGroup = new Domain.Catalog.ProductGroup { Name = "g", SubCategory = new Domain.Catalog.SubCategory { Name = "s", Slug = "s", Category = new Domain.Catalog.Category { Name = "c", Slug = "c" } } },
            };
            for (var i = 0; i < (2 * ImageVectorWorker.Batch) + 3; i++)
                product.Images.Add(new Domain.Catalog.ProductImage { Url = "/test/shoe", SortOrder = i });
            db.Products.Add(product);
            await db.SaveChangesAsync();
        }
        using var index = new ImageVectorIndex(database.Clock);
        await using var services = new ServiceCollection()
            .AddScoped<OnlineShop.Application.Common.IApplicationDbContext>(_ => database.CreateContext())
            .AddSingleton<IImageEmbedder>(embedder)
            .AddScoped<IProductImageFiles, FakeProductImageFiles>()
            .AddSingleton(index)
            .AddSingleton<TimeProvider>(database.Clock)
            .AddScoped<ImageVectorService>()
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();

        var off = new ImageVectorWorker(scopes, new FakeFeatures(), database.Clock, NullLogger<ImageVectorWorker>.Instance);
        Assert.Equal(0, await off.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, embedder.Calls);

        var on = new ImageVectorWorker(scopes, new FakeFeatures(Feature.ImageSearch), database.Clock, NullLogger<ImageVectorWorker>.Instance);
        Assert.Equal((2 * ImageVectorWorker.Batch) + 3, await on.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await on.RunOnceAsync(CancellationToken.None));
    }
}
