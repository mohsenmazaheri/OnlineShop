using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Application.Search;
using OnlineShop.Infrastructure;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class StoreFeaturesTests
{
    private sealed class Place(bool showcase) : IShopEnvironment
    {
        public bool IsShowcase => showcase;
    }

    private static StoreFeatures Features(bool showcase = false, bool image = false, bool imageModel = false, bool assistant = false) =>
        new(new Place(showcase), Options.Create(new ImageSearchOptions { Enabled = image }), new FakeImageEmbedder { IsAvailable = imageModel },
            Options.Create(new AssistantOptions { Provider = assistant ? AssistantOptions.Ollama : AssistantOptions.None }));

    [Theory]
    [InlineData(false, false, true, false)] // off by default
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)] // no model file: nothing to run
    [InlineData(false, true, true, true)] // a developer's machine or a demo shop shows it once the model is there
    [InlineData(false, true, false, false)]
    public void Image_search_needs_the_switch_and_the_model_file(bool enabled, bool showcase, bool model, bool on) =>
        Assert.Equal(on, Features(showcase, enabled, model).IsOn(Feature.ImageSearch));

    [Theory]
    [InlineData(false, false, false)] // off by default
    [InlineData(true, false, true)]
    [InlineData(false, true, true)] // a showcase without a model answers with a script
    public void The_assistant_needs_a_model_except_in_a_showcase(bool model, bool showcase, bool on) =>
        Assert.Equal(on, Features(showcase, assistant: model).IsOn(Feature.Assistant));

    [Fact]
    public void The_storefront_gets_the_keys_of_the_features_that_are_on()
    {
        Assert.Empty(Features().OnKeys());
        Assert.Equal(["imageSearch", "assistant"], Features(image: true, imageModel: true, assistant: true).OnKeys());
    }

    [Fact]
    public void An_unknown_feature_is_off() => Assert.False(Features(true, true, true).IsOn((Feature)999));

    [Theory]
    [InlineData("Development", "http://localhost:3000", false, true)]
    [InlineData("Development", "https://shop.example", false, false)]
    [InlineData("Production", "http://localhost:3000", false, false)]
    [InlineData("Production", "https://demo.example", true, true)]
    public void A_showcase_is_a_local_development_machine_or_a_demo_shop(string environment, string url, bool demo, bool showcase)
    {
        IHostEnvironment host = new HostingEnvironment { EnvironmentName = environment };
        var shop = new ShopEnvironment(host, Options.Create(new StoreOptions { PublicUrl = url }), Options.Create(new DemoCatalogOptions { Enabled = demo }));

        Assert.Equal(showcase, shop.IsShowcase);
        Assert.False(new RealShopEnvironment().IsShowcase);
    }
}
