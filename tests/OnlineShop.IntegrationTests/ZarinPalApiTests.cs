using System.Net.Http.Json;
using OnlineShop.Application.Payments;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>A shop with a ZarinPal merchant id offers ZarinPal for rials (the base currency of the test shop), not for euros.</summary>
public sealed class ZarinPalApiTests(ZarinPalApiTests.ZarinPalFactory factory) : IClassFixture<ZarinPalApiTests.ZarinPalFactory>
{
    public sealed class ZarinPalFactory : ApiFactory
    {
        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Payments:ZarinPal:MerchantId"] = "00000000-0000-0000-0000-000000000000",
            ["Payments:ZarinPal:Sandbox"] = "true",
        };
    }

    [Fact]
    public async Task ZarinPal_is_offered_for_rials_once_configured()
    {
        using var client = factory.CreateClient();

        var rials = await client.GetFromJsonAsync<List<PaymentGatewayView>>("/api/v1/payments/gateways");
        Assert.Equal([new PaymentGatewayView("zarinpal", "ZarinPal")], rials);
        Assert.Empty((await client.GetFromJsonAsync<List<PaymentGatewayView>>("/api/v1/payments/gateways?currency=EUR"))!);
    }
}
