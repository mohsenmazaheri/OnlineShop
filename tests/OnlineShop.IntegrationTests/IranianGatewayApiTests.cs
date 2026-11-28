using System.Net.Http.Json;
using OnlineShop.Application.Payments;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>A shop with Iranian gateways configured offers them for rials (the base currency of the test shop), not for euros.</summary>
public sealed class IranianGatewayApiTests(IranianGatewayApiTests.IranianFactory factory) : IClassFixture<IranianGatewayApiTests.IranianFactory>
{
    public sealed class IranianFactory : ApiFactory
    {
        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Payments:ZarinPal:MerchantId"] = "00000000-0000-0000-0000-000000000000",
            ["Payments:ZarinPal:Sandbox"] = "true",
            ["Payments:Mellat:TerminalId"] = "1234567",
            ["Payments:Mellat:UserName"] = "shop",
            ["Payments:Mellat:Password"] = "test-only", // a throwaway value for this test host
            ["Payments:Sadad:MerchantId"] = "000000140212149",
            ["Payments:Sadad:TerminalId"] = "24000615",
            ["Payments:Sadad:TerminalKey"] = "dGVzdC10ZXJtaW5hbC1rZXktMjRieXRl", // test-only
        };
    }

    [Fact]
    public async Task The_Iranian_gateways_are_offered_for_rials_once_configured()
    {
        using var client = factory.CreateClient();

        var rials = await client.GetFromJsonAsync<List<PaymentGatewayView>>("/api/v1/payments/gateways");
        Assert.Equal(["zarinpal", "mellat", "sadad"], rials!.Select(g => g.Key));
        Assert.Empty((await client.GetFromJsonAsync<List<PaymentGatewayView>>("/api/v1/payments/gateways?currency=EUR"))!);
    }
}
