using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Domain.Search;

namespace OnlineShop.Application.Search;

/// <summary>Image search (<see cref="Feature.ImageSearch"/>): a vision model on the shop's own server.</summary>
public sealed class ImageSearchOptions
{
    public const string SectionName = "ImageSearch";

    /// <summary>Offer the photo button (off by default: the model needs a few hundred MB of memory).</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The vision model (ONNX, CLIP ViT-B/32 image encoder: input <c>pixel_values</c>, output <c>image_embeds</c>). A
    /// relative path is under the application folder. Without the file the feature is off.
    /// </summary>
    public string ModelPath { get; set; } = "models/vision_model_quantized.onnx";

    /// <summary>
    /// The web app's public folder, for product images that are site paths (the demo pictures under
    /// <c>/demo/</c>); empty = such images get no vector.
    /// </summary>
    public string? SiteFilesPath { get; set; }

    /// <summary>Largest photo a visitor may send (the browser shrinks it first; this stops scripts).</summary>
    [Range(100_000, 20_000_000)]
    public int MaxPhotoBytes { get; set; } = 5_000_000;

    /// <summary>A product is shown only when one of its images is at least this close to the photo (cosine, 0 to 1).</summary>
    [Range(0.0, 1.0)]
    public double MinimumSimilarity { get; set; } = 0.5;

    /// <summary>
    /// And only when it is nearly as close as the best match: at most this much below it. The model finds most pictures
    /// somewhat alike (0.7 between two different demo products), so this keeps the answer to the look-alikes.
    /// </summary>
    [Range(0.0, 1.0)]
    public double MaximumGap { get; set; } = 0.1;

    [Range(1, 48)]
    public int MaxResults { get; set; } = 12;
}

/// <summary>Turns an image into the vector the model sees (unit length, so a dot product is the cosine).</summary>
public interface IImageEmbedder
{
    /// <summary>A model file is there and has not failed to load. Must be cheap: every page asks it.</summary>
    bool IsAvailable { get; }

    /// <summary>The model in use (changes with its file): vectors of another model are made again. The first call may read the whole file.</summary>
    string ModelId { get; }

    /// <summary>The vector of a JPEG, PNG, WebP or GIF image; null when it is no such image or is too large.</summary>
    Task<float[]?> EmbedAsync(Stream image, CancellationToken cancellationToken = default);
}

/// <summary>No model (the base registration; Infrastructure registers the real one).</summary>
public sealed class NoImageEmbedder : IImageEmbedder
{
    public bool IsAvailable => false;

    public string ModelId => "none";

    public Task<float[]?> EmbedAsync(Stream image, CancellationToken cancellationToken = default) => Task.FromResult<float[]?>(null);
}

/// <summary>Opens a product image by its stored address as a raster image (null when it cannot be read).</summary>
public interface IProductImageFiles
{
    Task<Stream?> OpenAsync(string url, CancellationToken cancellationToken = default);
}

/// <summary>Vectors as stored and compared.</summary>
public static class ImageVectors
{
    public static byte[] ToBytes(float[] vector) => MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    public static float[] FromBytes(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes.AsSpan()).ToArray();

    /// <summary>The vector scaled to length 1 (a zero vector stays zero).</summary>
    public static float[] Normalize(ReadOnlySpan<float> vector)
    {
        double sum = 0;
        foreach (var value in vector)
            sum += (double)value * value;
        var length = (float)Math.Sqrt(sum);
        var result = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++)
            result[i] = length > 0 ? vector[i] / length : 0;
        return result;
    }

    /// <summary>The cosine of two unit-length vectors of the same model (1 = the same picture).</summary>
    public static float Similarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        float sum = 0;
        var length = Math.Min(a.Length, b.Length);
        for (var i = 0; i < length; i++)
            sum += a[i] * b[i];
        return sum;
    }
}

/// <summary>One searchable product image.</summary>
public sealed record ImageVectorEntry(Guid ProductId, float[] Vector);

/// <summary>
/// The vectors of published products' images, kept in memory between searches (compared there on every database: a few
/// tens of thousands of images take milliseconds). Reloaded when the vector service changed something, or after
/// <see cref="MaxAge"/> (products published or hidden meanwhile).
/// </summary>
public sealed class ImageVectorIndex(TimeProvider clock) : IDisposable
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim gate = new(1, 1);
    private Snapshot? current;

    private sealed record Snapshot(string Model, IReadOnlyList<ImageVectorEntry> Entries, DateTimeOffset LoadedUtc);

    public void Invalidate() => Volatile.Write(ref current, null);

    public void Dispose() => gate.Dispose();

    /// <summary>The vectors of <paramref name="model"/>, loaded once by <paramref name="load"/> while fresh.</summary>
    public async Task<IReadOnlyList<ImageVectorEntry>> GetAsync(
        string model, Func<CancellationToken, Task<IReadOnlyList<ImageVectorEntry>>> load, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(load);
        var snapshot = Volatile.Read(ref current);
        if (Fresh(snapshot, model))
            return snapshot!.Entries;
        await gate.WaitAsync(cancellationToken);
        try
        {
            snapshot = Volatile.Read(ref current);
            if (Fresh(snapshot, model))
                return snapshot!.Entries;
            var entries = await load(cancellationToken);
            Volatile.Write(ref current, new Snapshot(model, entries, clock.GetUtcNow()));
            return entries;
        }
        finally
        {
            gate.Release();
        }
    }

    private bool Fresh(Snapshot? snapshot, string model) =>
        snapshot is not null && snapshot.Model == model && clock.GetUtcNow() - snapshot.LoadedUtc < MaxAge;
}

