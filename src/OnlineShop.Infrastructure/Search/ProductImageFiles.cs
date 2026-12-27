using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Media;
using OnlineShop.Application.Search;
using SkiaSharp;
using Svg.Skia;

namespace OnlineShop.Infrastructure.Search;

/// <summary>
/// Product images for the vision model: uploaded ones from the media store (the 600-pixel WebP: the model sees 224), site
/// paths under <c>/demo/</c> from <see cref="ImageSearchOptions.SiteFilesPath"/> (SVG illustrations are drawn to a PNG).
/// Never opens anything outside those two places; external addresses get no vector.
/// </summary>
public sealed class ProductImageFiles(IFileStorage storage, IOptions<ImageSearchOptions> options, IHostEnvironment environment) : IProductImageFiles
{
    public const int MediaSize = 600;

    /// <summary>Longest side an SVG is drawn at.</summary>
    public const int SvgSize = 512;

    public const string SitePrefix = "/demo/";

    private static readonly string[] SiteExtensions = [".svg", ".png", ".jpg", ".jpeg", ".webp"];

    public async Task<Stream?> OpenAsync(string url, CancellationToken cancellationToken = default)
    {
        var key = MediaUrls.KeyOf(url);
        if (key is not null)
            return await storage.OpenReadAsync($"{key}/{MediaSize}.webp", cancellationToken);
        var file = SiteFile(url);
        if (file is null || !File.Exists(file))
            return null;
        return Path.GetExtension(file).Equals(".svg", StringComparison.OrdinalIgnoreCase)
            ? DrawSvg(file)
            : File.OpenRead(file);
    }

    /// <summary>The file of a site path inside the site folder; null for other addresses or a path leaving the folder.</summary>
    internal string? SiteFile(string? url)
    {
        var folder = options.Value.SiteFilesPath;
        if (string.IsNullOrWhiteSpace(folder) || url is null || !url.StartsWith(SitePrefix, StringComparison.Ordinal)
            || !SiteExtensions.Contains(Path.GetExtension(url).ToLowerInvariant()))
            return null;
        var root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, folder));
        var file = Path.GetFullPath(Path.Combine(root, url.TrimStart('/')));
        return file.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? file : null;
    }

    /// <summary>An SVG drawn over white as a PNG (null when it cannot be read).</summary>
    internal static MemoryStream? DrawSvg(string file)
    {
        using var svg = new SKSvg();
        var picture = svg.Load(file);
        if (picture is null || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
            return null;
        var bounds = picture.CullRect;
        var scale = SvgSize / Math.Max(bounds.Width, bounds.Height);
        var width = Math.Max(1, (int)Math.Round(bounds.Width * scale));
        var height = Math.Max(1, (int)Math.Round(bounds.Height * scale));
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(png.ToArray());
    }
}
