using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using OnlineShop.Application.Search;
using OnlineShop.Infrastructure.Media;
using SkiaSharp;

namespace OnlineShop.Infrastructure.Search;

/// <summary>
/// The image encoder of CLIP ViT-B/32 in ONNX Runtime, on the server's processor (no service outside the shop). The model
/// file is read when first needed, never to answer <see cref="IsAvailable"/> (asked by every page through the shop's
/// options, and reading ~89 MB took up to 25 seconds in a container); its identity (<see cref="ModelId"/>) is part of its SHA-256, so a new file makes the
/// vectors again. At most <see cref="Concurrent"/> images are encoded at once (memory and processor stay bounded).
/// </summary>
public sealed partial class ClipImageEmbedder : IImageEmbedder, IDisposable
{
    public const string InputName = "pixel_values";
    public const string OutputName = "image_embeds";

    /// <summary>Photos encoded at the same time.</summary>
    public const int Concurrent = 2;

    /// <summary>Largest file read (the API refuses larger photos before; product images are much smaller).</summary>
    public const int MaxBytes = 20_000_000;

    private readonly string path;
    private readonly ILogger<ClipImageEmbedder> logger;
    private readonly Lazy<bool> found;
    private readonly Lazy<string?> identity;
    private readonly Lazy<InferenceSession?> session;
    private readonly SemaphoreSlim gate = new(Concurrent, Concurrent);
    private volatile bool failed;

    public ClipImageEmbedder(IOptions<ImageSearchOptions> options, IHostEnvironment environment, ILogger<ClipImageEmbedder> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        path = string.IsNullOrWhiteSpace(options.Value.ModelPath)
            ? ""
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.ModelPath));
        this.logger = logger;
        found = new Lazy<bool>(Find, LazyThreadSafetyMode.ExecutionAndPublication);
        identity = new Lazy<string?>(Identify, LazyThreadSafetyMode.ExecutionAndPublication);
        session = new Lazy<InferenceSession?>(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsAvailable => !failed && found.Value;

    public string ModelId => identity.Value ?? "none";

    public async Task<float[]?> EmbedAsync(Stream image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!IsAvailable)
            return null;
        var bytes = await ReadAsync(image, cancellationToken);
        var input = bytes is null ? null : ClipInput.FromEncoded(bytes);
        if (input is null)
            return null;
        await gate.WaitAsync(cancellationToken);
        try
        {
            var model = session.Value;
            return model is null ? null : Run(model, input);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        if (session.IsValueCreated)
            session.Value?.Dispose();
        gate.Dispose();
    }

    private static float[] Run(InferenceSession model, float[] input)
    {
        using var value = OrtValue.CreateTensorValueFromMemory(input, [1, 3, ClipInput.Size, ClipInput.Size]);
        using var options = new RunOptions();
        using var outputs = model.Run(options, new Dictionary<string, OrtValue> { [InputName] = value }, [OutputName]);
        return ImageVectors.Normalize(outputs[0].GetTensorDataAsSpan<float>());
    }

    private static async Task<byte[]?> ReadAsync(Stream image, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await image.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private bool Find()
    {
        if (path.Length > 0 && File.Exists(path))
            return true;
        LogMissing(logger, path);
        return false;
    }

    /// <summary>"clip-" + the start of the file's SHA-256; null without a file or when it cannot be read (image search is off then).</summary>
    private string? Identify()
    {
        if (!found.Value)
            return null;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 20, FileOptions.SequentialScan);
            return "clip-" + Convert.ToHexStringLower(SHA256.HashData(file))[..16];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failed = true;
            LogFailed(logger, ex, path);
            return null;
        }
    }

    private InferenceSession? Load()
    {
        try
        {
            using var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / Concurrent),
            };
            var model = new InferenceSession(path, options);
            if (!model.InputMetadata.ContainsKey(InputName) || !model.OutputMetadata.ContainsKey(OutputName))
            {
                model.Dispose();
                throw new InvalidOperationException($"The model needs the input {InputName} and the output {OutputName}.");
            }
            LogLoaded(logger, ModelId);
            return model;
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or InvalidOperationException or IOException)
        {
            failed = true;
            LogFailed(logger, ex, path);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Image search is off: no vision model at {Path}.")]
    private static partial void LogMissing(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded the image search model {Model}.")]
    private static partial void LogLoaded(ILogger logger, string model);

    [LoggerMessage(Level = LogLevel.Error, Message = "The image search model at {Path} could not be loaded; image search is off.")]
    private static partial void LogFailed(ILogger logger, Exception exception, string path);
}

/// <summary>CLIP's view of an image: upright, the centre square at 224 × 224 over white, normalised per colour (NCHW).</summary>
internal static class ClipInput
{
    public const int Size = 224;

    /// <summary>Larger images are refused before decoding them fully.</summary>
    public const long MaxPixels = 40_000_000;

    internal static readonly float[] Mean = [0.48145466f, 0.4578275f, 0.40821073f];
    internal static readonly float[] Deviation = [0.26862954f, 0.26130258f, 0.27577711f];

    /// <summary>The model input for a JPEG, PNG, WebP or GIF; null for anything else.</summary>
    public static float[]? FromEncoded(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxPixels)
            return null;
        using var decoded = SKBitmap.Decode(codec, info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));
        if (decoded is null)
            return null;
        using var upright = SkiaImageProcessor.Orient(decoded, codec.EncodedOrigin);
        return FromBitmap(upright);
    }

    public static float[] FromBitmap(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var side = Math.Min(bitmap.Width, bitmap.Height);
        var source = SKRect.Create((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, side, side);
        using var square = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(square))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, source, SKRect.Create(Size, Size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
        }
        // Drawn over white, every pixel is opaque: premultiplied values are the colours themselves.
        var pixels = square.GetPixelSpan();
        const int plane = Size * Size;
        var input = new float[3 * plane];
        for (var p = 0; p < plane; p++)
        {
            for (var c = 0; c < 3; c++)
                input[(c * plane) + p] = ((pixels[(p * 4) + c] / 255f) - Mean[c]) / Deviation[c];
        }
        return input;
    }
}
