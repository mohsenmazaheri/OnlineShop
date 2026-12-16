using FluentValidation.TestHelper;
using OnlineShop.Application.Settings;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class TrustBadgeServiceTests : IDisposable
{
    private const string Link = "https://trustseal.enamad.ir/?id=123456&Code=abcDEF";
    private const string Image = "https://trustseal.enamad.ir/logo.aspx?id=123456&Code=abcDEF";
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Saving_replaces_the_list_in_its_order()
    {
        await using var db = _database.CreateContext();
        var service = new TrustBadgeService(db);
        Assert.Empty(await service.ListAsync());

        await service.SaveAsync(new SaveTrustBadgesRequest([new TrustBadgeView(" eNamad ", Link, Image), new TrustBadgeView("Samandehi", "https://logo.samandehi.ir/Verify.aspx?id=1", "https://logo.samandehi.ir/logo.aspx?id=1")]));
        Assert.Equal(["eNamad", "Samandehi"], (await service.ListAsync()).Select(b => b.Name));

        var saved = await service.SaveAsync(new SaveTrustBadgesRequest([new TrustBadgeView("eNamad", Link, Image)]));
        Assert.Equal([new TrustBadgeView("eNamad", Link, Image)], saved);
        Assert.Single(db.TrustBadges);
    }

    [Theory]
    [InlineData(Image, true)]
    [InlineData("https://TRUSTSEAL.enamad.ir/logo.aspx", true)]
    [InlineData("http://trustseal.enamad.ir/logo.aspx", false)]
    [InlineData("https://trustseal.enamad.ir.evil.test/logo.aspx", false)]
    [InlineData("https://user@trustseal.enamad.ir/logo.aspx", false)]
    [InlineData("https://trustseal.enamad.ir:8443/logo.aspx", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(null, false)]
    public void Only_https_addresses_of_known_issuers_are_allowed(string? url, bool allowed) =>
        Assert.Equal(allowed, TrustBadgeRules.IsAllowed(url));

    [Fact]
    public void The_list_is_checked_before_saving()
    {
        var validator = new SaveTrustBadgesRequestValidator();
        validator.TestValidate(new SaveTrustBadgesRequest([new TrustBadgeView("eNamad", Link, Image)])).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new SaveTrustBadgesRequest(Enumerable.Repeat(new TrustBadgeView("eNamad", Link, Image), 7).ToList()))
            .ShouldHaveValidationErrorFor(r => r.Badges).WithErrorCode(TrustBadgeErrors.TooMany);
        Assert.Contains(validator.TestValidate(new SaveTrustBadgesRequest([new TrustBadgeView(" ", Link, Image)])).Errors, e => e.ErrorCode == TrustBadgeErrors.NameRequired);
        Assert.Contains(validator.TestValidate(new SaveTrustBadgesRequest([new TrustBadgeView("x", "https://example.com", Image)])).Errors, e => e.ErrorCode == TrustBadgeErrors.LinkInvalid);
        Assert.Contains(validator.TestValidate(new SaveTrustBadgesRequest([new TrustBadgeView("x", Link, "https://cdn.example.com/seal.png")])).Errors, e => e.ErrorCode == TrustBadgeErrors.ImageInvalid);
    }
}
