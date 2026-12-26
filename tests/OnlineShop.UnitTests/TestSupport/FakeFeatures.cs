using OnlineShop.Application.Features;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>Exactly these features are on.</summary>
internal sealed class FakeFeatures(params Feature[] on) : IStoreFeatures
{
    public bool IsOn(Feature feature) => on.Contains(feature);

    public IReadOnlyList<string> OnKeys() => on.Select(StoreFeatures.Key).ToList();
}