public static class ImageSearchErrors
{
    public const string Unavailable = "image_search.unavailable";
    public const string TooLarge = "image_search.too_large";
    public const string Invalid = "image_search.invalid";
}

/// <summary>Products whose pictures look like the visitor's photo, the closest first.</summary>
public sealed record ImageSearchResult(IReadOnlyList<ProductCard> Products);

/// <summary>
/// Finds products that look like a photo: the photo's vector against every image's vector, the best image per product.
/// The photo is only read, never stored or logged.
/// </summary>
public sealed class ImageSearchService(
    IApplicationDbContext db,
    IStoreFeatures features,
    IImageEmbedder embedder,
    ImageVectorIndex index,
    IProductQueries cards,
    IOptions<ImageSearchOptions> options,
    IOptions<StoreOptions> store)
{
    private sealed record VectorRow(Guid ProductId, byte[] Vector);

    public async Task<Result<ImageSearchResult>> SearchAsync(Stream photo, long length, string? locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (!features.IsOn(Feature.ImageSearch))
            return AppError.NotFound(ImageSearchErrors.Unavailable, "Image search is not offered by this shop.");
        if (length > options.Value.MaxPhotoBytes)
            return AppError.Validation(ImageSearchErrors.TooLarge, "The photo is too large.");
        var vector = length <= 0 ? null : await embedder.EmbedAsync(photo, cancellationToken);
        if (vector is null)
            return AppError.Validation(ImageSearchErrors.Invalid, "The file is not a photo that can be read.");

        var model = embedder.ModelId;
        var entries = await index.GetAsync(model, ct => LoadAsync(model, ct), cancellationToken);
        var ids = Rank(vector, entries, options.Value.MinimumSimilarity, options.Value.MaximumGap, options.Value.MaxResults);
        var products = await cards.CardsAsync(ids, store.Value.ContentLocale(locale), cancellationToken);
        return new ImageSearchResult(products);
    }

    /// <summary>
    /// The products whose closest image reaches <paramref name="minimum"/> and is at most <paramref name="gap"/> below the
    /// best match, the closest first.
    /// </summary>
    public static IReadOnlyList<Guid> Rank(float[] photo, IReadOnlyList<ImageVectorEntry> entries, double minimum, double gap, int take)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var best = new Dictionary<Guid, float>();
        foreach (var entry in entries)
        {
            var score = ImageVectors.Similarity(photo, entry.Vector);
            if (score >= minimum && (!best.TryGetValue(entry.ProductId, out var known) || score > known))
                best[entry.ProductId] = score;
        }
        if (best.Count == 0)
            return [];
        var floor = best.Values.Max() - gap;
        return best.Where(p => p.Value >= floor).OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(take).Select(p => p.Key).ToList();
    }

    private async Task<IReadOnlyList<ImageVectorEntry>> LoadAsync(string model, CancellationToken cancellationToken)
    {
        var rows = await (
            from v in db.ProductImageVectors.AsNoTracking()
            join i in db.ProductImages on v.ProductImageId equals i.Id
            where v.Model == model && v.Vector != null && i.Product.IsPublished
            select new VectorRow(i.ProductId, v.Vector!)).ToListAsync(cancellationToken);
        return rows.Select(r => new ImageVectorEntry(r.ProductId, ImageVectors.FromBytes(r.Vector))).ToList();
    }
}

/// <summary>
/// Makes the vectors of published products' images that have none for the model in use (run by a background job, a
/// few at a time), and removes the rows of images that are gone or of an older model. Product images need nothing
/// else: a new or replaced image is simply missing a vector until the next run.
/// </summary>
public sealed class ImageVectorService(
    IApplicationDbContext db,
    IImageEmbedder embedder,
    IProductImageFiles files,
    ImageVectorIndex index,
    TimeProvider clock)
{
    private sealed record ImageToRead(Guid Id, string Url);

    /// <summary>Handles up to <paramref name="max"/> images without a vector; returns how many it handled (0 = all done).</summary>
    public async Task<int> IndexAsync(int max, CancellationToken cancellationToken = default)
    {
        // The model first: reading its file may show that it is unusable, and then no vector may be removed.
        var model = embedder.ModelId;
        if (!embedder.IsAvailable)
            return 0;
        var removed = await db.ProductImageVectors.Where(v => v.Model != model).ExecuteDeleteAsync(cancellationToken);
        removed += await db.ProductImageVectors.Where(v => !db.ProductImages.Any(i => i.Id == v.ProductImageId)).ExecuteDeleteAsync(cancellationToken);

        var images = await db.ProductImages.AsNoTracking()
            .Where(i => i.Product.IsPublished && !db.ProductImageVectors.Any(v => v.ProductImageId == i.Id))
            .OrderBy(i => i.Id)
            .Take(max)
            .Select(i => new ImageToRead(i.Id, i.Url))
            .ToListAsync(cancellationToken);
        foreach (var image in images)
        {
            float[]? vector = null;
            var stream = await files.OpenAsync(image.Url, cancellationToken);
            if (stream is not null)
                await using (stream)
                    vector = await embedder.EmbedAsync(stream, cancellationToken);
            db.ProductImageVectors.Add(new ProductImageVector
            {
                ProductImageId = image.Id,
                Model = model,
                Vector = vector is null ? null : ImageVectors.ToBytes(vector),
                CreatedUtc = clock.GetUtcNow().UtcDateTime,
            });
        }
        if (images.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            // The rows may be deleted in bulk later (another model, a removed image): tracked copies would clash then.
            foreach (var entry in db.ChangeTracker.Entries<ProductImageVector>().ToList())
                entry.State = EntityState.Detached;
        }
        if (removed > 0 || images.Count > 0)
            index.Invalidate();
        return images.Count;
    }
}
