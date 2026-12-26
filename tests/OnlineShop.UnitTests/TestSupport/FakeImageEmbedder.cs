using OnlineShop.Application.Search;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>
/// A vision model for tests: an image's vector is chosen by its bytes' text ("red" → <see cref="Vectors"/>["red"]); any
/// other content is unreadable (null). Counts the images it saw.
/// </summary>
internal sealed class FakeImageEmbedder : IImageEmbedder
{
    public bool IsAvailable { get; set; } = true;

    public string ModelId
    {
        get
        {
            if (!Unreadable)
                return field;
            IsAvailable = false;
            return "none";
        }
        set;
    } = "fake-1";

    /// <summary>The model's file cannot be read, which shows only when its identity is asked.</summary>
    public bool Unreadable { get; set; }

    public Dictionary<string, float[]> Vectors { get; } = new(StringComparer.Ordinal);

    public int Calls { get; private set; }

    public async Task<float[]?> EmbedAsync(Stream image, CancellationToken cancellationToken = default)
    {
        Calls++;
        using var reader = new StreamReader(image);
        var text = await reader.ReadToEndAsync(cancellationToken);
        return Vectors.TryGetValue(text, out var vector) ? ImageVectors.Normalize(vector) : null;
    }

    /// <summary>An "image" this fake reads as <paramref name="name"/>.</summary>
    public static MemoryStream Image(string name) => new(System.Text.Encoding.UTF8.GetBytes(name));
}

/// <summary>Product images for tests: the address names the fake image ("/test/red" → "red"); others are missing.</summary>
internal sealed class FakeProductImageFiles : IProductImageFiles
{
    public Task<Stream?> OpenAsync(string url, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream?>(url.StartsWith("/test/", StringComparison.Ordinal) ? FakeImageEmbedder.Image(url["/test/".Length..]) : null);
}
