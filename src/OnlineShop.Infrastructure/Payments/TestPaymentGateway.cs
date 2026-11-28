using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Payments;
using OnlineShop.Infrastructure.Persistence.Seeding;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>
/// A fake gateway for trying the whole payment on a developer's machine: its "bank page" (served by the API) has a
/// pay button (posted back like the Iranian banks do) and a cancel link. It works only when <c>Payments:Test:Enabled</c>
/// is set, the environment is Development <b>and</b> the shop's address is local, so a real shop can never be paid
/// with it.
/// </summary>
public sealed class TestPaymentGateway(IOptions<PaymentOptions> options, IOptions<StoreOptions> store, IHostEnvironment environment) : IPaymentGateway
{
    public const string GatewayKey = "test";

    public string Key => GatewayKey;

    public string Name => "Test payment";

    public bool IsEnabled => options.Value.Test.Enabled && DemoUserSeeder.IsLocalDevelopment(environment, store.Value.PublicUrl);

    public bool Supports(string currency) => true;

    /// <summary>The fake bank page of an attempt.</summary>
    public static string PagePath(Guid paymentId) => $"/api/v1/payments/{paymentId}/test";

    public Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var url = store.Value.PublicUrl.TrimEnd('/') + PagePath(request.PaymentId);
        return Task.FromResult(GatewayStartResult.Started($"TEST-{request.PaymentId:N}", PaymentRedirect.Get(url)));
    }

    public bool CanRefund => true;

    /// <summary>Pays back at once (development: no money moves).</summary>
    public Task<GatewayRefundResult> RefundAsync(GatewayRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(new GatewayRefundResult(RefundOutcome.Refunded, "TEST-R-" + RandomNumberGenerator.GetInt32(10_000_000, 100_000_000).ToString(CultureInfo.InvariantCulture)));
    }

    public Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var outcome = request.Callback.GetValueOrDefault("outcome");
        var result = outcome switch
        {
            "paid" => new GatewayVerifyResult(
                GatewayOutcome.Paid, "TEST-" + RandomNumberGenerator.GetInt32(10_000_000, 100_000_000).ToString(CultureInfo.InvariantCulture), "0000-00**-****-0000"),
            "canceled" => new GatewayVerifyResult(GatewayOutcome.Canceled),
            _ => new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "declined"),
        };
        return Task.FromResult(result);
    }
}
