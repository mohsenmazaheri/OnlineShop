using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Search;

namespace OnlineShop.Application.Features;

/// <summary>
/// Parts of the shop that need more than the shop itself (a model file, a language model): off unless the operator turns
/// them on. The key in <c>/store</c> is the name in camelCase.
/// </summary>
public enum Feature
{
    /// <summary>Finding products that look like a photo (a vision model on the shop's own server).</summary>
    ImageSearch,

    /// <summary>The AI shopping assistant (a language model on the shop's own server).</summary>
    Assistant,
}

/// <summary>Where the shop runs.</summary>
public interface IShopEnvironment
{
    /// <summary>
    /// A developer's machine or a demo shop: a feature shows itself there as soon as it can run, without its switch.
    /// </summary>
    bool IsShowcase { get; }
}

/// <summary>A real shop (the base registration; Infrastructure knows the difference).</summary>
public sealed class RealShopEnvironment : IShopEnvironment
{
    public bool IsShowcase => false;
}

/// <summary>The one place that answers whether a feature is on.</summary>
public interface IStoreFeatures
{
    bool IsOn(Feature feature);

    /// <summary>The keys of the features that are on, for the storefront.</summary>
    IReadOnlyList<string> OnKeys();
}

/// <summary>Decides from the operator's configuration; cheap, because every page asks.</summary>
public sealed class StoreFeatures(IShopEnvironment environment, IOptions<ImageSearchOptions> image, IImageEmbedder embedder, IOptions<AssistantOptions> assistant) : IStoreFeatures
{
    public bool IsOn(Feature feature) => feature switch
    {
        // Without the model file there is nothing to run, whatever the switch says.
        Feature.ImageSearch => (environment.IsShowcase || image.Value.Enabled) && embedder.IsAvailable,
        // A showcase without a model answers with a script over its catalogue.
        Feature.Assistant => environment.IsShowcase || assistant.Value.IsConfigured,
        _ => false,
    };

    public IReadOnlyList<string> OnKeys() => Enum.GetValues<Feature>().Where(IsOn).Select(Key).ToList();

    public static string Key(Feature feature) => JsonNamingPolicy.CamelCase.ConvertName(feature.ToString());
}
